using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class BoundaryAuditAnalyzer
    {
        public static string MapBoundaryType(int boundaryType)
        {
            return boundaryType switch
            {
                0 => "IP Subnet",
                1 => "Active Directory Site",
                2 => "IPv6 Prefix",
                3 => "IP Address Range",
                4 => "VPN",
                _ => $"Type {boundaryType}"
            };
        }

        public static BoundaryAuditSnapshot Analyze(
            IEnumerable<BoundaryGroupAuditRow> groups,
            IEnumerable<BoundaryItemRow> boundaries,
            IEnumerable<(string ResourceId, string Name, string[] Subnets, string[] IpAddresses, string AdSite)> clientNetworkRows)
        {
            var groupList = (groups ?? Enumerable.Empty<BoundaryGroupAuditRow>()).ToList();
            var boundaryList = (boundaries ?? Enumerable.Empty<BoundaryItemRow>()).ToList();

            // 1. Detect duplicate/overlapping boundaries (same normalized Value or overlapping IP ranges)
            var valueMap = new Dictionary<string, List<BoundaryItemRow>>(StringComparer.OrdinalIgnoreCase);
            var ipRanges = new List<(BoundaryItemRow Boundary, uint Start, uint End)>();

            foreach (var b in boundaryList)
            {
                var key = $"{b.BoundaryType}|{b.Value.Trim()}";
                if (!valueMap.TryGetValue(key, out var list))
                {
                    list = new List<BoundaryItemRow>();
                    valueMap[key] = list;
                }
                list.Add(b);

                if (TryParseIpRange(b.Value, out var start, out var end))
                {
                    ipRanges.Add((b, start, end));
                }
            }

            var overlappingGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var b in boundaryList)
            {
                var reasons = new List<string>();
                if (b.GroupCount == 0)
                {
                    b.OverlapStatus = "Unassigned";
                    b.OverlapDetails = "Not assigned to any Boundary Group";
                    continue;
                }

                if (b.GroupCount > 1)
                {
                    reasons.Add($"Member of {b.GroupCount} groups");
                }

                var key = $"{b.BoundaryType}|{b.Value.Trim()}";
                if (valueMap.TryGetValue(key, out var dupes) && dupes.Count > 1)
                {
                    reasons.Add($"Duplicate value ({dupes.Count} boundaries)");
                }

                if (TryParseIpRange(b.Value, out var bStart, out var bEnd))
                {
                    var conflicts = ipRanges
                        .Where(r => !ReferenceEquals(r.Boundary, b) && r.Start <= bEnd && bStart <= r.End)
                        .Select(r => string.IsNullOrWhiteSpace(r.Boundary.DisplayName) ? r.Boundary.Value : r.Boundary.DisplayName)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (conflicts.Count > 0)
                    {
                        reasons.Add($"Overlaps IP range: {string.Join(", ", conflicts.Take(3))}");
                    }
                }

                if (reasons.Count > 0)
                {
                    b.OverlapStatus = "Overlapping";
                    b.OverlapDetails = string.Join("; ", reasons);
                    foreach (var gn in (b.GroupNames ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        overlappingGroupNames.Add(gn.Trim());
                    }
                }
                else
                {
                    b.OverlapStatus = "OK";
                    b.OverlapDetails = string.Empty;
                }
            }

            foreach (var g in groupList)
            {
                g.HasOverlapWarning = overlappingGroupNames.Contains(g.GroupName);
            }

            // 2. Evaluate client coverage against assigned boundaries (IP Subnet, IP Range, AD Site)
            var assignedBoundaries = boundaryList.Where(b => b.GroupCount > 0).ToList();
            var assignedSubnets = new HashSet<string>(
                assignedBoundaries.Where(b => b.BoundaryType == "IP Subnet").Select(b => b.Value.Trim()),
                StringComparer.OrdinalIgnoreCase);
            var assignedAdSites = new HashSet<string>(
                assignedBoundaries.Where(b => b.BoundaryType == "Active Directory Site").Select(b => b.Value.Trim()),
                StringComparer.OrdinalIgnoreCase);
            var assignedIpRanges = assignedBoundaries
                .Select(b => TryParseIpRange(b.Value, out var s, out var e) ? (Valid: true, Start: s, End: e) : (Valid: false, Start: 0u, End: 0u))
                .Where(r => r.Valid)
                .ToList();

            var orphaned = new List<OrphanedBoundaryDeviceRow>();
            int totalClients = 0;
            int coveredClients = 0;

            foreach (var c in clientNetworkRows ?? Enumerable.Empty<(string, string, string[], string[], string)>())
            {
                totalClients++;
                var subnets = (c.Subnets ?? Array.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
                var ips = (c.IpAddresses ?? Array.Empty<string>()).Where(ip => !string.IsNullOrWhiteSpace(ip)).ToArray();
                var adSite = c.AdSite?.Trim() ?? string.Empty;

                bool covered = false;
                if (!string.IsNullOrWhiteSpace(adSite) && assignedAdSites.Contains(adSite))
                {
                    covered = true;
                }
                if (!covered && subnets.Any(s => assignedSubnets.Contains(s.Trim())))
                {
                    covered = true;
                }
                if (!covered && assignedIpRanges.Count > 0)
                {
                    foreach (var ipStr in ips)
                    {
                        if (TryParseIpv4ToUInt32(ipStr, out var ipVal) &&
                            assignedIpRanges.Any(r => ipVal >= r.Start && ipVal <= r.End))
                        {
                            covered = true;
                            break;
                        }
                    }
                }

                if (covered)
                {
                    coveredClients++;
                }
                else
                {
                    orphaned.Add(new OrphanedBoundaryDeviceRow
                    {
                        ResourceId = c.ResourceId,
                        DeviceName = c.Name,
                        IpSubnets = string.Join(", ", subnets),
                        IpAddresses = string.Join(", ", ips.Where(ip => ip.Contains('.'))),
                        AdSiteName = adSite,
                        BoundaryStatus = subnets.Length == 0 && ips.Length == 0 && string.IsNullOrWhiteSpace(adSite)
                            ? "No Network Inventory"
                            : "Outside Configured Boundaries"
                    });
                }
            }

            var snapshot = new BoundaryAuditSnapshot
            {
                BoundaryGroups = groupList.OrderBy(g => g.HealthStatus == "Healthy" ? 1 : 0).ThenBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase).ToList(),
                Boundaries = boundaryList.OrderBy(b => b.OverlapStatus == "OK" ? 1 : 0).ThenBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                OrphanedDevices = orphaned.OrderBy(o => o.DeviceName, StringComparer.OrdinalIgnoreCase).ToList(),
                TotalEvaluatedClients = totalClients,
                CoveredClients = coveredClients
            };

            snapshot.BoundaryHealthSlices = BuildBoundaryHealthSlices(boundaryList);

            snapshot.ClientCoverageSlices = new List<PieSliceData>
            {
                new PieSliceData { Key = "Covered", Label = "Covered by Boundary", Value = coveredClients, ColorHex = "#3182CE" },
                new PieSliceData { Key = "Uncovered", Label = "Uncovered / Orphaned", Value = orphaned.Count, ColorHex = "#ED8936" }
            }.Where(s => s.Value > 0).ToList();

            return snapshot;
        }

        public static List<PieSliceData> BuildBoundaryHealthSlices(IEnumerable<BoundaryItemRow> boundaries)
        {
            var list = (boundaries ?? Enumerable.Empty<BoundaryItemRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "OK", Label = "Healthy Boundaries", Value = list.Count(b => b.OverlapStatus == "OK"), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Overlapping", Label = "Overlapping / Multi-Group", Value = list.Count(b => b.OverlapStatus == "Overlapping"), ColorHex = "#F56565" },
                new PieSliceData { Key = "Unassigned", Label = "Unassigned Boundaries", Value = list.Count(b => b.OverlapStatus == "Unassigned"), ColorHex = "#ECC94B" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static bool TryParseIpRange(string? value, out uint start, out uint end)
        {
            start = 0;
            end = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var parts = value!.Split('-');
            if (parts.Length != 2) return false;
            if (!TryParseIpv4ToUInt32(parts[0].Trim(), out var s) || !TryParseIpv4ToUInt32(parts[1].Trim(), out var e))
                return false;
            if (s > e) { var tmp = s; s = e; e = tmp; }
            start = s;
            end = e;
            return true;
        }

        public static bool TryParseIpv4ToUInt32(string? ipText, out uint result)
        {
            result = 0;
            if (string.IsNullOrWhiteSpace(ipText)) return false;
            if (!IPAddress.TryParse(ipText!.Trim(), out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return false;
            var bytes = ip.GetAddressBytes();
            result = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            return true;
        }
    }
}
