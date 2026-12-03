using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Parses CMTrace-formatted Configuration Manager logs (&lt;![LOG[...]LOG]!&gt;&lt;time="..." date="..." ...&gt;),
    /// falls back cleanly for plain-text logs, merges multiple logs chronologically, and decodes common
    /// ConfigMgr / Windows / MSI / WSUS / WinHTTP hex and decimal error codes.
    /// </summary>
    public static class CmTraceLogParser
    {
        private static readonly Regex CmTraceEntryRegex = new Regex(
            @"<!\[LOG\[(?<msg>.*?)\]LOG\]!><time=""(?<time>[^""]*)""\s+date=""(?<date>[^""]*)""\s+component=""(?<comp>[^""]*)""\s+context=""(?<ctx>[^""]*)""\s+type=""(?<type>\d*)""\s+thread=""(?<thread>[^""]*)""\s+file=""(?<file>[^""]*)"">",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly Dictionary<string, string> ExtraErrorCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["0x00000000"] = "ERROR_SUCCESS — Operation completed successfully.",
            ["0x00000002"] = "ERROR_FILE_NOT_FOUND — The system cannot find the file specified.",
            ["0x00000003"] = "ERROR_PATH_NOT_FOUND — The system cannot find the path specified.",
            ["0x00000005"] = "ERROR_ACCESS_DENIED — Access is denied.",
            ["0x00000035"] = "ERROR_BAD_NETPATH — The network path was not found.",
            ["0x00000643"] = "ERROR_INSTALL_FAILURE (1603) — Fatal error during MSI installation.",
            ["0x00000652"] = "ERROR_INSTALL_ALREADY_RUNNING (1618) — Another installation is already in progress.",
            ["0x00000BC2"] = "ERROR_SUCCESS_REBOOT_REQUIRED (3010) — Success; a system restart is required.",
            ["0x80004005"] = "E_FAIL — Unspecified error (often missing permissions, broken WMI, or network failure).",
            ["0x80041002"] = "WBEM_E_NOT_FOUND — WMI class, namespace, or object not found.",
            ["0x80041003"] = "WBEM_E_ACCESS_DENIED — Access denied to WMI namespace or class.",
            ["0x8004100E"] = "WBEM_E_INVALID_NAMESPACE — Invalid WMI namespace (ConfigMgr client may not be installed).",
            ["0x80041010"] = "WBEM_E_INVALID_CLASS — Invalid WMI class.",
            ["0x80070002"] = "ERROR_FILE_NOT_FOUND — File or payload not found.",
            ["0x80070005"] = "E_ACCESSDENIED — Access is denied.",
            ["0x80070020"] = "ERROR_SHARING_VIOLATION — File is in use by another process.",
            ["0x80070070"] = "ERROR_DISK_FULL — Not enough disk space.",
            ["0x80070490"] = "ERROR_NOT_FOUND — Element not found (often CBS/Windows Update store issue).",
            ["0x800705B4"] = "ERROR_TIMEOUT — Operation returned because the timeout period expired.",
            ["0x80070643"] = "ERROR_INSTALL_FAILURE (1603) — Fatal error during installation.",
            ["0x80070652"] = "ERROR_INSTALL_ALREADY_RUNNING (1618) — Another MSI installation is in progress.",
            ["0x800706BA"] = "RPC_S_SERVER_UNAVAILABLE — The RPC server is unavailable (firewall or offline).",
            ["0x80072EE2"] = "ERROR_WINHTTP_TIMEOUT — Request to MP/DP/SUP timed out.",
            ["0x80072EE7"] = "ERROR_WINHTTP_NAME_NOT_RESOLVED — Server hostname could not be resolved via DNS.",
            ["0x80072EFD"] = "ERROR_WINHTTP_CANNOT_CONNECT — Cannot connect to server port (firewall or IIS down).",
            ["0x80072F78"] = "ERROR_WINHTTP_INVALID_SERVER_RESPONSE — Invalid HTTP response from MP/DP/WSUS.",
            ["0x80072F8F"] = "ERROR_WINHTTP_SECURE_FAILURE — TLS/SSL certificate or cipher negotiation failure.",
            ["0x80092004"] = "CRYPT_E_NOT_FOUND — Certificate or cryptographic object not found.",
            ["0x80200010"] = "BG_E_INSUFFICIENT_HTTP_SUPPORT — BITS requires HTTP/1.1 range support on the DP.",
            ["0x80240017"] = "WU_E_NOT_APPLICABLE — Update is not applicable to this machine.",
            ["0x80240022"] = "WU_E_ALL_UPDATES_FAILED — Operation failed for all updates.",
            ["0x8024401C"] = "WU_E_PT_HTTP_STATUS_REQUEST_TIMEOUT — HTTP 408 timeout contacting WSUS/SUP.",
            ["0x80244022"] = "WU_E_PT_HTTP_STATUS_SERVICE_UNAVAIL — HTTP 503 WSUS application pool overloaded or stopped.",
            ["0x8024402C"] = "WU_E_PT_WINHTTP_NAME_NOT_RESOLVED — WSUS/SUP hostname could not be resolved.",
            ["0x87D00200"] = "CCM — Unable to connect to WMI or Policy/Content location unavailable.",
            ["0x87D00215"] = "CCM — Item not found (often missing policy or content on DP).",
            ["0x87D00231"] = "CCM — Transient error; client will retry.",
            ["0x87D00324"] = "CCM — Application was not detected after installation completed.",
            ["0x87D00325"] = "CCM — Application was still detected after uninstall completed.",
            ["0x87D00607"] = "CCM — Content not found on any Distribution Point in the client's Boundary Group.",
            ["0x87D00664"] = "CCM — Updates handler job was cancelled.",
            ["0x87D00667"] = "CCM — No current or future service (maintenance) window exists to install software updates.",
            ["0x87D00668"] = "CCM — Software update still detected as actionable after apply.",
            ["0x87D00669"] = "CCM — Not able to get software updates content locations.",
            ["0x87D0070C"] = "CCM — Software update installation requires a restart before continuing.",
            ["0x87D01106"] = "CCM — Failed to verify executable file is valid or to construct the associated command line.",
            ["0x87D01201"] = "CCM — Content download failed (hash mismatch or DP transfer failure).",
            ["0x87D01202"] = "CCM — Content hash verification failed."
        };

        public static List<CmTraceLogEntry> Parse(string rawContent, string sourceFile)
        {
            var entries = new List<CmTraceLogEntry>();
            if (string.IsNullOrEmpty(rawContent))
            {
                return entries;
            }

            var matches = CmTraceEntryRegex.Matches(rawContent);
            if (matches.Count > 0)
            {
                foreach (Match m in matches)
                {
                    var severity = ParseSeverity(m.Groups["type"].Value);
                    var ts = ParseCmTraceTimestamp(m.Groups["date"].Value, m.Groups["time"].Value);
                    entries.Add(new CmTraceLogEntry
                    {
                        Timestamp = ts,
                        SourceFile = sourceFile,
                        Component = m.Groups["comp"].Value,
                        Context = m.Groups["ctx"].Value,
                        Thread = m.Groups["thread"].Value,
                        FileReference = m.Groups["file"].Value,
                        Severity = severity,
                        Message = m.Groups["msg"].Value.Trim()
                    });
                }
                return entries;
            }

            // Plain-text fallback (e.g., WindowsUpdate.log, client.msi.log, setupact.log)
            var lines = rawContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (var rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                var line = rawLine.TrimEnd();
                var sev = InferPlainTextSeverity(line);
                entries.Add(new CmTraceLogEntry
                {
                    Timestamp = TryExtractLeadingTimestamp(line),
                    SourceFile = sourceFile,
                    Component = string.Empty,
                    Severity = sev,
                    Message = line
                });
            }

            return entries;
        }

        public static List<CmTraceLogEntry> MergeChronologically(IEnumerable<IEnumerable<CmTraceLogEntry>> logStreams)
        {
            var merged = new List<CmTraceLogEntry>();
            if (logStreams == null) return merged;

            foreach (var stream in logStreams)
            {
                if (stream != null) merged.AddRange(stream);
            }

            return merged
                .OrderBy(e => e.Timestamp ?? DateTime.MinValue)
                .ToList();
        }

        public static string LookupErrorCode(string? input, Func<int, string?>? win32FallbackFormatter = null)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return "Enter a hex (e.g. 0x87D00607, 0x80070005) or decimal (e.g. -2016410105, 1603, 3010) error code.";
            }

            var cleaned = input!.Trim();
            int codeValue;
            string hexKey;

            if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (!uint.TryParse(cleaned.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var uVal))
                {
                    return $"Invalid hexadecimal error code '{cleaned}'.";
                }
                codeValue = unchecked((int)uVal);
                hexKey = $"0x{uVal:X8}";
            }
            else if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sVal))
            {
                codeValue = sVal;
                hexKey = $"0x{unchecked((uint)sVal):X8}";
            }
            else if (uint.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bareHex) &&
                     cleaned.Any(c => (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
            {
                codeValue = unchecked((int)bareHex);
                hexKey = $"0x{bareHex:X8}";
            }
            else
            {
                return $"Could not parse '{cleaned}' as a hex or decimal error code.";
            }

            if (ExtraErrorCodes.TryGetValue(hexKey, out var known))
            {
                return $"{hexKey} ({codeValue}): {known}";
            }

            var fromCatalog = LifecycleCatalogService.DescribeCommonErrorCode(codeValue);
            if (!string.IsNullOrWhiteSpace(fromCatalog) && !fromCatalog.StartsWith("Error 0x", StringComparison.OrdinalIgnoreCase))
            {
                return $"{hexKey} ({codeValue}): {fromCatalog}";
            }

            if (win32FallbackFormatter != null)
            {
                var osText = win32FallbackFormatter(codeValue);
                if (!string.IsNullOrWhiteSpace(osText))
                {
                    return $"{hexKey} ({codeValue}): {osText!.Trim()}";
                }
            }

            return $"{hexKey} ({codeValue}): No built-in description found for this code.";
        }

        private static CmTraceSeverity ParseSeverity(string raw)
        {
            if (raw == "3") return CmTraceSeverity.Error;
            if (raw == "2") return CmTraceSeverity.Warning;
            return CmTraceSeverity.Info;
        }

        private static DateTime? ParseCmTraceTimestamp(string dateStr, string timeStr)
        {
            if (string.IsNullOrWhiteSpace(dateStr) || string.IsNullOrWhiteSpace(timeStr))
            {
                return null;
            }

            // Strip timezone offset suffix from timeStr (e.g. "14:23:05.123+480" or "14:23:05.123-300")
            var cleanTime = timeStr.Trim();
            int plusIdx = cleanTime.IndexOf('+');
            int minusIdx = cleanTime.IndexOf('-');
            int tzIdx = plusIdx >= 0 ? plusIdx : minusIdx;
            if (tzIdx > 0)
            {
                cleanTime = cleanTime.Substring(0, tzIdx);
            }

            var combined = $"{dateStr.Trim()} {cleanTime}";
            string[] formats =
            {
                "M-d-yyyy HH:mm:ss.fffffff",
                "M-d-yyyy HH:mm:ss.fff",
                "M-d-yyyy HH:mm:ss",
                "yyyy-MM-dd HH:mm:ss.fff",
                "yyyy-MM-dd HH:mm:ss"
            };

            if (DateTime.TryParseExact(combined, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return dt;
            }

            return DateTime.TryParse(combined, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)
                ? dt
                : (DateTime?)null;
        }

        private static CmTraceSeverity InferPlainTextSeverity(string line)
        {
            if (line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("fatal", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return CmTraceSeverity.Error;
            }
            if (line.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return CmTraceSeverity.Warning;
            }
            return CmTraceSeverity.Info;
        }

        private static DateTime? TryExtractLeadingTimestamp(string line)
        {
            if (line.Length < 19) return null;
            var prefix = line.Substring(0, Math.Min(23, line.Length));
            if (DateTime.TryParse(prefix, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return dt;
            }
            return null;
        }
    }
}
