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

        public static string MapSupSyncStatus(int status)
        {
            return status switch
            {
                6700 => "Sync Started",
                6702 => "Sync Succeeded",
                6703 => "Sync Failed",
                6704 => "Sync In Progress",
                6705 => "Sync Source Changed",
                _ => status == 0 ? "OK" : $"Code {status}"
            };
        }

        public static string ClassifyDiskHealth(int percentFree)
        {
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
                .OrderBy(s => s.PercentFree)
                .ThenBy(s => s.SiteSystem, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var supList = (supStatuses ?? Enumerable.Empty<SupSyncStatusRow>())
                .OrderByDescending(s => s.LastSyncTime ?? DateTime.MinValue)
                .ToList();

            var snap = new SiteHealthSnapshot
            {
                Components = compList,
                SiteSystems = sysList,
                SupSyncStatuses = supList
            };

            snap.ComponentStatusSlices = new List<PieSliceData>
            {
                new PieSliceData { Key = "OK", Label = "OK", Value = compList.Count(c => c.Status == "OK"), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Warning", Label = "Warning", Value = compList.Count(c => c.Status == "Warning"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "Critical", Label = "Critical", Value = compList.Count(c => c.Status == "Critical"), ColorHex = "#F56565" }
            }.Where(s => s.Value > 0).ToList();

            snap.DiskHealthSlices = new List<PieSliceData>
            {
                new PieSliceData { Key = "Healthy (>20%)", Label = "Healthy (>20% Free)", Value = sysList.Count(s => s.DiskHealth == "Healthy (>20%)"), ColorHex = "#3182CE" },
                new PieSliceData { Key = "Warning (<=20%)", Label = "Low Space (<=20%)", Value = sysList.Count(s => s.DiskHealth == "Warning (<=20%)"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "Critical (<=10%)", Label = "Critical Space (<=10%)", Value = sysList.Count(s => s.DiskHealth == "Critical (<=10%)"), ColorHex = "#F56565" }
            }.Where(s => s.Value > 0).ToList();

            return snap;
        }
    }
}
