using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class ClientHealthAnalyzer
    {
        public static ClientHealthScanResult Analyze(
            IEnumerable<ClientHealthRow> rawRows,
            string? siteClientVersion,
            int staleDays = 14,
            DateTime? nowUtc = null)
        {
            var now = nowUtc ?? DateTime.UtcNow;
            var cutoff = now.AddDays(-Math.Max(1, staleDays));
            var normalizedSiteVer = siteClientVersion?.Trim() ?? string.Empty;
            var result = new ClientHealthScanResult { SiteClientVersion = normalizedSiteVer };

            foreach (var row in rawRows ?? Enumerable.Empty<ClientHealthRow>())
            {
                row.SiteClientVersion = normalizedSiteVer;
                row.IsVersionCurrent = row.HasClient &&
                    !string.IsNullOrWhiteSpace(normalizedSiteVer) &&
                    LifecycleCatalogService.CompareVersions(row.ClientVersion, normalizedSiteVer) >= 0;

                var issues = new List<string>();
                if (row.IsObsolete) issues.Add("Obsolete");
                if (!row.HasClient) issues.Add("No Client Installed");
                if (row.HasClient && !row.IsActive) issues.Add("Inactive");
                if (string.Equals(row.ClientCheckResult, "Failed", StringComparison.OrdinalIgnoreCase)) issues.Add("Client Check Failed");
                if (row.HasClient && !string.IsNullOrWhiteSpace(normalizedSiteVer) && !row.IsVersionCurrent) issues.Add("Outdated Client");
                if (row.HasClient && (!row.LastPolicyRequest.HasValue || row.LastPolicyRequest.Value < cutoff)) issues.Add($"Policy > {staleDays}d");
                if (row.HasClient && (!row.LastHardwareScan.HasValue || row.LastHardwareScan.Value < cutoff)) issues.Add($"HW Inv > {staleDays}d");
                if (row.HasPendingReboot) issues.Add($"Reboot ({row.PendingRebootState})");

                row.HealthIssues = issues.Count == 0 ? "None" : string.Join(", ", issues);

                if (row.IsObsolete)
                {
                    row.HealthBucket = ClientHealthBucket.Obsolete;
                }
                else if (!row.HasClient)
                {
                    row.HealthBucket = ClientHealthBucket.NoClient;
                }
                else if (!row.IsActive)
                {
                    row.HealthBucket = ClientHealthBucket.Inactive;
                }
                else if (string.Equals(row.ClientCheckResult, "Failed", StringComparison.OrdinalIgnoreCase) ||
                         (!row.LastPolicyRequest.HasValue || row.LastPolicyRequest.Value < cutoff) ||
                         (!row.LastHardwareScan.HasValue || row.LastHardwareScan.Value < cutoff))
                {
                    row.HealthBucket = ClientHealthBucket.Unhealthy;
                }
                else
                {
                    row.HealthBucket = ClientHealthBucket.Healthy;
                }

                result.Rows.Add(row);
            }

            result.Rows = result.Rows
                .OrderBy(r => r.HealthBucket == ClientHealthBucket.Healthy ? 1 : 0)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            result.HealthStatusSlices = BuildHealthStatusSlices(result.Rows);
            result.ClientCheckSlices = BuildClientCheckSlices(result.Rows);
            result.VersionCurrencySlices = BuildVersionCurrencySlices(result.Rows);

            return result;
        }

        public static List<PieSliceData> BuildHealthStatusSlices(IEnumerable<ClientHealthRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<ClientHealthRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Healthy", Label = "Healthy", Value = list.Count(r => r.HealthBucket == ClientHealthBucket.Healthy), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Unhealthy", Label = "Unhealthy / Stale", Value = list.Count(r => r.HealthBucket == ClientHealthBucket.Unhealthy), ColorHex = "#F56565" },
                new PieSliceData { Key = "Inactive", Label = "Inactive", Value = list.Count(r => r.HealthBucket == ClientHealthBucket.Inactive), ColorHex = "#ED8936" },
                new PieSliceData { Key = "No Client", Label = "No Client", Value = list.Count(r => r.HealthBucket == ClientHealthBucket.NoClient), ColorHex = "#A0AEC0" },
                new PieSliceData { Key = "Obsolete", Label = "Obsolete", Value = list.Count(r => r.HealthBucket == ClientHealthBucket.Obsolete), ColorHex = "#805AD5" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildClientCheckSlices(IEnumerable<ClientHealthRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<ClientHealthRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Passed", Label = "Passed", Value = list.Count(r => string.Equals(r.ClientCheckResult, "Passed", StringComparison.OrdinalIgnoreCase)), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Failed", Label = "Failed", Value = list.Count(r => string.Equals(r.ClientCheckResult, "Failed", StringComparison.OrdinalIgnoreCase)), ColorHex = "#F56565" },
                new PieSliceData { Key = "No Result", Label = "No Result", Value = list.Count(r => string.Equals(r.ClientCheckResult, "No Result", StringComparison.OrdinalIgnoreCase)), ColorHex = "#CBD5E0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildVersionCurrencySlices(IEnumerable<ClientHealthRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<ClientHealthRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Current", Label = "Current Version", Value = list.Count(r => r.VersionStatus == "Current"), ColorHex = "#3182CE" },
                new PieSliceData { Key = "Outdated", Label = "Outdated Version", Value = list.Count(r => r.VersionStatus == "Outdated"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "No Client", Label = "No Client", Value = list.Count(r => r.VersionStatus == "No Client"), ColorHex = "#A0AEC0" },
                new PieSliceData { Key = "Unknown", Label = "Unknown", Value = list.Count(r => r.VersionStatus == "Unknown"), ColorHex = "#CBD5E0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static string MapPendingRebootFlags(int clientState)
        {
            if (clientState <= 0) return "None";
            var reasons = new List<string>();
            if ((clientState & 1) != 0) reasons.Add("ConfigMgr");
            if ((clientState & 2) != 0) reasons.Add("File Rename");
            if ((clientState & 4) != 0) reasons.Add("Windows Update");
            if ((clientState & 8) != 0) reasons.Add("Add/Remove Feature");
            return reasons.Count == 0 ? "Pending" : string.Join(", ", reasons);
        }

        public static string MapClientCheckResult(int? evalResult)
        {
            return evalResult switch
            {
                1 => "Passed",
                2 => "Failed",
                _ => "No Result"
            };
        }
    }
}
