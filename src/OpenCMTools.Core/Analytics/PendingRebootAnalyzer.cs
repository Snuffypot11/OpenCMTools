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

        /// <summary>
        /// Combines SMS Provider Maintenance Windows (rich collection/window names &amp; enabled state) with
        /// client-evaluated CCM_ServiceWindow occurrences (exact active/next StartTime &amp; EndTime for recurring schedules,
        /// plus fallback visibility if SMS Provider is unavailable or RBAC-restricted on SMS_CollectionSettings).
        /// </summary>
        public static List<MaintenanceWindowInfo> MergeClientServiceWindows(
            IReadOnlyList<MaintenanceWindowInfo>? smsWindows,
            IReadOnlyList<MaintenanceWindowInfo>? clientWindows,
            DateTime? nowUtcOrLocal = null)
        {
            var now = nowUtcOrLocal ?? DateTime.Now;
            var merged = new List<MaintenanceWindowInfo>();
            var smsById = new Dictionary<string, MaintenanceWindowInfo>(StringComparer.OrdinalIgnoreCase);

            if (smsWindows != null)
            {
                foreach (var sw in smsWindows)
                {
                    var copy = new MaintenanceWindowInfo
                    {
                        ServiceWindowId = sw.ServiceWindowId,
                        CollectionId = sw.CollectionId,
                        CollectionName = sw.CollectionName,
                        Name = sw.Name,
                        Description = sw.Description,
                        ServiceWindowType = sw.ServiceWindowType,
                        Recurrence = sw.Recurrence,
                        IsEnabled = sw.IsEnabled,
                        StartTime = sw.StartTime,
                        EndTime = sw.EndTime,
                        DurationMinutes = sw.DurationMinutes,
                        Source = sw.Source
                    };
                    merged.Add(copy);
                    var key = NormalizeWindowGuid(copy.ServiceWindowId);
                    if (!string.IsNullOrEmpty(key) && !smsById.ContainsKey(key))
                    {
                        smsById[key] = copy;
                    }
                }
            }

            if (clientWindows == null || clientWindows.Count == 0)
            {
                return merged;
            }

            // Pick best (active or soonest upcoming) occurrence per client window ID
            foreach (var group in clientWindows.GroupBy(w => NormalizeWindowGuid(w.ServiceWindowId), StringComparer.OrdinalIgnoreCase))
            {
                var best = SelectBestOccurrence(group.ToList(), now);
                if (best == null) continue;

                if (!string.IsNullOrEmpty(group.Key) && smsById.TryGetValue(group.Key, out var existing))
                {
                    // Enrich SMS Provider definition with client's exact evaluated active/next occurrence
                    if (best.StartTime.HasValue) existing.StartTime = best.StartTime;
                    if (best.EndTime.HasValue) existing.EndTime = best.EndTime;
                    if (existing.DurationMinutes <= 0 && best.DurationMinutes > 0) existing.DurationMinutes = best.DurationMinutes;
                }
                else
                {
                    merged.Add(best);
                }
            }

            return merged;
        }

        private static string NormalizeWindowGuid(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return string.Empty;
            return id!.Trim().Trim('{', '}').ToUpperInvariant();
        }

        private static MaintenanceWindowInfo? SelectBestOccurrence(List<MaintenanceWindowInfo> occurrences, DateTime now)
        {
            MaintenanceWindowInfo? active = null;
            MaintenanceWindowInfo? next = null;

            foreach (var occ in occurrences)
            {
                if (!occ.StartTime.HasValue) continue;
                var start = occ.StartTime.Value;
                var end = occ.EndTime ?? start.AddMinutes(Math.Max(0, occ.DurationMinutes));
                if (start <= now && end >= now)
                {
                    active = occ;
                    break;
                }
                if (start > now && (next == null || start < next.StartTime!.Value))
                {
                    next = occ;
                }
            }

            return active ?? next ?? occurrences.FirstOrDefault();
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
                    var end = w.EndTime ?? start.AddMinutes(Math.Max(0, w.DurationMinutes));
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
                var recur = string.IsNullOrWhiteSpace(first.Recurrence) ? string.Empty : $"{first.Recurrence}, ";
                row.NextMaintenanceWindow = $"{first.Name} ({recur}{first.DurationMinutes}m, {first.ServiceWindowType})";
            }

            row.MaintenanceWindowDetails = string.Join("; ", enabled.Select(w =>
            {
                var recur = string.IsNullOrWhiteSpace(w.Recurrence) ? string.Empty : $", {w.Recurrence}";
                return $"{w.Name} [{w.CollectionName}, {w.ServiceWindowType}{recur}, {w.DurationMinutes}m]";
            }));
        }
    }
}
