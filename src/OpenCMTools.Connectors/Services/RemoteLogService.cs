using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Connectors.Services
{
    /// <summary>
    /// Native SMB ConfigMgr remote log enumerator, non-locking reader, Win32 FormatMessage error lookup,
    /// and CMTrace / OneTrace external launcher.
    /// </summary>
    public sealed class RemoteLogService
    {
        private static readonly (string FolderLabel, string RelativeSharePath)[] StandardLogFolders =
        {
            ("Client Logs", @"C$\Windows\CCM\Logs"),
            ("Setup Logs", @"C$\Windows\ccmsetup\Logs"),
            ("OSD / TS Logs", @"C$\Windows\CCM\Logs\SMSTSLog"),
            ("OSD / TS Logs", @"C$\_SMSTaskSequence\Logs"),
            ("OSD / TS Logs", @"C$\Windows\Temp\SMSTSLog")
        };

        public Task<IReadOnlyList<RemoteLogFileInfo>> DiscoverLogsAsync(TargetDevice device, CancellationToken ct = default)
        {
            return Task.Run<IReadOnlyList<RemoteLogFileInfo>>(() =>
            {
                ct.ThrowIfCancellationRequested();
                var host = device.ConnectAddress;
                var results = new List<RemoteLogFileInfo>();
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                bool anyFolderAccessible = false;
                Exception? firstError = null;

                foreach (var folder in StandardLogFolders)
                {
                    ct.ThrowIfCancellationRequested();
                    var uncDir = $@"\\{host}\{folder.RelativeSharePath}";
                    try
                    {
                        if (!Directory.Exists(uncDir)) continue;
                        anyFolderAccessible = true;

                        var dirInfo = new DirectoryInfo(uncDir);
                        foreach (var fi in dirInfo.EnumerateFiles("*.lo*", SearchOption.TopDirectoryOnly))
                        {
                            ct.ThrowIfCancellationRequested();
                            var ext = fi.Extension;
                            if (!string.Equals(ext, ".log", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(ext, ".lo_", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (!seenPaths.Add(fi.FullName)) continue;

                            var meta = ConfigMgrLogCatalog.Describe(fi.Name);
                            results.Add(new RemoteLogFileInfo
                            {
                                FileName = fi.Name,
                                FullUncPath = fi.FullName,
                                FolderLabel = folder.FolderLabel,
                                SizeBytes = fi.Length,
                                LastWriteTime = fi.LastWriteTime,
                                Category = meta.Category,
                                Description = meta.Description
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        if (firstError == null) firstError = ex;
                    }
                }

                if (!anyFolderAccessible && firstError != null)
                {
                    throw new IOException($"Could not access remote log shares on '{host}': {firstError.Message}", firstError);
                }

                return results
                    .OrderByDescending(r => r.LastWriteTime)
                    .ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }, ct);
        }

        public Task<List<CmTraceLogEntry>> ReadAndMergeLogsAsync(
            IEnumerable<RemoteLogFileInfo> logFiles,
            int maxBytesPerFile = 4 * 1024 * 1024,
            CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                var streams = new List<List<CmTraceLogEntry>>();
                foreach (var log in logFiles ?? Enumerable.Empty<RemoteLogFileInfo>())
                {
                    ct.ThrowIfCancellationRequested();
                    var raw = ReadLogTextNonLocking(log.FullUncPath, maxBytesPerFile);
                    var parsed = CmTraceLogParser.Parse(raw, log.FileName);
                    streams.Add(parsed);
                }

                return streams.Count == 1
                    ? streams[0]
                    : CmTraceLogParser.MergeChronologically(streams);
            }, ct);
        }

        public static string ReadLogTextNonLocking(string uncPath, int maxBytes = 4 * 1024 * 1024)
        {
            using var fs = new FileStream(uncPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = fs.Length;
            if (length == 0) return string.Empty;

            if (length > maxBytes)
            {
                fs.Seek(length - maxBytes, SeekOrigin.Begin);
            }

            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            // If we sought mid-file, skip any partial first entry until the next <![LOG[ marker
            if (length > maxBytes)
            {
                int firstMarker = text.IndexOf("<![LOG[", StringComparison.Ordinal);
                if (firstMarker > 0)
                {
                    text = text.Substring(firstMarker);
                }
            }
            return text;
        }

        public Task<List<(RemoteLogFileInfo Log, long SizeBytes, DateTime LastWriteTime, bool Changed)>> CheckLogFileChangesAsync(
            IEnumerable<RemoteLogFileInfo> logFiles,
            CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                var updates = new List<(RemoteLogFileInfo Log, long SizeBytes, DateTime LastWriteTime, bool Changed)>();
                foreach (var log in logFiles ?? Enumerable.Empty<RemoteLogFileInfo>())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(log.FullUncPath);
                        if (!fi.Exists) continue;
                        bool changed = fi.Length != log.SizeBytes || fi.LastWriteTime != log.LastWriteTime;
                        updates.Add((log, fi.Length, fi.LastWriteTime, changed));
                    }
                    catch
                    {
                        // Ignore transient SMB/file rotation race
                    }
                }
                return updates;
            }, ct);
        }

        public static string? FormatWin32Error(int code)
        {
            try
            {
                var msg = new Win32Exception(code).Message;
                return string.IsNullOrWhiteSpace(msg) ? null : msg;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Launches CMTrace.exe or OneTrace.exe for the given UNC log path(s).
        /// Because CMTrace.exe does not accept multiple space-separated file paths on a single command line,
        /// each selected log is passed in its own invocation (with a brief stagger so single-instance MDI/tab
        /// handoff opens each log cleanly in its own tab/window).
        /// </summary>
        public static void LaunchExternalViewer(string executablePath, IEnumerable<string> uncLogPaths)
        {
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                throw new FileNotFoundException($"Log viewer executable was not found at '{executablePath}'.");
            }

            var paths = (uncLogPaths ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (paths.Count == 0)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = executablePath,
                    UseShellExecute = true
                });
                return;
            }

            for (int i = 0; i < paths.Count; i++)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = executablePath,
                    Arguments = $"\"{paths[i]}\"",
                    UseShellExecute = true
                });

                if (i < paths.Count - 1)
                {
                    Thread.Sleep(180);
                }
            }
        }
    }
}
