using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class OsServicingReadinessAnalyzer
    {
        private static readonly string[] VersionPalette =
        {
            "#3182CE", "#38B2AC", "#805AD5", "#48BB78", "#ECC94B", "#ED8936", "#F56565", "#4299E1"
        };

        public static OsServicingScanResult Analyze(
            IEnumerable<OsServicingReadinessRow> rawRows,
            DateTime? nowUtc = null,
            LifecycleOverrideCatalog? localOverride = null)
        {
            var overrideCat = localOverride ?? LifecycleCatalogService.TryLoadLocalOverride();
            var now = nowUtc ?? DateTime.UtcNow;
            var result = new OsServicingScanResult();

            foreach (var row in rawRows ?? Enumerable.Empty<OsServicingReadinessRow>())
            {
                var lifecycle = LifecycleCatalogService.ResolveWindowsLifecycle(
                    row.OperatingSystem,
                    row.OsBuild,
                    now,
                    row.EndOfServicingDate,
                    overrideCat);

                row.DisplayVersion = lifecycle.DisplayVersion;
                row.EndOfServicingDate = lifecycle.EndOfServicingDate;
                row.ServicingStatus = lifecycle.Status;
                row.LifecycleSource = lifecycle.Source;

                EvaluateUpgradeReadiness(row);
                result.Rows.Add(row);
            }

            result.Rows = result.Rows
                .OrderBy(r => r.ServicingStatus == OsServicingStatus.EndOfServicing ? 0 : (r.ServicingStatus == OsServicingStatus.ApproachingEos ? 1 : 2))
                .ThenBy(r => r.UpgradeReadiness == OsReadinessState.NotReady ? 0 : 1)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            result.ReadinessSlices = BuildReadinessSlices(result.Rows);
            result.ServicingSlices = BuildServicingSlices(result.Rows);
            result.VersionSlices = BuildVersionSlices(result.Rows);

            return result;
        }

        public static List<PieSliceData> BuildReadinessSlices(IEnumerable<OsServicingReadinessRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<OsServicingReadinessRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Windows 11 Installed", Label = "Windows 11 Installed", Value = list.Count(r => r.UpgradeReadiness == OsReadinessState.AlreadyWindows11), ColorHex = "#3182CE" },
                new PieSliceData { Key = "Ready for Win11", Label = "Ready for Win11", Value = list.Count(r => r.UpgradeReadiness == OsReadinessState.Ready), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Not Ready / Blocked", Label = "Not Ready / Blocked", Value = list.Count(r => r.UpgradeReadiness == OsReadinessState.NotReady), ColorHex = "#F56565" },
                new PieSliceData { Key = "Unknown", Label = "Unknown", Value = list.Count(r => r.UpgradeReadiness == OsReadinessState.Unknown), ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildServicingSlices(IEnumerable<OsServicingReadinessRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<OsServicingReadinessRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Supported", Label = "Supported", Value = list.Count(r => r.ServicingStatus == OsServicingStatus.Supported), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Approaching EOS", Label = "Approaching EOS (<=180d)", Value = list.Count(r => r.ServicingStatus == OsServicingStatus.ApproachingEos), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "End of Servicing", Label = "End of Servicing", Value = list.Count(r => r.ServicingStatus == OsServicingStatus.EndOfServicing), ColorHex = "#F56565" },
                new PieSliceData { Key = "Unknown", Label = "Unknown", Value = list.Count(r => r.ServicingStatus == OsServicingStatus.Unknown), ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildVersionSlices(IEnumerable<OsServicingReadinessRow> rows)
        {
            var list = (rows ?? Enumerable.Empty<OsServicingReadinessRow>()).ToList();
            return list
                .GroupBy(r => string.IsNullOrWhiteSpace(r.DisplayVersion) ? "Unknown" : r.DisplayVersion, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select((g, idx) => new PieSliceData
                {
                    Key = g.Key,
                    Label = g.Key,
                    Value = g.Count(),
                    ColorHex = VersionPalette[idx % VersionPalette.Length]
                })
                .ToList();
        }

        private static void EvaluateUpgradeReadiness(OsServicingReadinessRow row)
        {
            var buildNumStr = LifecycleCatalogService.ExtractBuildNumber(row.OsBuild);
            int.TryParse(buildNumStr, out var buildNum);
            bool isServer = (row.OperatingSystem ?? string.Empty).IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isServer && (buildNum >= 22000 || (row.OperatingSystem ?? string.Empty).IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                row.UpgradeReadiness = OsReadinessState.AlreadyWindows11;
                row.BlockerReasons = "None";
                return;
            }

            if (isServer)
            {
                row.UpgradeReadiness = OsReadinessState.Unknown;
                row.BlockerReasons = "Server OS";
                return;
            }

            var blockers = new List<string>();

            // Priority 1: Live MECM Upgrade Experience Indicators (Appraiser RedReason / UpgExU)
            if (!string.IsNullOrWhiteSpace(row.RedReason) &&
                !string.Equals(row.RedReason, "None", StringComparison.OrdinalIgnoreCase))
            {
                blockers.Add($"Appraiser: {row.RedReason}");
            }

            // Hardware checks from MECM inventory
            if (!string.IsNullOrWhiteSpace(row.TpmStatus) &&
                !row.TpmStatus.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                if (row.TpmStatus.IndexOf("2.0", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    blockers.Add($"TPM ({row.TpmStatus})");
                }
            }

            if (string.Equals(row.SecureBootStatus, "Disabled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(row.SecureBootStatus, "Legacy BIOS", StringComparison.OrdinalIgnoreCase))
            {
                blockers.Add($"Secure Boot ({row.SecureBootStatus})");
            }

            if (row.TotalRamGb.HasValue && row.TotalRamGb.Value < 3.8)
            {
                blockers.Add($"RAM < 4 GB ({row.TotalRamGb.Value:0.0} GB)");
            }

            if (row.FreeDiskGb.HasValue && row.FreeDiskGb.Value < 20.0)
            {
                blockers.Add($"Free Disk < 20 GB ({row.FreeDiskGb.Value:0.0} GB)");
            }

            if (blockers.Count > 0 || string.Equals(row.UpgExU, "Red", StringComparison.OrdinalIgnoreCase))
            {
                row.UpgradeReadiness = OsReadinessState.NotReady;
                row.BlockerReasons = blockers.Count > 0 ? string.Join("; ", blockers) : "Appraiser Red";
            }
            else if (string.Equals(row.UpgExU, "Green", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(row.UpgExU, "Orange", StringComparison.OrdinalIgnoreCase) ||
                     (row.TpmStatus.IndexOf("2.0", StringComparison.OrdinalIgnoreCase) >= 0 &&
                      string.Equals(row.SecureBootStatus, "Enabled", StringComparison.OrdinalIgnoreCase)))
            {
                row.UpgradeReadiness = OsReadinessState.Ready;
                row.BlockerReasons = string.Equals(row.UpgExU, "Orange", StringComparison.OrdinalIgnoreCase)
                    ? "Advisory (Orange — Review Apps/Drivers)"
                    : "None";
            }
            else
            {
                row.UpgradeReadiness = OsReadinessState.Unknown;
                row.BlockerReasons = "Insufficient Hardware / Appraiser Inventory";
            }
        }
    }
}
