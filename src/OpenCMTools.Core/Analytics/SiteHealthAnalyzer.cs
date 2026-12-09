using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class SiteHealthAnalyzer
    {
        public static string MapSummarizerStatus(int status)
        {
            return status switch
            {
                0 => "OK",
                1 => "Warning",
                2 => "Critical",
                _ => "Unknown"
            };
        }

        public static string MapComponentState(int state)
        {
            return state switch
            {
                0 => "Stopped",
                1 => "Started",
                2 => "Paused",
                3 => "Installing",
                4 => "Re-Installing",
                5 => "De-Installing",
                _ => $"State {state}"
            };
        }

        public static string MapAvailabilityState(int availability)
        {
            return availability switch
            {
                0 => "Online",
                1 => "Degraded",
                2 => "Offline",
                3 => "Unknown",
                _ => "Online"
            };
        }

        public static string MapStorageObjectType(int objectType, string? siteObject)
        {
            var typeLabel = objectType switch
            {
                0 => "Disk Drive",
                1 => "SQL Database",
                2 => "SQL Transaction Log",
                _ => $"Object Type {objectType}"
            };

            if (string.IsNullOrWhiteSpace(siteObject)) return typeLabel;

            var detail = ExtractStorageObjectDetail(siteObject!);
            return string.IsNullOrWhiteSpace(detail) ? typeLabel : $"{typeLabel} ({detail})";
        }

        private static string ExtractStorageObjectDetail(string siteObject)
        {
            // Typical NAL paths look like: ["Display=\\LAB-CM01.lab.local\"]MSWNET:["SMS_SITE=LAB"]\\LAB-CM01.lab.local\C:\
            // or SQL object names like "CM_LAB" or "CM_LAB_log"
            var trimmed = siteObject.Trim();
            int driveIdx = trimmed.LastIndexOf(":\\", StringComparison.Ordinal);
            if (driveIdx >= 1)
            {
                return trimmed.Substring(driveIdx - 1).TrimEnd('\\') + "\\";
            }

            int lastSlash = trimmed.TrimEnd('\\').LastIndexOf('\\');
            if (lastSlash >= 0 && lastSlash < trimmed.Length - 1)
            {
                var tail = trimmed.TrimEnd('\\').Substring(lastSlash + 1);
                if (!string.IsNullOrWhiteSpace(tail)) return tail;
            }

            return trimmed.Length > 40 ? trimmed.Substring(0, 40) : trimmed;
        }

        public static string MapSupSyncStatus(int status)
        {
            return status switch
            {
                6700 => "Sync Started",
                6702 => "Sync Succeeded",
                6703 => "Sync Failed",
                6704 => "Sync In Progress (WSUS Server)",
                6705 => "Sync In Progress (Site DB)",
                6706 => "Sync In Progress (Internet WSUS)",
                6707 => "Out of Sync with Upstream",
                6708 => "Sync Complete (EULA Pending)",
                _ => status == 0 ? "OK" : $"Code {status}"
            };
        }

        public static string ClassifyDiskHealth(int percentFree)
        {
            if (percentFree == -2) return "Auto-Growth (OK)";
            if (percentFree < 0) return "Unknown";
            if (percentFree <= 10) return "Critical (<=10%)";
            if (percentFree <= 20) return "Warning (<=20%)";
            return "Healthy (>20%)";
        }

        public static SiteHealthSnapshot Analyze(
            IEnumerable<SiteComponentStatusRow> components,
            IEnumerable<SiteSystemHealthRow> siteSystems,
            IEnumerable<SupSyncStatusRow> supStatuses)
        {
            var compList = (components ?? Enumerable.Empty<SiteComponentStatusRow>())
                .OrderBy(c => c.Status == "Critical" ? 0 : (c.Status == "Warning" ? 1 : 2))
                .ThenByDescending(c => c.Errors)
                .ThenBy(c => c.ComponentName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var sysList = (siteSystems ?? Enumerable.Empty<SiteSystemHealthRow>())
                .Select(s =>
                {
                    s.DiskHealth = ClassifyDiskHealth(s.PercentFree);
                    return s;
                })
                .OrderBy(s => s.PercentFree >= 0 ? s.PercentFree : (s.PercentFree == -2 ? 999 : 998))
                .ThenBy(s => s.SiteSystem, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var supList = (supStatuses ?? Enumerable.Empty<SupSyncStatusRow>())
                .OrderByDescending(s => s.LastSyncTime ?? DateTime.MinValue)
                .ToList();

            var snap = new SiteHealthSnapshot
            {
                Components = compList,
                SiteSystems = sysList,
                SupSyncStatuses = supList,
                ComponentStatusSlices = BuildComponentStatusSlices(compList),
                DiskHealthSlices = BuildDiskHealthSlices(sysList)
            };

            return snap;
        }

        public static List<PieSliceData> BuildComponentStatusSlices(IEnumerable<SiteComponentStatusRow> components)
        {
            var list = (components ?? Enumerable.Empty<SiteComponentStatusRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "OK", Label = "OK", Value = list.Count(c => c.Status == "OK"), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Warning", Label = "Warning", Value = list.Count(c => c.Status == "Warning"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "Critical", Label = "Critical", Value = list.Count(c => c.Status == "Critical"), ColorHex = "#F56565" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildDiskHealthSlices(IEnumerable<SiteSystemHealthRow> siteSystems)
        {
            var list = (siteSystems ?? Enumerable.Empty<SiteSystemHealthRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Healthy (>20%)", Label = "Healthy (>20% Free)", Value = list.Count(s => s.DiskHealth == "Healthy (>20%)"), ColorHex = "#3182CE" },
                new PieSliceData { Key = "Auto-Growth (OK)", Label = "SQL Auto-Growth (OK)", Value = list.Count(s => s.DiskHealth == "Auto-Growth (OK)"), ColorHex = "#38B2AC" },
                new PieSliceData { Key = "Warning (<=20%)", Label = "Low Space (<=20%)", Value = list.Count(s => s.DiskHealth == "Warning (<=20%)"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "Critical (<=10%)", Label = "Critical Space (<=10%)", Value = list.Count(s => s.DiskHealth == "Critical (<=10%)"), ColorHex = "#F56565" },
                new PieSliceData { Key = "Unknown", Label = "Unknown", Value = list.Count(s => s.DiskHealth == "Unknown"), ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }
    }
}
