using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    [DataContract]
    public sealed class LifecycleOverrideCatalog
    {
        [DataMember(Order = 1)]
        public List<WindowsBuildLifecycleEntry> WindowsBuilds { get; set; } = new List<WindowsBuildLifecycleEntry>();

        [DataMember(Order = 2)]
        public List<OfficeChannelMappingEntry> OfficeChannels { get; set; } = new List<OfficeChannelMappingEntry>();

        [DataMember(Order = 3)]
        public List<OfficeChannelVersionOverride> OfficeChannelLatestVersions { get; set; } = new List<OfficeChannelVersionOverride>();

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            WindowsBuilds = new List<WindowsBuildLifecycleEntry>();
            OfficeChannels = new List<OfficeChannelMappingEntry>();
            OfficeChannelLatestVersions = new List<OfficeChannelVersionOverride>();
        }
    }

    [DataContract]
    public sealed class OfficeChannelVersionOverride
    {
        [DataMember(Order = 1)]
        public string ChannelName { get; set; } = string.Empty;

        [DataMember(Order = 2)]
        public string LatestVersion { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class WindowsBuildLifecycleEntry
    {
        [DataMember(Order = 1)]
        public string BuildNumber { get; set; } = string.Empty;

        [DataMember(Order = 2)]
        public string DisplayVersion { get; set; } = string.Empty;

        /// <summary>ISO yyyy-MM-dd End of Servicing date for Enterprise/Education (or Server Extended/Mainstream).</summary>
        [DataMember(Order = 3)]
        public string EndOfServicingDate { get; set; } = string.Empty;

        /// <summary>Optional edition match hint (e.g., "Pro", "Enterprise", "LTSC", "Server"). Empty matches any edition.</summary>
        [DataMember(Order = 4)]
        public string EditionHint { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class OfficeChannelMappingEntry
    {
        [DataMember(Order = 1)]
        public string ChannelGuid { get; set; } = string.Empty;

        [DataMember(Order = 2)]
        public string ChannelName { get; set; } = string.Empty;
    }

    public sealed class ResolvedWindowsLifecycle
    {
        public string DisplayVersion { get; set; } = "Unknown";
        public DateTime? EndOfServicingDate { get; set; }
        public OsServicingStatus Status { get; set; } = OsServicingStatus.Unknown;
        public string Source { get; set; } = "Unknown";
    }

    /// <summary>
    /// Three-tier lifecycle &amp; channel currency service for Windows OS servicing and Microsoft 365 Apps:
    /// Tier 1: Live MECM SMS Provider metadata (Product Lifecycle / Software Updates / Upgrade Experience Indicators).
    /// Tier 2: Optional user-editable local JSON override (%AppData%\OpenCMTools\lifecycle-catalog.json or %ProgramData%\OpenCMTools\lifecycle-catalog.json).
    /// Tier 3: Built-in baseline table with graceful unknown-future-build handling.
    /// </summary>
    public static class LifecycleCatalogService
    {
        private static readonly Regex BuildNumberRegex = new Regex(@"(?:10\.0\.|6\.3\.|6\.1\.)?(?<build>\d{4,5})", RegexOptions.Compiled);
        private static readonly Regex VersionRegex = new Regex(@"(?<ver>\d+\.\d+\.\d+\.\d+)", RegexOptions.Compiled);
        private static readonly Regex GuidRegex = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);

        private static readonly List<WindowsBuildLifecycleEntry> BuiltInWindowsBuilds = new List<WindowsBuildLifecycleEntry>
        {
            // Windows 10 (Enterprise/Education EOS unless LTSC or Pro)
            new WindowsBuildLifecycleEntry { BuildNumber = "17763", DisplayVersion = "Win10 1809 LTSC", EditionHint = "LTSC", EndOfServicingDate = "2029-01-09" },
            new WindowsBuildLifecycleEntry { BuildNumber = "17763", DisplayVersion = "Win10 1809", EndOfServicingDate = "2021-05-11" },
            new WindowsBuildLifecycleEntry { BuildNumber = "18363", DisplayVersion = "Win10 1909", EndOfServicingDate = "2022-05-10" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19041", DisplayVersion = "Win10 2004", EndOfServicingDate = "2021-12-14" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19042", DisplayVersion = "Win10 20H2", EndOfServicingDate = "2023-05-09" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19043", DisplayVersion = "Win10 21H1", EndOfServicingDate = "2022-12-13" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19044", DisplayVersion = "Win10 21H2 LTSC", EditionHint = "LTSC", EndOfServicingDate = "2027-01-12" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19044", DisplayVersion = "Win10 21H2", EndOfServicingDate = "2024-06-11" },
            new WindowsBuildLifecycleEntry { BuildNumber = "19045", DisplayVersion = "Win10 22H2", EndOfServicingDate = "2025-10-14" },

            // Windows 11 (Enterprise/Education vs Pro EOS dates)
            new WindowsBuildLifecycleEntry { BuildNumber = "22000", DisplayVersion = "Win11 21H2", EndOfServicingDate = "2024-10-08" },
            new WindowsBuildLifecycleEntry { BuildNumber = "22621", DisplayVersion = "Win11 22H2", EditionHint = "Pro", EndOfServicingDate = "2024-10-08" },
            new WindowsBuildLifecycleEntry { BuildNumber = "22621", DisplayVersion = "Win11 22H2", EndOfServicingDate = "2025-10-14" },
            new WindowsBuildLifecycleEntry { BuildNumber = "22631", DisplayVersion = "Win11 23H2", EditionHint = "Pro", EndOfServicingDate = "2025-11-11" },
            new WindowsBuildLifecycleEntry { BuildNumber = "22631", DisplayVersion = "Win11 23H2", EndOfServicingDate = "2026-11-10" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26100", DisplayVersion = "Win11 24H2 LTSC", EditionHint = "LTSC", EndOfServicingDate = "2029-10-09" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26100", DisplayVersion = "Win11 24H2", EditionHint = "Pro", EndOfServicingDate = "2026-10-13" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26100", DisplayVersion = "Win11 24H2", EndOfServicingDate = "2027-10-12" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26200", DisplayVersion = "Win11 25H2", EditionHint = "Pro", EndOfServicingDate = "2027-10-12" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26200", DisplayVersion = "Win11 25H2", EndOfServicingDate = "2028-10-10" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26300", DisplayVersion = "Win11 26H2", EditionHint = "Pro", EndOfServicingDate = "2028-10-10" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26300", DisplayVersion = "Win11 26H2", EndOfServicingDate = "2029-10-09" },

            // Windows Server (Extended Support dates)
            new WindowsBuildLifecycleEntry { BuildNumber = "14393", DisplayVersion = "Server 2016", EditionHint = "Server", EndOfServicingDate = "2027-01-12" },
            new WindowsBuildLifecycleEntry { BuildNumber = "17763", DisplayVersion = "Server 2019", EditionHint = "Server", EndOfServicingDate = "2029-01-09" },
            new WindowsBuildLifecycleEntry { BuildNumber = "20348", DisplayVersion = "Server 2022", EditionHint = "Server", EndOfServicingDate = "2031-10-14" },
            new WindowsBuildLifecycleEntry { BuildNumber = "26100", DisplayVersion = "Server 2025", EditionHint = "Server", EndOfServicingDate = "2034-10-10" }
        };

        private const int HighestKnownWin11ClientBuild = 26300;
        private const int HighestKnownServerBuild = 26100;

        // Official Microsoft 365 Apps CDNBaseUrl channel GUIDs
        private static readonly Dictionary<string, string> BuiltInOfficeChannels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["492350f6-3a01-4f97-b9c0-c7c6ddf67d60"] = "Current Channel",
            ["64256afe-f5d9-4f86-8936-8840a6a4f5be"] = "Current Channel (Preview)",
            ["55336b82-a18d-4dd6-b5f6-9e5095c314a6"] = "Monthly Enterprise Channel",
            ["7ffbc6bf-bc32-4f92-8982-f9dd17fd3114"] = "Semi-Annual Enterprise Channel",
            ["b8f9b850-328d-4355-9145-c59439a0c4cf"] = "Semi-Annual Enterprise (Preview)",
            ["5440fd1f-7ecb-4221-8110-145efaa6372f"] = "Beta Channel",
            ["f2e724c1-748f-4b47-8fb8-8e0d210e9208"] = "Office LTSC 2019 Volume",
            ["5030841d-c919-4594-8d2d-84ae4f96e58e"] = "Office LTSC 2021 Volume",
            ["7983bac0-e531-40cf-be00-fd24fe66dc75"] = "Office LTSC 2024 Volume"
        };

        public static LifecycleOverrideCatalog? TryLoadLocalOverride(params string[] explicitPaths)
        {
            var candidates = new List<string>();
            if (explicitPaths != null && explicitPaths.Length > 0)
            {
                candidates.AddRange(explicitPaths.Where(p => !string.IsNullOrWhiteSpace(p)));
            }
            else
            {
                try
                {
                    var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    if (!string.IsNullOrWhiteSpace(appData))
                    {
                        candidates.Add(Path.Combine(appData, "OpenCMTools", "lifecycle-catalog.json"));
                    }
                    var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                    if (!string.IsNullOrWhiteSpace(programData))
                    {
                        candidates.Add(Path.Combine(programData, "OpenCMTools", "lifecycle-catalog.json"));
                    }
                }
                catch
                {
                }
            }

            foreach (var path in candidates)
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var text = File.ReadAllText(path).TrimStart('\uFEFF');
                    var bytes = System.Text.Encoding.UTF8.GetBytes(text);
                    using var stream = new MemoryStream(bytes);
                    var serializer = new DataContractJsonSerializer(typeof(LifecycleOverrideCatalog));
                    if (serializer.ReadObject(stream) is LifecycleOverrideCatalog cat)
                    {
                        return cat;
                    }
                }
                catch
                {
                    // Ignore malformed user override file rather than breaking dashboards
                }
            }

            return null;
        }

        public static string ExtractBuildNumber(string? osVersion)
        {
            if (string.IsNullOrWhiteSpace(osVersion)) return string.Empty;
            var match = BuildNumberRegex.Match(osVersion!.Trim());
            return match.Success ? match.Groups["build"].Value : osVersion.Trim();
        }

        public static ResolvedWindowsLifecycle ResolveWindowsLifecycle(
            string? osCaption,
            string? osVersion,
            DateTime? nowUtc = null,
            DateTime? mecmEndOfSupportDate = null,
            LifecycleOverrideCatalog? localOverride = null)
        {
            var now = (nowUtc ?? DateTime.UtcNow).Date;
            var build = ExtractBuildNumber(osVersion);
            var caption = osCaption ?? string.Empty;
            var result = new ResolvedWindowsLifecycle();

            // First determine friendly DisplayVersion from Local Override -> Built-In -> heuristic
            WindowsBuildLifecycleEntry? matchedOverride = FindBestBuildEntry(localOverride?.WindowsBuilds, build, caption);
            WindowsBuildLifecycleEntry? matchedBuiltIn = FindBestBuildEntry(BuiltInWindowsBuilds, build, caption);

            if (matchedOverride != null && !string.IsNullOrWhiteSpace(matchedOverride.DisplayVersion))
            {
                result.DisplayVersion = matchedOverride.DisplayVersion;
            }
            else if (matchedBuiltIn != null && !string.IsNullOrWhiteSpace(matchedBuiltIn.DisplayVersion))
            {
                result.DisplayVersion = matchedBuiltIn.DisplayVersion;
            }
            else if (!string.IsNullOrWhiteSpace(build))
            {
                if (caption.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0)
                    result.DisplayVersion = $"Server (Build {build})";
                else if (int.TryParse(build, out var num) && num >= 22000)
                    result.DisplayVersion = $"Win11 (Build {build})";
                else
                    result.DisplayVersion = $"Win (Build {build})";
            }

            // Tier 1: Live MECM Product Lifecycle date wins if present
            if (mecmEndOfSupportDate.HasValue)
            {
                result.EndOfServicingDate = mecmEndOfSupportDate.Value.Date;
                result.Source = "MECM Lifecycle";
            }
            // Tier 2: Local JSON override
            else if (matchedOverride != null && TryParseIsoDate(matchedOverride.EndOfServicingDate, out var overrideDate))
            {
                result.EndOfServicingDate = overrideDate;
                result.Source = "Local Override";
            }
            // Tier 3: Built-In baseline table
            else if (matchedBuiltIn != null && TryParseIsoDate(matchedBuiltIn.EndOfServicingDate, out var builtInDate))
            {
                result.EndOfServicingDate = builtInDate;
                result.Source = "Built-In Catalog";
            }
            else
            {
                result.Source = "Unknown";
            }

            if (result.EndOfServicingDate.HasValue)
            {
                var eos = result.EndOfServicingDate.Value;
                if (eos < now)
                    result.Status = OsServicingStatus.EndOfServicing;
                else if (eos <= now.AddDays(180))
                    result.Status = OsServicingStatus.ApproachingEos;
                else
                    result.Status = OsServicingStatus.Supported;
            }
            else if (int.TryParse(build, out var parsedBuild))
            {
                // Offline Forward Build Detection: a Windows build strictly newer than our highest known
                // supported release is mathematically an active/newer release (e.g., next H2 or Insider),
                // so classify it as Supported rather than Unknown without requiring any online lookup.
                bool isServer = caption.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
                if ((!isServer && parsedBuild > HighestKnownWin11ClientBuild) ||
                    (isServer && parsedBuild > HighestKnownServerBuild))
                {
                    result.Status = OsServicingStatus.Supported;
                    result.Source = "Forward Build Detection";
                }
                else
                {
                    result.Status = OsServicingStatus.Unknown;
                }
            }
            else
            {
                result.Status = OsServicingStatus.Unknown;
            }

            return result;
        }

        private static WindowsBuildLifecycleEntry? FindBestBuildEntry(
            IEnumerable<WindowsBuildLifecycleEntry>? entries,
            string build,
            string caption)
        {
            if (entries == null || string.IsNullOrWhiteSpace(build)) return null;

            var candidates = entries
                .Where(e => string.Equals(e.BuildNumber?.Trim(), build, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count == 0) return null;

            bool isServer = caption.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isLtsc = caption.IndexOf("LTSC", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          caption.IndexOf("LTSB", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isPro = caption.IndexOf("Pro", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         caption.IndexOf("Enterprise", StringComparison.OrdinalIgnoreCase) < 0 &&
                         caption.IndexOf("Education", StringComparison.OrdinalIgnoreCase) < 0;

            if (isServer)
            {
                var srv = candidates.FirstOrDefault(c => string.Equals(c.EditionHint, "Server", StringComparison.OrdinalIgnoreCase));
                if (srv != null) return srv;
            }

            if (isLtsc)
            {
                var ltsc = candidates.FirstOrDefault(c => string.Equals(c.EditionHint, "LTSC", StringComparison.OrdinalIgnoreCase));
                if (ltsc != null) return ltsc;
            }

            if (isPro)
            {
                var pro = candidates.FirstOrDefault(c => string.Equals(c.EditionHint, "Pro", StringComparison.OrdinalIgnoreCase));
                if (pro != null) return pro;
            }

            return candidates.FirstOrDefault(c => string.IsNullOrWhiteSpace(c.EditionHint)) ?? candidates.First();
        }

        public static string DecodeOffice365Channel(
            string? cdnBaseUrl,
            string? gpoChannel = null,
            string? updateChannel = null,
            LifecycleOverrideCatalog? localOverride = null)
        {
            // Check CDNBaseUrl GUID first, then UpdateChannel GUID, then GPOChannel friendly string
            foreach (var raw in new[] { cdnBaseUrl, updateChannel, gpoChannel })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var val = raw!.Trim();

                var guidMatch = GuidRegex.Match(val);
                if (guidMatch.Success)
                {
                    var guid = guidMatch.Value;
                    var overrideMatch = localOverride?.OfficeChannels?
                        .FirstOrDefault(c => string.Equals(c.ChannelGuid?.Trim(), guid, StringComparison.OrdinalIgnoreCase));
                    if (overrideMatch != null && !string.IsNullOrWhiteSpace(overrideMatch.ChannelName))
                    {
                        return overrideMatch.ChannelName;
                    }

                    if (BuiltInOfficeChannels.TryGetValue(guid, out var friendly))
                    {
                        return friendly;
                    }
                }

                // Friendly GPOChannel names (e.g. "MonthlyEnterprise", "Current", "Broad", "SemiAnnual")
                var normalized = NormalizeFriendlyChannelName(val);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    return normalized!;
                }
            }

            if (!string.IsNullOrWhiteSpace(cdnBaseUrl))
            {
                return $"Custom ({cdnBaseUrl!.Trim()})";
            }

            return "Unknown";
        }

        public static string? NormalizeFriendlyChannelName(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var s = text!.Trim();
            if (s.IndexOf("MonthlyEnterprise", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Monthly Enterprise", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Monthly Enterprise Channel";
            if (s.IndexOf("SemiAnnualPreview", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Semi-Annual Enterprise (Preview)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Semi-Annual Enterprise Channel (Preview)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Targeted", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Semi-Annual Enterprise (Preview)";
            if (s.IndexOf("SemiAnnual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Semi-Annual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Equals("Broad", StringComparison.OrdinalIgnoreCase))
                return "Semi-Annual Enterprise Channel";
            if (s.IndexOf("CurrentPreview", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Current Channel (Preview)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("FirstReleaseCurrent", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Current Channel (Preview)";
            if (s.Equals("Current", StringComparison.OrdinalIgnoreCase) ||
                s.IndexOf("Current Channel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Equals("Monthly", StringComparison.OrdinalIgnoreCase))
                return "Current Channel";
            if (s.IndexOf("Beta", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("InsiderFast", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Beta Channel";
            if (s.IndexOf("PerpetualVL2024", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Office LTSC 2024 Volume";
            if (s.IndexOf("PerpetualVL2021", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Office LTSC 2021 Volume";
            if (s.IndexOf("PerpetualVL2019", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Office LTSC 2019 Volume";
            return null;
        }

        public static string? TryExtractVersionFromTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;
            var match = VersionRegex.Match(title!);
            return match.Success ? match.Groups["ver"].Value : null;
        }

        public static int CompareVersions(string? v1, string? v2)
        {
            var has1 = Version.TryParse(v1?.Trim(), out var parsed1);
            var has2 = Version.TryParse(v2?.Trim(), out var parsed2);
            if (has1 && has2) return parsed1!.CompareTo(parsed2);
            if (has1) return 1;
            if (has2) return -1;
            return string.Compare(v1, v2, StringComparison.OrdinalIgnoreCase);
        }

        public static string FormatHexErrorCode(long? errorCode)
        {
            if (!errorCode.HasValue || errorCode.Value == 0) return string.Empty;
            var unsigned = unchecked((uint)errorCode.Value);
            return $"0x{unsigned:X8}";
        }

        public static string DescribeCommonErrorCode(long? errorCode)
        {
            if (!errorCode.HasValue || errorCode.Value == 0) return string.Empty;
            var unsigned = unchecked((uint)errorCode.Value);
            return unsigned switch
            {
                0x80070002 => "File not found (ERROR_FILE_NOT_FOUND)",
                0x80070005 => "Access denied (E_ACCESSDENIED)",
                0x80070070 => "Insufficient disk space (ERROR_DISK_FULL)",
                0x80070643 => "Fatal error during installation (ERROR_INSTALL_FAILURE)",
                0x80070652 => "Another installation is already in progress (ERROR_INSTALL_ALREADY_RUNNING)",
                0x80070BC2 => "Success — restart required to complete installation (ERROR_SUCCESS_REBOOT_REQUIRED)",
                0x800705B4 => "Operation timed out (ERROR_TIMEOUT)",
                0x80072EE2 => "WinHTTP connection timed out",
                0x80072EE7 => "DNS name could not be resolved",
                0x8024402C => "WSUS/Windows Update proxy or DNS resolution failed",
                0x87D00200 => "ConfigMgr: Download failed / invalid content",
                0x87D00213 => "ConfigMgr: Timeout occurred while waiting for action",
                0x87D00324 => "ConfigMgr: Application not detected after installation",
                0x87D00325 => "ConfigMgr: Application still detected after uninstall",
                0x87D00607 => "ConfigMgr: Content not found on any Distribution Point (check Boundary Groups)",
                0x87D00664 => "ConfigMgr: Updates handler job cancelled",
                0x87D00668 => "ConfigMgr: Software update still detected as actionable after apply",
                0x87D01106 => "ConfigMgr: Failed to verify executable file is valid or verify hash",
                0x87D01201 => "ConfigMgr: Content download failed (insufficient ccmcache size)",
                0x00000643 => "MSI 1603: Fatal error during installation",
                0x00000652 => "MSI 1618: Another installation is already in progress",
                0x00000653 => "MSI 1619: Installation package could not be opened",
                0x00000BC2 => "Exit 3010: Installed successfully — reboot required",
                0x40000015 => "Process terminated abnormally (STATUS_FATAL_APP_EXIT)",
                _ => string.Empty
            };
        }

        private static bool TryParseIsoDate(string? text, out DateTime date)
        {
            return DateTime.TryParseExact(
                text?.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out date);
        }
    }
}
