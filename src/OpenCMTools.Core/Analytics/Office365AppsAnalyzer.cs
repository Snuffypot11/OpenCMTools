using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class Office365AppsAnalyzer
    {
        private static readonly string[] Palette =
        {
            "#3182CE", "#48BB78", "#ECC94B", "#805AD5", "#ED8936",
            "#38B2AC", "#F56565", "#4299E1", "#68D391", "#B794F4",
            "#F6AD55", "#4FD1C5", "#FC8181", "#A0AEC0"
        };

        public static string GetDimensionDisplayName(Office365AuditDimension dim)
        {
            return dim switch
            {
                Office365AuditDimension.Channel => "Update Channel",
                Office365AuditDimension.Version => "Office Version",
                Office365AuditDimension.Platform => "Architecture (x64/x86)",
                Office365AuditDimension.ConfigMgrManaged => "ConfigMgr Managed",
                Office365AuditDimension.UpdateCurrency => "Update Currency",
                Office365AuditDimension.ProductSuite => "Product Suite",
                _ => dim.ToString()
            };
        }

        public static string GetDimensionValue(Office365ClientRow row, Office365AuditDimension dim)
        {
            var val = dim switch
            {
                Office365AuditDimension.Channel => row.Channel,
                Office365AuditDimension.Version => string.IsNullOrWhiteSpace(row.VersionToReport) ? "Not Installed" : row.VersionToReport,
                Office365AuditDimension.Platform => row.Platform,
                Office365AuditDimension.ConfigMgrManaged => row.OfficeMgmtCom,
                Office365AuditDimension.UpdateCurrency => row.UpdateCurrency,
                Office365AuditDimension.ProductSuite => row.ProductSuiteSummary,
                _ => "Unknown"
            };
            return string.IsNullOrWhiteSpace(val) ? "Unknown" : val.Trim();
        }

        public static Office365ScanResult Analyze(
            IEnumerable<Office365ClientRow> rawRows,
            IDictionary<string, string>? mecmSupChannelLatestVersions = null,
            LifecycleOverrideCatalog? localOverride = null)
        {
            var overrideCat = localOverride ?? LifecycleCatalogService.TryLoadLocalOverride();
            var list = (rawRows ?? Enumerable.Empty<Office365ClientRow>()).ToList();

            // Compute highest observed version per channel as peer-comparison fallback
            var peerHighestByChannel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in list)
            {
                if (string.IsNullOrWhiteSpace(r.VersionToReport) ||
                    string.Equals(r.Channel, "Not Installed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Channel, "Legacy MSI Office", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!peerHighestByChannel.TryGetValue(r.Channel, out var currentMax) ||
                    LifecycleCatalogService.CompareVersions(r.VersionToReport, currentMax) > 0)
                {
                    peerHighestByChannel[r.Channel] = r.VersionToReport;
                }
            }

            var resolvedLatestByChannel = new Dictionary<string, (string Version, string Source)>(StringComparer.OrdinalIgnoreCase);
            var allChannels = new HashSet<string>(peerHighestByChannel.Keys, StringComparer.OrdinalIgnoreCase);
            if (mecmSupChannelLatestVersions != null)
            {
                foreach (var k in mecmSupChannelLatestVersions.Keys) allChannels.Add(k);
            }
            var overrideVersionMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (overrideCat?.OfficeChannelLatestVersions != null)
            {
                foreach (var entry in overrideCat.OfficeChannelLatestVersions)
                {
                    if (!string.IsNullOrWhiteSpace(entry.ChannelName) && !string.IsNullOrWhiteSpace(entry.LatestVersion))
                    {
                        overrideVersionMap[entry.ChannelName.Trim()] = entry.LatestVersion.Trim();
                        allChannels.Add(entry.ChannelName.Trim());
                    }
                }
            }

            bool usedMecmSup = false;
            foreach (var ch in allChannels)
            {
                // Tier 1: Live MECM SUP non-superseded update catalog
                if (mecmSupChannelLatestVersions != null &&
                    mecmSupChannelLatestVersions.TryGetValue(ch, out var supVer) &&
                    !string.IsNullOrWhiteSpace(supVer))
                {
                    resolvedLatestByChannel[ch] = (supVer, "MECM SUP");
                    usedMecmSup = true;
                }
                // Tier 2: Local JSON override
                else if (overrideVersionMap.TryGetValue(ch, out var ovVer) &&
                         !string.IsNullOrWhiteSpace(ovVer))
                {
                    resolvedLatestByChannel[ch] = (ovVer, "Local Override");
                }
                // Tier 3: Peer-highest observed version in this channel
                else if (peerHighestByChannel.TryGetValue(ch, out var peerVer) &&
                         !string.IsNullOrWhiteSpace(peerVer))
                {
                    resolvedLatestByChannel[ch] = (peerVer, "Peer Highest");
                }
            }

            foreach (var r in list)
            {
                r.ProductSuiteSummary = SummarizeProductReleaseIds(r.ProductReleaseIds, r.Channel);

                if (string.Equals(r.Channel, "Not Installed", StringComparison.OrdinalIgnoreCase))
                {
                    r.UpdateCurrency = "Not Installed";
                    r.VersionSource = "N/A";
                    continue;
                }

                if (string.Equals(r.Channel, "Legacy MSI Office", StringComparison.OrdinalIgnoreCase))
                {
                    r.UpdateCurrency = "Legacy MSI";
                    r.VersionSource = "ARP Inventory";
                    continue;
                }

                if (resolvedLatestByChannel.TryGetValue(r.Channel, out var target) && !string.IsNullOrWhiteSpace(r.VersionToReport))
                {
                    r.LatestKnownChannelVersion = target.Version;
                    r.VersionSource = target.Source;
                    int cmp = LifecycleCatalogService.CompareVersions(r.VersionToReport, target.Version);
                    r.UpdateCurrency = cmp >= 0 ? "Up to Date" : "Outdated";
                }
                else
                {
                    r.UpdateCurrency = "Unknown";
                    r.VersionSource = "Unknown";
                }
            }

            var result = new Office365ScanResult
            {
                Rows = list.OrderBy(r => r.UpdateCurrency == "Outdated" ? 0 : (r.UpdateCurrency == "Legacy MSI" ? 1 : 2))
                           .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                           .ToList(),
                ChannelLatestVersions = resolvedLatestByChannel.ToDictionary(kv => kv.Key, kv => kv.Value.Version, StringComparer.OrdinalIgnoreCase),
                VersionCurrencySource = usedMecmSup ? "MECM Software Updates (SUP)" : "Highest Observed Version per Channel"
            };

            return result;
        }

        public static string SummarizeProductReleaseIds(string? releaseIds, string channel)
        {
            if (string.Equals(channel, "Not Installed", StringComparison.OrdinalIgnoreCase))
                return "Not Installed";
            if (string.Equals(channel, "Legacy MSI Office", StringComparison.OrdinalIgnoreCase))
                return "Legacy MSI Office";
            if (string.IsNullOrWhiteSpace(releaseIds))
                return "Microsoft 365 Apps";

            var tokens = releaseIds!.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var badges = new List<string>();
            bool hasCore = tokens.Any(t => t.IndexOf("O365", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           t.IndexOf("ProPlus", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           t.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0);
            bool hasVisio = tokens.Any(t => t.IndexOf("Visio", StringComparison.OrdinalIgnoreCase) >= 0);
            bool hasProject = tokens.Any(t => t.IndexOf("Project", StringComparison.OrdinalIgnoreCase) >= 0);

            if (hasCore) badges.Add("M365 Apps");
            if (hasVisio) badges.Add("Visio");
            if (hasProject) badges.Add("Project");

            return badges.Count > 0 ? string.Join(" + ", badges) : tokens[0];
        }

        public static List<Office365ClientRow> ApplyFilters(
            IEnumerable<Office365ClientRow> rows,
            IDictionary<Office365AuditDimension, string> activeFilters)
        {
            var query = rows ?? Enumerable.Empty<Office365ClientRow>();
            if (activeFilters == null || activeFilters.Count == 0)
                return query.ToList();

            foreach (var kv in activeFilters)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                var dim = kv.Key;
                var target = kv.Value;
                query = query.Where(r => string.Equals(GetDimensionValue(r, dim), target, StringComparison.OrdinalIgnoreCase));
            }
            return query.ToList();
        }

        public static List<PieSliceData> BuildSlices(
            IEnumerable<Office365ClientRow> rows,
            Office365AuditDimension dim,
            int maxSlices = 12)
        {
            var grouped = (rows ?? Enumerable.Empty<Office365ClientRow>())
                .GroupBy(r => GetDimensionValue(r, dim), StringComparer.OrdinalIgnoreCase)
                .Select(g => new { Key = g.Key, Count = g.Count() })
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var slices = new List<PieSliceData>();
            int colorIdx = 0;

            foreach (var item in grouped.Take(maxSlices))
            {
                slices.Add(new PieSliceData
                {
                    Key = item.Key,
                    Label = item.Key,
                    Value = item.Count,
                    ColorHex = PickSemanticColor(dim, item.Key, colorIdx++)
                });
            }

            if (grouped.Count > maxSlices)
            {
                var otherCount = grouped.Skip(maxSlices).Sum(x => x.Count);
                if (otherCount > 0)
                {
                    slices.Add(new PieSliceData
                    {
                        Key = "Other",
                        Label = $"Other ({grouped.Count - maxSlices})",
                        Value = otherCount,
                        ColorHex = "#CBD5E0"
                    });
                }
            }

            return slices;
        }

        private static string PickSemanticColor(Office365AuditDimension dim, string key, int idx)
        {
            if (dim == Office365AuditDimension.UpdateCurrency)
            {
                if (key.Equals("Up to Date", StringComparison.OrdinalIgnoreCase)) return "#48BB78";
                if (key.Equals("Outdated", StringComparison.OrdinalIgnoreCase)) return "#F56565";
                if (key.Equals("Legacy MSI", StringComparison.OrdinalIgnoreCase)) return "#ED8936";
                if (key.Equals("Not Installed", StringComparison.OrdinalIgnoreCase)) return "#A0AEC0";
            }
            else if (dim == Office365AuditDimension.ConfigMgrManaged)
            {
                if (key.IndexOf("Managed", StringComparison.OrdinalIgnoreCase) >= 0 && key.IndexOf("Unmanaged", StringComparison.OrdinalIgnoreCase) < 0) return "#48BB78";
                if (key.IndexOf("Unmanaged", StringComparison.OrdinalIgnoreCase) >= 0) return "#ED8936";
            }
            else if (dim == Office365AuditDimension.Platform)
            {
                if (key.Equals("x64", StringComparison.OrdinalIgnoreCase)) return "#3182CE";
                if (key.Equals("x86", StringComparison.OrdinalIgnoreCase)) return "#ECC94B";
            }

            return Palette[idx % Palette.Length];
        }
    }
}
