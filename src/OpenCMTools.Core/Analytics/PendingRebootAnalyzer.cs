using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Pure analyzer combining ConfigMgr client reboot state, CBS, Windows Update,
    /// PendingFileRenameOperations, computer rename state, and MECM Maintenance Windows.
    /// </summary>
    public static class PendingRebootAnalyzer
    {
        public static void FinalizeRow(
            PendingRebootInspectionRow row,
            IReadOnlyList<MaintenanceWindowInfo>? maintenanceWindows,
            DateTime? nowUtcOrLocal = null)
        {
            if (row == null) return;
            var now = nowUtcOrLocal ?? DateTime.Now;

            if (!row.IsReachable)
            {
                row.IsRebootPending = false;
                row.StatusLabel = "Unreachable";
                row.ReasonsSummary = string.IsNullOrWhiteSpace(row.ErrorMessage) ? "Device unreachable" : row.ErrorMessage;
            }
            else
            {
                var reasons = new List<string>();
                if (row.CcmHardRebootPending) reasons.Add("ConfigMgr Hard Reboot");
                else if (row.CcmClientPending) reasons.Add("ConfigMgr Client");
                if (row.CcmInGracePeriod) reasons.Add("ConfigMgr Grace Period");
                if (row.CbsRebootPending) reasons.Add("Component-Based Servicing (CBS)");
                if (row.WindowsUpdateRebootRequired) reasons.Add("Windows Update");
                if (row.PendingFileRename)
                {
                    reasons.Add(row.PendingFileRenameCount > 0
                        ? $"Pending File Rename ({row.PendingFileRenameCount})"
                        : "Pending File Rename");
                }
                if (row.ComputerRenamePending) reasons.Add("Computer/Domain Rename");

                row.IsRebootPending = reasons.Count > 0;
                row.ReasonsSummary = reasons.Count > 0 ? string.Join(", ", reasons) : "None";

                if (row.CcmInGracePeriod)
                {
                    row.StatusLabel = "In Grace Period";
                }
                else if (row.IsRebootPending)
                {
                    row.StatusLabel = "Reboot Pending";
                }
                else
                {
                    row.StatusLabel = "No Reboot Pending";
                }
            }

            if (row.LastBootTime.HasValue)
            {
                var up = now - row.LastBootTime.Value;
                if (up.TotalMinutes < 1) row.UptimeDisplay = "< 1m";
                else if (up.TotalHours < 1) row.UptimeDisplay = $"{(int)up.TotalMinutes}m";
                else if (up.TotalDays < 1) row.UptimeDisplay = $"{(int)up.TotalHours}h {up.Minutes}m";
                else row.UptimeDisplay = $"{(int)up.TotalDays}d {up.Hours}h";
            }

            SummarizeMaintenanceWindows(row, maintenanceWindows, now);
        }

        private static void SummarizeMaintenanceWindows(
            PendingRebootInspectionRow row,
            IReadOnlyList<MaintenanceWindowInfo>? windows,
            DateTime now)
        {
            if (windows == null || windows.Count == 0)
            {
                row.MaintenanceWindowCount = 0;
                row.NextMaintenanceWindow = "None Assigned";
                row.MaintenanceWindowDetails = string.Empty;
                return;
            }

            var enabled = windows.Where(w => w.IsEnabled).ToList();
            row.MaintenanceWindowCount = enabled.Count;
            if (enabled.Count == 0)
            {
                row.NextMaintenanceWindow = $"{windows.Count} (All Disabled)";
                row.MaintenanceWindowDetails = string.Join("; ", windows.Select(w => $"{w.Name} [Disabled]"));
                return;
            }

            // Check for an active window or soonest upcoming start time
            MaintenanceWindowInfo? active = null;
            MaintenanceWindowInfo? next = null;
            DateTime? nextStart = null;

            foreach (var w in enabled)
            {
                if (w.StartTime.HasValue)
                {
                    var start = w.StartTime.Value;
                    var end = start.AddMinutes(Math.Max(0, w.DurationMinutes));
                    if (start <= now && end >= now)
                    {
                        active = w;
                        break;
                    }
                    if (start > now && (!nextStart.HasValue || start < nextStart.Value))
                    {
                        nextStart = start;
                        next = w;
                    }
                }
            }

            if (active != null)
            {
                row.NextMaintenanceWindow = $"ACTIVE NOW: {active.Name} ({active.DurationMinutes}m)";
            }
            else if (next != null && nextStart.HasValue)
            {
                row.NextMaintenanceWindow = $"{nextStart.Value:ddd yyyy-MM-dd HH:mm} ({next.DurationMinutes}m) - {next.Name}";
            }
            else
            {
                var first = enabled[0];
                row.NextMaintenanceWindow = $"{first.Name} ({first.DurationMinutes}m, {first.ServiceWindowType})";
            }

            row.MaintenanceWindowDetails = string.Join("; ", enabled.Select(w =>
                $"{w.Name} [{w.CollectionName}, {w.ServiceWindowType}, {w.DurationMinutes}m]"));
        }
    }
}
