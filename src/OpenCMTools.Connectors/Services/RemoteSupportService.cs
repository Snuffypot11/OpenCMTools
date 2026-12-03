using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Connectors.Services
{
    /// <summary>
    /// Native Windows Terminal Services (wtsapi32.dll) session manager and Remote Support launcher
    /// supporting MECM Remote Control (CmRcViewer.exe), Remote Desktop (mstsc.exe), and RDP Shadow.
    /// </summary>
    public sealed class RemoteSupportService
    {
        private enum WTS_CONNECTSTATE_CLASS
        {
            WTSActive,
            WTSConnected,
            WTSConnectQuery,
            WTSShadow,
            WTSDisconnected,
            WTSIdle,
            WTSListen,
            WTSReset,
            WTSDown,
            WTSInit
        }

        private enum WTS_INFO_CLASS
        {
            WTSUserName = 5,
            WTSDomainName = 7,
            WTSClientName = 10,
            WTSSessionInfo = 24
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WTS_SESSION_INFO
        {
            public int SessionId;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? pWinStationName;
            public WTS_CONNECTSTATE_CLASS State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WTSINFO
        {
            public WTS_CONNECTSTATE_CLASS State;
            public int SessionId;
            public int IncomingBytes;
            public int OutgoingBytes;
            public int IncomingFrames;
            public int OutgoingFrames;
            public int IncomingCompressedBytes;
            public int OutgoingCompressedBytes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string WinStationName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)]
            public string Domain;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)]
            public string UserName;
            public long ConnectTime;
            public long DisconnectTime;
            public long LastInputTime;
            public long LogonTime;
            public long CurrentTime;
        }

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr WTSOpenServer(string pServerName);

        [DllImport("wtsapi32.dll", SetLastError = false)]
        private static extern void WTSCloseServer(IntPtr hServer);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSEnumerateSessions(
            IntPtr hServer,
            int reserved,
            int version,
            out IntPtr ppSessionInfo,
            out int pCount);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSQuerySessionInformation(
            IntPtr hServer,
            int sessionId,
            WTS_INFO_CLASS wtsInfoClass,
            out IntPtr ppBuffer,
            out uint pBytesReturned);

        [DllImport("wtsapi32.dll", SetLastError = false)]
        private static extern void WTSFreeMemory(IntPtr pMemory);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSLogoffSession(IntPtr hServer, int sessionId, bool bWait);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSDisconnectSession(IntPtr hServer, int sessionId, bool bWait);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WTSSendMessage(
            IntPtr hServer,
            int sessionId,
            string pTitle,
            int titleLength,
            string pMessage,
            int messageLength,
            int style,
            int timeout,
            out int pResponse,
            bool bWait);

        public Task<IReadOnlyList<RemoteUserSessionInfo>> GetSessionsAsync(TargetDevice device, CancellationToken ct = default)
        {
            return Task.Run<IReadOnlyList<RemoteUserSessionInfo>>(() =>
            {
                ct.ThrowIfCancellationRequested();
                var host = device.ConnectAddress;
                var results = new List<RemoteUserSessionInfo>();

                IntPtr serverHandle = WTSOpenServer(host);
                if (serverHandle == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to open Terminal Services connection to '{host}'.");
                }

                IntPtr sessionPtr = IntPtr.Zero;
                try
                {
                    if (!WTSEnumerateSessions(serverHandle, 0, 1, out sessionPtr, out int count))
                    {
                        var err = Marshal.GetLastWin32Error();
                        throw new Win32Exception(err, $"Failed to enumerate sessions on '{host}' (Win32 error {err}).");
                    }

                    int structSize = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                    for (int i = 0; i < count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var curPtr = new IntPtr(sessionPtr.ToInt64() + (long)i * structSize);
                        var raw = (WTS_SESSION_INFO)Marshal.PtrToStructure(curPtr, typeof(WTS_SESSION_INFO))!;

                        // Skip Session 0 (Services) and Listener sessions with no user
                        var user = QuerySessionString(serverHandle, raw.SessionId, WTS_INFO_CLASS.WTSUserName);
                        if (raw.SessionId == 0 && string.IsNullOrWhiteSpace(user)) continue;
                        if (string.IsNullOrWhiteSpace(user) &&
                            (raw.State == WTS_CONNECTSTATE_CLASS.WTSListen ||
                             raw.State == WTS_CONNECTSTATE_CLASS.WTSDown ||
                             raw.State == WTS_CONNECTSTATE_CLASS.WTSInit))
                        {
                            continue;
                        }

                        var domain = QuerySessionString(serverHandle, raw.SessionId, WTS_INFO_CLASS.WTSDomainName);
                        var clientName = QuerySessionString(serverHandle, raw.SessionId, WTS_INFO_CLASS.WTSClientName);

                        DateTime? logonTime = null;
                        DateTime? connectTime = null;
                        TimeSpan? idleTime = null;

                        if (TryQueryWtsInfo(serverHandle, raw.SessionId, out var info))
                        {
                            if (info.LogonTime > 0) logonTime = SafeFileTime(info.LogonTime);
                            if (info.ConnectTime > 0) connectTime = SafeFileTime(info.ConnectTime);
                            if (info.CurrentTime > 0 && info.LastInputTime > 0 && info.CurrentTime >= info.LastInputTime)
                            {
                                idleTime = TimeSpan.FromTicks(info.CurrentTime - info.LastInputTime);
                            }
                            else if (raw.State == WTS_CONNECTSTATE_CLASS.WTSDisconnected &&
                                     info.CurrentTime > 0 && info.DisconnectTime > 0 && info.CurrentTime >= info.DisconnectTime)
                            {
                                idleTime = TimeSpan.FromTicks(info.CurrentTime - info.DisconnectTime);
                            }
                        }

                        if (string.IsNullOrWhiteSpace(user)) continue;

                        results.Add(new RemoteUserSessionInfo
                        {
                            DeviceName = device.DisplayName,
                            SessionId = raw.SessionId,
                            Domain = domain,
                            UserName = user,
                            SessionName = raw.pWinStationName ?? string.Empty,
                            State = MapState(raw.State),
                            ClientName = clientName,
                            LogonTime = logonTime,
                            ConnectTime = connectTime,
                            IdleTime = idleTime
                        });
                    }
                }
                finally
                {
                    if (sessionPtr != IntPtr.Zero) WTSFreeMemory(sessionPtr);
                    WTSCloseServer(serverHandle);
                }

                return results
                    .OrderBy(s => s.State == "Active" ? 0 : 1)
                    .ThenBy(s => s.SessionId)
                    .ToList();
            }, ct);
        }

        public Task LogoffSessionAsync(TargetDevice device, int sessionId, CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                IntPtr serverHandle = WTSOpenServer(device.ConnectAddress);
                if (serverHandle == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                try
                {
                    if (!WTSLogoffSession(serverHandle, sessionId, bWait: false))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to log off session {sessionId} on '{device.DisplayName}'.");
                    }
                }
                finally
                {
                    WTSCloseServer(serverHandle);
                }
            }, ct);
        }

        public Task DisconnectSessionAsync(TargetDevice device, int sessionId, CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                IntPtr serverHandle = WTSOpenServer(device.ConnectAddress);
                if (serverHandle == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                try
                {
                    if (!WTSDisconnectSession(serverHandle, sessionId, bWait: false))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to disconnect session {sessionId} on '{device.DisplayName}'.");
                    }
                }
                finally
                {
                    WTSCloseServer(serverHandle);
                }
            }, ct);
        }

        public Task SendSessionMessageAsync(TargetDevice device, int sessionId, string title, string message, int timeoutSeconds = 300, CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var safeTitle = string.IsNullOrWhiteSpace(title) ? "IT Support Notification" : title.Trim();
                var safeMsg = (message ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(safeMsg)) throw new ArgumentException("Message cannot be empty.", nameof(message));

                IntPtr serverHandle = WTSOpenServer(device.ConnectAddress);
                if (serverHandle == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                try
                {
                    const int mbOkIconInfo = 0x00000040; // MB_OK | MB_ICONINFORMATION
                    if (!WTSSendMessage(
                        serverHandle,
                        sessionId,
                        safeTitle,
                        safeTitle.Length * 2,
                        safeMsg,
                        safeMsg.Length * 2,
                        mbOkIconInfo,
                        Math.Max(10, timeoutSeconds),
                        out _,
                        bWait: false))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to send message to session {sessionId} on '{device.DisplayName}'.");
                    }
                }
                finally
                {
                    WTSCloseServer(serverHandle);
                }
            }, ct);
        }

        public static void LaunchMecmRemoteControl(string cmRcViewerPath, TargetDevice device, string? smsServer = null)
        {
            if (string.IsNullOrWhiteSpace(cmRcViewerPath) || !File.Exists(cmRcViewerPath))
            {
                throw new FileNotFoundException($"CmRcViewer.exe was not found at '{cmRcViewerPath}'.");
            }

            var args = string.IsNullOrWhiteSpace(smsServer)
                ? $"\"{device.ConnectAddress}\""
                : $"\"{device.ConnectAddress}\" \"\\\\{smsServer!.Trim()}\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = cmRcViewerPath,
                Arguments = args,
                UseShellExecute = true
            });
        }

        public static void LaunchRdp(TargetDevice device)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "mstsc.exe",
                Arguments = $"/v:{device.ConnectAddress}",
                UseShellExecute = true
            });
        }

        public static string BuildRdpShadowArguments(string host, int sessionId, bool allowControl, bool requireConsent)
        {
            var args = $"/v:{host.Trim()} /shadow:{sessionId}";
            if (allowControl) args += " /control";
            if (!requireConsent) args += " /noConsentPrompt";
            return args;
        }

        public static void LaunchRdpShadow(TargetDevice device, int sessionId, bool allowControl, bool requireConsent)
        {
            var args = BuildRdpShadowArguments(device.ConnectAddress, sessionId, allowControl, requireConsent);
            Process.Start(new ProcessStartInfo
            {
                FileName = "mstsc.exe",
                Arguments = args,
                UseShellExecute = true
            });
        }

        private static string QuerySessionString(IntPtr hServer, int sessionId, WTS_INFO_CLASS infoClass)
        {
            IntPtr buf = IntPtr.Zero;
            try
            {
                if (WTSQuerySessionInformation(hServer, sessionId, infoClass, out buf, out uint bytes) && buf != IntPtr.Zero && bytes > 0)
                {
                    return Marshal.PtrToStringUni(buf)?.Trim() ?? string.Empty;
                }
            }
            catch { }
            finally
            {
                if (buf != IntPtr.Zero) WTSFreeMemory(buf);
            }
            return string.Empty;
        }

        private static bool TryQueryWtsInfo(IntPtr hServer, int sessionId, out WTSINFO info)
        {
            info = default;
            IntPtr buf = IntPtr.Zero;
            try
            {
                if (WTSQuerySessionInformation(hServer, sessionId, WTS_INFO_CLASS.WTSSessionInfo, out buf, out uint bytes) &&
                    buf != IntPtr.Zero && bytes >= Marshal.SizeOf(typeof(WTSINFO)))
                {
                    info = (WTSINFO)Marshal.PtrToStructure(buf, typeof(WTSINFO))!;
                    return true;
                }
            }
            catch { }
            finally
            {
                if (buf != IntPtr.Zero) WTSFreeMemory(buf);
            }
            return false;
        }

        private static DateTime? SafeFileTime(long fileTime)
        {
            try
            {
                return fileTime > 0 ? DateTime.FromFileTime(fileTime) : (DateTime?)null;
            }
            catch
            {
                return null;
            }
        }

        private static string MapState(WTS_CONNECTSTATE_CLASS state) => state switch
        {
            WTS_CONNECTSTATE_CLASS.WTSActive => "Active",
            WTS_CONNECTSTATE_CLASS.WTSConnected => "Connected",
            WTS_CONNECTSTATE_CLASS.WTSConnectQuery => "Connecting",
            WTS_CONNECTSTATE_CLASS.WTSShadow => "Shadowing",
            WTS_CONNECTSTATE_CLASS.WTSDisconnected => "Disconnected",
            WTS_CONNECTSTATE_CLASS.WTSIdle => "Idle",
            WTS_CONNECTSTATE_CLASS.WTSListen => "Listening",
            WTS_CONNECTSTATE_CLASS.WTSReset => "Reset",
            WTS_CONNECTSTATE_CLASS.WTSDown => "Down",
            WTS_CONNECTSTATE_CLASS.WTSInit => "Initializing",
            _ => state.ToString()
        };
    }
}
