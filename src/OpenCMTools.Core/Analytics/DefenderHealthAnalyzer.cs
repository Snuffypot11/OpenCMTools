using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Shared analyzer and decoders for Microsoft Defender / Endpoint Protection telemetry
    /// from MECM SMS Provider WMI classes and live endpoint Defender WMI providers.
    /// </summary>
    public static class DefenderHealthAnalyzer
    {
        private static readonly string[] NeutralPalette =
        {
            "#3182CE", "#38B2AC", "#805AD5", "#ED8936", "#4299E1",
            "#48BB78", "#ECC94B", "#F56565", "#A0AEC0"
        };

        public static string GetDimensionDisplayName(DefenderAuditDimension dim) => dim switch
        {
            DefenderAuditDimension.ProtectionHealth => "Protection Health",
            DefenderAuditDimension.SignatureCurrency => "Signature Currency",
            DefenderAuditDimension.MdeOnboarding => "MDE / Sense Onboarding",
            DefenderAuditDimension.ThreatStatus => "Threat / Infection Status",
            DefenderAuditDimension.RealTimeProtection => "Real-Time Protection",
            DefenderAuditDimension.PendingActions => "Pending Actions",
            DefenderAuditDimension.ClientVersion => "Defender Platform Version",
            DefenderAuditDimension.EngineVersion => "Defender Engine Version",
            DefenderAuditDimension.DeploymentState => "EP Deployment State",
            _ => dim.ToString()
        };

        public static string GetDimensionValue(DefenderDeviceStatusRow row, DefenderAuditDimension dim)
        {
            if (row == null) return "Unknown";

            var val = dim switch
            {
                DefenderAuditDimension.ProtectionHealth => row.ProtectionHealth,
                DefenderAuditDimension.SignatureCurrency => row.SignatureCurrency,
                DefenderAuditDimension.MdeOnboarding => row.MdeOnboardingStatus,
                DefenderAuditDimension.ThreatStatus => row.InfectionStatus,
                DefenderAuditDimension.RealTimeProtection => row.RealTimeProtection,
                DefenderAuditDimension.PendingActions => row.PendingActionsSummary,
                DefenderAuditDimension.ClientVersion => string.IsNullOrWhiteSpace(row.ClientVersion) ? "Unknown" : row.ClientVersion,
                DefenderAuditDimension.EngineVersion => string.IsNullOrWhiteSpace(row.EngineVersion) ? "Unknown" : row.EngineVersion,
                DefenderAuditDimension.DeploymentState => string.IsNullOrWhiteSpace(row.DeploymentState) ? "Unknown" : row.DeploymentState,
                _ => "Unknown"
            };

            return string.IsNullOrWhiteSpace(val) ? "Unknown" : val.Trim();
        }

        public static DefenderDashboardSnapshot Analyze(
            IEnumerable<DefenderDeviceStatusRow> rawDevices,
            IEnumerable<DefenderThreatEventRow>? rawThreats = null,
            DateTime? nowUtc = null)
        {
            var referenceUtc = nowUtc ?? DateTime.UtcNow;
            var devices = (rawDevices ?? Enumerable.Empty<DefenderDeviceStatusRow>()).ToList();

            foreach (var d in devices)
            {
                NormalizeDeviceRow(d, referenceUtc);
            }

            var threats = (rawThreats ?? Enumerable.Empty<DefenderThreatEventRow>()).ToList();
            foreach (var t in threats)
            {
                NormalizeThreatRow(t);
            }

            var orderedDevices = devices
                .OrderBy(d => GetHealthSortRank(d.ProtectionHealth))
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var orderedThreats = threats
                .OrderByDescending(t => t.DetectionTime ?? DateTime.MinValue)
                .ThenBy(t => t.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new DefenderDashboardSnapshot
            {
                Devices = orderedDevices,
                Threats = orderedThreats
            };
        }

        private static int GetHealthSortRank(string health) => health switch
        {
            "At Risk" => 0,
            "Action Required" => 1,
            "Unmanaged / No Data" => 2,
            "Protected" => 3,
            _ => 4
        };

        private static void NormalizeDeviceRow(DefenderDeviceStatusRow d, DateTime referenceUtc)
        {
            // Antivirus & Real-Time Protection labels
            d.AntivirusEnabledLabel = d.AntivirusEnabled switch
            {
                true => "Enabled",
                false => "Disabled",
                null => d.EpEnabled == false ? "Disabled" : "Unknown"
            };

            d.RealTimeProtection = d.RtpEnabled switch
            {
                true => "Enabled",
                false => "Disabled",
                null => "Not Reported"
            };

            // Deployment & Policy state labels
            if (string.IsNullOrWhiteSpace(d.DeploymentState))
            {
                d.DeploymentState = d.DeploymentStateCode.HasValue
                    ? MapEpDeploymentState(d.DeploymentStateCode)
                    : (d.EpNotYetInstalledFlag == true ? "Not Installed" : "Unknown");
            }

            if (string.IsNullOrWhiteSpace(d.PolicyApplicationState))
            {
                d.PolicyApplicationState = MapEpPolicyState(d.PolicyApplicationStateCode);
            }

            // Signature age computation (prefer timestamp against referenceUtc, fall back to ReportedSignatureAgeDays)
            var latestSigTime = d.AntivirusSignatureUpdated ?? d.AntispywareSignatureUpdated;
            if (latestSigTime.HasValue)
            {
                var sigUtc = latestSigTime.Value.Kind == DateTimeKind.Local
                    ? latestSigTime.Value.ToUniversalTime()
                    : DateTime.SpecifyKind(latestSigTime.Value, DateTimeKind.Utc);
                var days = Math.Max(0.0, (referenceUtc - sigUtc).TotalDays);
                d.SignatureAgeDays = Math.Round(days, 1);
            }
            else if (d.ReportedSignatureAgeDays.HasValue && d.ReportedSignatureAgeDays.Value >= 0)
            {
                d.SignatureAgeDays = d.ReportedSignatureAgeDays.Value;
            }
            else
            {
                d.SignatureAgeDays = null;
            }

            d.SignatureAgeDisplay = d.SignatureAgeDays.HasValue
                ? d.SignatureAgeDays.Value.ToString("0.0", CultureInfo.InvariantCulture)
                : string.Empty;

            d.SignatureCurrency = d.SignatureAgeDays.HasValue
                ? ClassifySignatureCurrency(d.SignatureAgeDays.Value)
                : "No Signatures / Unknown";

            // Sync pending flags with ProductStatus bitmask
            if ((d.ProductStatusMask & 4u) != 0) d.PendingFullScan = true;
            if ((d.ProductStatusMask & 8u) != 0) d.PendingReboot = true;
            if ((d.ProductStatusMask & 16u) != 0) d.PendingManualSteps = true;
            if ((d.ProductStatusMask & 32768u) != 0) d.PendingOfflineScan = true;

            var pending = new List<string>();
            if (d.PendingReboot) pending.Add("Reboot");
            if (d.PendingFullScan) pending.Add("Full Scan");
            if (d.PendingOfflineScan) pending.Add("Offline Scan");
            if (d.PendingManualSteps) pending.Add("Manual Steps");
            d.PendingActionsSummary = pending.Count > 0 ? string.Join(", ", pending) : "None";

            d.ProductStatusSummary = DecodeProductStatusBitmask(d.ProductStatusMask);

            // Infection / Threat Status
            if (string.IsNullOrWhiteSpace(d.InfectionStatus))
            {
                if (d.InfectionStatusCode.HasValue)
                {
                    d.InfectionStatus = MapInfectionStatus(d.InfectionStatusCode);
                }
                else if (d.EpRemediationFailedFlag == true)
                {
                    d.InfectionStatus = "Remediation Failed";
                }
                else if (d.EpRecentlyCleanedOrThreatFlag(out var inferredStatus))
                {
                    d.InfectionStatus = inferredStatus;
                }
                else
                {
                    d.InfectionStatus = "No Threats";
                }
            }

            // MDE / Sense onboarding status
            d.MdeOnboardingStatus = MapMdeOnboardingStatus(d.MdeOnboardingStateCode, d.MdeSenseRunning);

            // Overall Protection Health
            bool hasEpTelemetry =
                d.EpEnabled.HasValue ||
                d.AntivirusEnabled.HasValue ||
                d.RtpEnabled.HasValue ||
                !string.IsNullOrWhiteSpace(d.ClientVersion) ||
                !string.IsNullOrWhiteSpace(d.AntivirusSignatureVersion) ||
                d.AntivirusSignatureUpdated.HasValue ||
                d.ProductStatusMask != 0 ||
                d.EpProtectedFlag == true ||
                d.EpAtRiskFlag == true ||
                d.EpUnhealthyFlag == true;

            bool isUnmanaged =
                d.EpNotYetInstalledFlag == true ||
                d.DeploymentStateCode == 1 ||
                d.DeploymentStateCode == 2 ||
                (!hasEpTelemetry && d.MdeOnboardingStateCode == null);

            if (isUnmanaged)
            {
                d.ProtectionHealth = "Unmanaged / No Data";
                if (!hasEpTelemetry && !d.InfectionStatusCode.HasValue)
                {
                    d.InfectionStatus = "Unknown";
                }
                return;
            }

            const uint atRiskMaskBits = 1u | 2u | 32u | 64u | 131072u | 262144u | 8388608u;
            const uint actionRequiredMaskBits = 4u | 8u | 16u | 32768u | 1048576u | 4194304u;

            bool isAtRisk =
                d.AntivirusEnabled == false ||
                d.EpEnabled == false ||
                d.RtpEnabled == false ||
                d.EpAtRiskFlag == true ||
                d.EpUnhealthyFlag == true ||
                d.EpRemediationFailedFlag == true ||
                d.InfectionStatusCode == 3 ||
                d.InfectionStatusCode == 4 ||
                d.DeploymentStateCode == 4 ||
                (d.ProductStatusMask & atRiskMaskBits) != 0 ||
                string.Equals(d.SignatureCurrency, "Stale (> 7d)", StringComparison.OrdinalIgnoreCase);

            if (isAtRisk)
            {
                d.ProtectionHealth = "At Risk";
                return;
            }

            bool isActionRequired =
                pending.Count > 0 ||
                (d.ProductStatusMask & actionRequiredMaskBits) != 0 ||
                string.Equals(d.SignatureCurrency, "4-7 Days Old", StringComparison.OrdinalIgnoreCase) ||
                d.PolicyApplicationStateCode == 2 ||
                d.DeploymentStateCode == 5 ||
                (d.MdeOnboardingStateCode == 1 && d.MdeSenseRunning == false);

            d.ProtectionHealth = isActionRequired ? "Action Required" : "Protected";
        }

        private static bool EpRecentlyCleanedOrThreatFlag(this DefenderDeviceStatusRow d, out string status)
        {
            if (d.EpAtRiskFlag == true)
            {
                status = "Active / Pending";
                return true;
            }
            status = string.Empty;
            return false;
        }

        private static void NormalizeThreatRow(DefenderThreatEventRow t)
        {
            if (string.IsNullOrWhiteSpace(t.Severity) || string.Equals(t.Severity, "Unknown", StringComparison.Ordinal))
            {
                t.Severity = MapThreatSeverity(t.SeverityId);
            }
            if (string.IsNullOrWhiteSpace(t.Category) || string.Equals(t.Category, "Unknown", StringComparison.Ordinal))
            {
                t.Category = MapThreatCategory(t.CategoryId);
            }
            if (string.IsNullOrWhiteSpace(t.DetectionSource) || string.Equals(t.DetectionSource, "Unknown", StringComparison.Ordinal))
            {
                t.DetectionSource = MapDetectionSource(t.DetectionSourceId);
            }
            if (string.IsNullOrWhiteSpace(t.CleaningAction) || string.Equals(t.CleaningAction, "Unknown", StringComparison.Ordinal))
            {
                t.CleaningAction = MapCleaningAction(t.CleaningActionId);
            }
            if (string.IsNullOrWhiteSpace(t.ActionOutcome) || string.Equals(t.ActionOutcome, "Unknown", StringComparison.Ordinal))
            {
                t.ActionOutcome = t.ActionSuccess switch
                {
                    true => "Succeeded",
                    false => "Failed",
                    null => "Unknown"
                };
            }
            if (string.IsNullOrWhiteSpace(t.PendingActions) || string.Equals(t.PendingActions, "None", StringComparison.Ordinal))
            {
                t.PendingActions = DecodePendingActionsBitmask(t.PendingActionsMask);
            }
            if (string.IsNullOrWhiteSpace(t.ErrorCodeHex))
            {
                t.ErrorCodeHex = FormatErrorCodeHex(t.ErrorCode);
            }
        }

        public static string ClassifySignatureCurrency(double ageDays)
        {
            if (ageDays <= 1.0) return "Current (<= 1d)";
            if (ageDays <= 3.0) return "2-3 Days Old";
            if (ageDays <= 7.0) return "4-7 Days Old";
            return "Stale (> 7d)";
        }

        public static string MapMdeOnboardingStatus(int? onboardingState, bool? senseRunning) => onboardingState switch
        {
            1 => senseRunning == false ? "Onboarded (Sense Stopped)" : "Onboarded (Sense Running)",
            0 => "Not Onboarded",
            null => "Not Reported",
            _ => $"State {onboardingState.Value}"
        };

        public static string MapEpDeploymentState(int? code) => code switch
        {
            1 => "Unmanaged",
            2 => "To Be Installed",
            3 => "Managed",
            4 => "Install Failed",
            5 => "Reboot Pending",
            null => "Unknown",
            _ => $"State {code.Value}"
        };

        public static string MapEpPolicyState(int? code) => code switch
        {
            1 => "Succeeded",
            2 => "Failed",
            null => "Unknown",
            _ => $"State {code.Value}"
        };

        public static string MapInfectionStatus(int? code) => code switch
        {
            1 => "No Threats",
            2 => "Recently Cleaned",
            3 => "Active / Pending",
            4 => "Remediation Failed",
            0 => "Unknown",
            null => "Unknown",
            _ => $"Status {code.Value}"
        };

        public static string DecodeProductStatusBitmask(uint mask)
        {
            if (mask == 0) return string.Empty;

            var flags = new List<string>();
            if ((mask & 1u) != 0) flags.Add("Service not running");
            if ((mask & 2u) != 0) flags.Add("No engine");
            if ((mask & 4u) != 0) flags.Add("Pending full scan");
            if ((mask & 8u) != 0) flags.Add("Pending reboot");
            if ((mask & 16u) != 0) flags.Add("Pending manual steps");
            if ((mask & 32u) != 0) flags.Add("AV sigs out of date");
            if ((mask & 64u) != 0) flags.Add("AS sigs out of date");
            if ((mask & 128u) != 0) flags.Add("No recent quick scan");
            if ((mask & 256u) != 0) flags.Add("No recent full scan");
            if ((mask & 512u) != 0) flags.Add("Scan in progress");
            if ((mask & 1024u) != 0) flags.Add("Clean in progress");
            if ((mask & 2048u) != 0) flags.Add("Samples pending");
            if ((mask & 32768u) != 0) flags.Add("Offline scan required");
            if ((mask & 131072u) != 0) flags.Add("Remediation failed critically");
            if ((mask & 262144u) != 0) flags.Add("Remediation failed");
            if ((mask & 1048576u) != 0) flags.Add("Platform out of date");
            if ((mask & 2097152u) != 0) flags.Add("Platform update in progress");
            if ((mask & 4194304u) != 0) flags.Add("Platform about to be outdated");
            if ((mask & 8388608u) != 0) flags.Add("Signature/platform EOL");

            if (flags.Count == 0 && (mask & 524288u) != 0)
            {
                return "Healthy (Well Initialized)";
            }

            return flags.Count > 0 ? string.Join(", ", flags) : $"0x{mask:X}";
        }

        public static string DecodePendingActionsBitmask(uint mask)
        {
            if (mask == 0) return "None";

            var actions = new List<string>();
            if ((mask & 4u) != 0) actions.Add("Full Scan");
            if ((mask & 8u) != 0) actions.Add("Reboot");
            if ((mask & 16u) != 0) actions.Add("Manual Steps");
            if ((mask & 32768u) != 0) actions.Add("Offline Scan");

            return actions.Count > 0 ? string.Join(", ", actions) : "None";
        }

        public static string MapThreatSeverity(int? severityId) => severityId switch
        {
            1 => "Low",
            2 => "Moderate",
            4 => "High",
            5 => "Severe",
            0 => "Unknown",
            null => "Unknown",
            _ => $"Severity {severityId.Value}"
        };

        public static string MapThreatCategory(int? categoryId) => categoryId switch
        {
            0 => "Invalid / Unknown",
            1 => "Adware",
            2 => "Spyware",
            3 => "Password Stealer",
            4 => "Trojan Downloader",
            5 => "Worm",
            6 => "Backdoor",
            7 => "Remote Access Trojan",
            8 => "Trojan",
            9 => "Email Flooder",
            10 => "Keylogger",
            11 => "Dialer",
            12 => "Monitoring Software",
            13 => "Browser Modifier",
            14 => "Cookie",
            15 => "Browser Plugin",
            16 => "AOL Exploit",
            17 => "Nuker",
            18 => "Security Disabler",
            19 => "Joke Program",
            20 => "Hostile ActiveX Control",
            21 => "Software Bundler",
            22 => "Stealth Notifier",
            23 => "Settings Modifier",
            24 => "Toolbar",
            25 => "Remote Control Software",
            26 => "Trojan FTP",
            27 => "Potentially Unwanted Software",
            28 => "ICQ Exploit",
            29 => "Trojan Telnet",
            30 => "Exploit",
            31 => "File Sharing Program",
            32 => "Malware Creation Tool",
            33 => "Remote Control Software",
            34 => "Tool",
            36 => "Trojan Denial of Service",
            37 => "Trojan Dropper",
            38 => "Trojan Mass Mailer",
            39 => "Trojan Monitoring Software",
            40 => "Trojan Proxy Server",
            42 => "Virus",
            43 => "Permitted / Known",
            44 => "Security Vulnerability",
            45 => "Security Assessment Tool",
            46 => "Suspicious Behavior",
            47 => "ASR Rule Block",
            null => "Unknown",
            _ => $"Category {categoryId.Value}"
        };

        public static string MapDetectionSource(int? sourceId) => sourceId switch
        {
            0 => "Unknown",
            1 => "User Scan",
            2 => "System Scan",
            3 => "Real-Time",
            4 => "IOAV (Browser/Downloads)",
            5 => "Network Inspection (NIS)",
            6 => "BHO",
            7 => "ELAM",
            8 => "Local Attestation",
            9 => "Remote Attestation",
            null => "Unknown",
            _ => $"Source {sourceId.Value}"
        };

        public static string MapCleaningAction(int? actionId) => actionId switch
        {
            0 => "Unknown",
            1 => "Clean",
            2 => "Quarantine",
            3 => "Remove",
            6 => "Allow",
            8 => "User Defined",
            9 => "No Action",
            10 => "Block",
            null => "Unknown",
            _ => $"Action {actionId.Value}"
        };

        public static string MapThreatStatus(int? statusId) => statusId switch
        {
            0 => "Unknown",
            1 => "Detected",
            2 => "Cleaned",
            3 => "Quarantined",
            4 => "Removed",
            5 => "Allowed",
            6 => "Blocked",
            101 => "Clean Failed",
            102 => "Quarantine Failed",
            103 => "Remove Failed",
            104 => "Allow Failed",
            105 => "Abandoned",
            107 => "Block Failed",
            null => "Unknown",
            _ => $"Status {statusId.Value}"
        };

        public static string FormatErrorCodeHex(int? errorCode)
        {
            if (!errorCode.HasValue || errorCode.Value == 0) return string.Empty;
            return $"0x{unchecked((uint)errorCode.Value):X8}";
        }

        public static List<PieSliceData> BuildSlices(IEnumerable<DefenderDeviceStatusRow> rows, DefenderAuditDimension dim)
        {
            var grouped = (rows ?? Enumerable.Empty<DefenderDeviceStatusRow>())
                .GroupBy(r => GetDimensionValue(r, dim), StringComparer.OrdinalIgnoreCase)
                .Select(g => new { Label = g.First() == null ? g.Key : GetDimensionValue(g.First(), dim), Key = g.Key, Count = g.Count() })
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var slices = new List<PieSliceData>(grouped.Count);
            for (int i = 0; i < grouped.Count; i++)
            {
                var g = grouped[i];
                slices.Add(new PieSliceData
                {
                    Key = g.Key,
                    Label = g.Label,
                    Value = g.Count,
                    ColorHex = ResolveSemanticColor(dim, g.Label, i)
                });
            }
            return slices;
        }

        private static string ResolveSemanticColor(DefenderAuditDimension dim, string label, int index)
        {
            var lower = (label ?? string.Empty).Trim().ToLowerInvariant();
            if (dim == DefenderAuditDimension.ProtectionHealth)
            {
                if (lower == "protected") return "#10B981";
                if (lower == "action required") return "#F59E0B";
                if (lower == "at risk") return "#EF4444";
                if (lower.Contains("unmanaged")) return "#9CA3AF";
            }
            else if (dim == DefenderAuditDimension.SignatureCurrency)
            {
                if (lower.StartsWith("current")) return "#10B981";
                if (lower.StartsWith("2-3")) return "#38BDF8";
                if (lower.StartsWith("4-7")) return "#F59E0B";
                if (lower.StartsWith("stale")) return "#EF4444";
                if (lower.Contains("unknown")) return "#9CA3AF";
            }
            else if (dim == DefenderAuditDimension.MdeOnboarding)
            {
                if (lower.Contains("sense running")) return "#10B981";
                if (lower.Contains("sense stopped")) return "#F59E0B";
                if (lower == "not onboarded") return "#EF4444";
                if (lower == "not reported") return "#9CA3AF";
            }
            else if (dim == DefenderAuditDimension.ThreatStatus)
            {
                if (lower == "no threats") return "#10B981";
                if (lower == "recently cleaned") return "#38BDF8";
                if (lower.Contains("active") || lower.Contains("failed")) return "#EF4444";
                if (lower == "unknown") return "#9CA3AF";
            }
            else if (dim == DefenderAuditDimension.RealTimeProtection)
            {
                if (lower == "enabled") return "#10B981";
                if (lower == "disabled") return "#EF4444";
                if (lower.Contains("not reported") || lower == "unknown") return "#9CA3AF";
            }
            else if (dim == DefenderAuditDimension.PendingActions)
            {
                if (lower == "none") return "#10B981";
                if (lower.Contains("reboot") || lower.Contains("offline")) return "#EF4444";
                return "#F59E0B";
            }
            else if (dim == DefenderAuditDimension.DeploymentState)
            {
                if (lower == "managed") return "#10B981";
                if (lower == "install failed") return "#EF4444";
                if (lower == "reboot pending" || lower == "to be installed") return "#F59E0B";
                if (lower == "unmanaged" || lower == "not installed" || lower == "unknown") return "#9CA3AF";
            }

            return NeutralPalette[index % NeutralPalette.Length];
        }

        public static bool IsDeleteAgedThreatDataTask(string? taskName, string? itemName)
        {
            static bool MatchesSingle(string? candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate)) return false;
                var trimmed = candidate!.Trim();
                if (string.Equals(trimmed, "Delete Aged Threat Data", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                bool hasThreat = trimmed.IndexOf("Threat", StringComparison.OrdinalIgnoreCase) >= 0;
                bool hasAgeVerb = trimmed.IndexOf("Delete", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  trimmed.IndexOf("Aged", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isHealthStatusTask = trimmed.IndexOf("Health", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                          trimmed.IndexOf("Status", StringComparison.OrdinalIgnoreCase) >= 0;

                return hasThreat && hasAgeVerb && !isHealthStatusTask;
            }

            return MatchesSingle(taskName) || MatchesSingle(itemName);
        }

        public static string FormatThreatRetentionBanner(int? retentionDays, bool? taskEnabled, string? taskName)
        {
            var displayTask = string.IsNullOrWhiteSpace(taskName) ? "Delete Aged Threat Data" : taskName!.Trim();
            static string FormatDays(int d) => d == 1 ? "1 day" : $"{d} days";

            if (taskEnabled == true)
            {
                if (retentionDays.HasValue && retentionDays.Value > 0)
                {
                    var daysLabel = FormatDays(retentionDays.Value);
                    return $"MECM Threat History Retention: {daysLabel} — controlled by Site Maintenance Task '{displayTask}' (Enabled). Detections older than {daysLabel} are purged by MECM.";
                }

                return $"MECM Threat History Retention: Controlled by Site Maintenance Task '{displayTask}' (Enabled; retention threshold not reported, MECM default is 30 days).";
            }

            if (taskEnabled == false)
            {
                if (retentionDays.HasValue && retentionDays.Value > 0)
                {
                    var daysLabel = FormatDays(retentionDays.Value);
                    return $"MECM Threat History Retention: Unlimited — Site Maintenance Task '{displayTask}' is currently Disabled (configured threshold: {daysLabel}).";
                }

                return $"MECM Threat History Retention: Unlimited — Site Maintenance Task '{displayTask}' is currently Disabled.";
            }

            return "MECM Threat History Retention: Unable to read Site Maintenance Task 'Delete Aged Threat Data' from SMS Provider (MECM default retention is 30 days).";
        }

        public static List<DefenderDeviceStatusRow> ApplyFilters(
            IEnumerable<DefenderDeviceStatusRow> rows,
            IReadOnlyDictionary<DefenderAuditDimension, string> activeFilters)
        {
            var list = (rows ?? Enumerable.Empty<DefenderDeviceStatusRow>()).ToList();
            if (activeFilters == null || activeFilters.Count == 0) return list;

            return list.Where(row =>
            {
                foreach (var kv in activeFilters)
                {
                    if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                    var dimVal = GetDimensionValue(row, kv.Key);
                    if (!string.Equals(dimVal, kv.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                return true;
            }).ToList();
        }
    }
}
