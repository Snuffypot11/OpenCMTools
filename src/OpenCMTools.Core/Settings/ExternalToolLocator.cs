using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenCMTools.Core.Settings
{
    /// <summary>
    /// Auto-discovers optional Microsoft Configuration Manager companion tools
    /// (CMTrace.exe, OneTrace.exe, CmRcViewer.exe) from standard console/client folders
    /// and validates user-configured overrides.
    /// </summary>
    public static class ExternalToolLocator
    {
        public static string? ResolveCmTracePath(OpenCMToolsSettings? settings)
        {
            var configured = NormalizeExistingFile(settings?.CmTracePath);
            if (!string.IsNullOrEmpty(configured)) return configured;
            return AutoDetectCmTracePath();
        }

        public static string? ResolveOneTracePath(OpenCMToolsSettings? settings)
        {
            var configured = NormalizeExistingFile(settings?.OneTracePath);
            if (!string.IsNullOrEmpty(configured)) return configured;
            return AutoDetectOneTracePath();
        }

        public static string? ResolveCmRcViewerPath(OpenCMToolsSettings? settings)
        {
            var configured = NormalizeExistingFile(settings?.CmRcViewerPath);
            if (!string.IsNullOrEmpty(configured)) return configured;
            return AutoDetectCmRcViewerPath();
        }

        public static string? AutoDetectCmTracePath()
        {
            var candidates = new List<string>();
            foreach (var binDir in GetAdminConsoleBinCandidates())
            {
                candidates.Add(Path.Combine(binDir, "CMTrace.exe"));
                candidates.Add(Path.Combine(binDir, "i386", "CMTrace.exe"));
                var parent = Directory.GetParent(binDir)?.FullName;
                if (!string.IsNullOrEmpty(parent))
                {
                    candidates.Add(Path.Combine(parent!, "CMTrace.exe"));
                    candidates.Add(Path.Combine(parent!, "tools", "CMTrace.exe"));
                }
            }

            var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(winDir))
            {
                candidates.Add(Path.Combine(winDir, "CCM", "CMTrace.exe"));
                candidates.Add(Path.Combine(winDir, "System32", "CMTrace.exe"));
            }

            candidates.Add(@"C:\Program Files (x86)\Configuration Manager Support Center\CMTrace.exe");
            candidates.Add(@"C:\Program Files\Configuration Manager Support Center\CMTrace.exe");
            candidates.Add(@"C:\Tools\CMTrace.exe");

            return FindFirstExisting(candidates, "CMTrace.exe");
        }

        public static string? AutoDetectOneTracePath()
        {
            var candidates = new List<string>();
            foreach (var binDir in GetAdminConsoleBinCandidates())
            {
                candidates.Add(Path.Combine(binDir, "OneTrace.exe"));
                candidates.Add(Path.Combine(binDir, "SupportCenter", "OneTrace.exe"));
                var parent = Directory.GetParent(binDir)?.FullName;
                if (!string.IsNullOrEmpty(parent))
                {
                    candidates.Add(Path.Combine(parent!, "SupportCenter", "OneTrace.exe"));
                }
            }

            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(pf86))
            {
                candidates.Add(Path.Combine(pf86, "Configuration Manager Support Center", "OneTrace.exe"));
                candidates.Add(Path.Combine(pf86, "Microsoft Endpoint Manager", "Support Center", "OneTrace.exe"));
            }
            if (!string.IsNullOrWhiteSpace(pf))
            {
                candidates.Add(Path.Combine(pf, "Configuration Manager Support Center", "OneTrace.exe"));
                candidates.Add(Path.Combine(pf, "Microsoft Endpoint Manager", "Support Center", "OneTrace.exe"));
            }

            return FindFirstExisting(candidates, "OneTrace.exe");
        }

        public static string? AutoDetectCmRcViewerPath()
        {
            var candidates = new List<string>();
            foreach (var binDir in GetAdminConsoleBinCandidates())
            {
                candidates.Add(Path.Combine(binDir, "i386", "CmRcViewer.exe"));
                candidates.Add(Path.Combine(binDir, "CmRcViewer.exe"));
                var parent = Directory.GetParent(binDir)?.FullName;
                if (!string.IsNullOrEmpty(parent))
                {
                    candidates.Add(Path.Combine(parent!, "bin", "i386", "CmRcViewer.exe"));
                    candidates.Add(Path.Combine(parent!, "i386", "CmRcViewer.exe"));
                }
            }

            return FindFirstExisting(candidates, "CmRcViewer.exe");
        }

        public static PsExecValidationResult ValidateOptionalTool(string? configuredPath, string? autoDetectedPath, string friendlyName, params string[] expectedExeNames)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                if (!string.IsNullOrWhiteSpace(autoDetectedPath))
                {
                    return new PsExecValidationResult
                    {
                        IsConfigured = false,
                        IsValid = true,
                        Message = $"Auto-detected at '{autoDetectedPath}'."
                    };
                }
                return new PsExecValidationResult
                {
                    IsConfigured = false,
                    IsValid = false,
                    Message = $"{friendlyName} was not auto-detected. Browse to locate it (optional)."
                };
            }

            var trimmed = configuredPath!.Trim().Trim('"');
            if (!File.Exists(trimmed))
            {
                return new PsExecValidationResult
                {
                    IsConfigured = true,
                    IsValid = false,
                    Message = $"{friendlyName} was not found at '{trimmed}'."
                };
            }

            var fileName = Path.GetFileName(trimmed);
            if (expectedExeNames != null && expectedExeNames.Length > 0 &&
                !expectedExeNames.Any(n => string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase)))
            {
                return new PsExecValidationResult
                {
                    IsConfigured = true,
                    IsValid = true,
                    IsWarning = true,
                    Message = $"File exists ('{fileName}'), expected {string.Join(" / ", expectedExeNames)}."
                };
            }

            return new PsExecValidationResult
            {
                IsConfigured = true,
                IsValid = true,
                Message = $"{friendlyName} found at '{trimmed}'."
            };
        }

        private static IEnumerable<string> GetAdminConsoleBinCandidates()
        {
            var dirs = new List<string>();
            var envUi = Environment.GetEnvironmentVariable("SMS_ADMIN_UI_PATH");
            if (!string.IsNullOrWhiteSpace(envUi))
            {
                dirs.Add(envUi.Trim());
                var parent = Directory.GetParent(envUi.Trim())?.FullName;
                if (!string.IsNullOrEmpty(parent)) dirs.Add(parent!);
            }

            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(pf86))
            {
                dirs.Add(Path.Combine(pf86, "Microsoft Configuration Manager", "AdminConsole", "bin"));
                dirs.Add(Path.Combine(pf86, "Microsoft Endpoint Manager", "AdminConsole", "bin"));
                dirs.Add(Path.Combine(pf86, "ConfigMgr", "AdminConsole", "bin"));
            }

            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(pf))
            {
                dirs.Add(Path.Combine(pf, "Microsoft Configuration Manager", "AdminConsole", "bin"));
                dirs.Add(Path.Combine(pf, "Microsoft Endpoint Manager", "AdminConsole", "bin"));
            }

            return dirs.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static string? FindFirstExisting(IEnumerable<string> candidates, string exeName)
        {
            foreach (var c in candidates)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
                }
                catch { }
            }

            // Fallback: scan PATH environment variable
            try
            {
                var pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrWhiteSpace(pathEnv))
                {
                    foreach (var dir in pathEnv.Split(Path.PathSeparator))
                    {
                        if (string.IsNullOrWhiteSpace(dir)) continue;
                        var candidate = Path.Combine(dir.Trim(), exeName);
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            catch { }

            return null;
        }

        private static string? NormalizeExistingFile(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw!.Trim().Trim('"');
            try
            {
                return File.Exists(trimmed) ? trimmed : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
