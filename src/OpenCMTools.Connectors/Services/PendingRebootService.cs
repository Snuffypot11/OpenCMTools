using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using OpenCMTools.Connectors.Wmi;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Connectors.Services
{
    /// <summary>
    /// Inspects all Windows + ConfigMgr pending reboot signals (CCM_ClientUtilities, CBS, Windows Update,
    /// PendingFileRenameOperations, ComputerName mismatch) alongside effective MECM Maintenance Windows.
    /// </summary>
    public sealed class PendingRebootService
    {
        private readonly WmiClient _wmi;
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;

        public PendingRebootService(WmiClient wmi, ISmsProviderClient smsClient, string smsServer, string siteCode)
        {
            _wmi = wmi;
            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
        }

        public async Task<PendingRebootInspectionRow> InspectDeviceAsync(TargetDevice device, CancellationToken ct = default)
        {
            var row = new PendingRebootInspectionRow
            {
                DeviceName = device.DisplayName,
                IsReachable = true
            };

            var host = device.ConnectAddress;

            // 1. Fetch effective MECM Maintenance Windows from SMS Provider (works even if device is offline!)
            var maintenanceWindows = new List<MaintenanceWindowInfo>();
            if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
            {
                try
                {
                    var memberships = await _smsClient.GetDeviceCollectionsForAssetAsync(_smsServer, _siteCode, device, ct).ConfigureAwait(false);
                    foreach (var m in memberships)
                    {
                        if (m.MaintenanceWindows != null && m.MaintenanceWindows.Count > 0)
                        {
                            maintenanceWindows.AddRange(m.MaintenanceWindows);
                        }
                    }
                }
                catch
                {
                    // Continue endpoint inspection even if SMS Provider lookup is unavailable
                }
            }

            // 2. Fast offline pre-check when enabled on WmiClient
            if (_wmi.EnableFastReachabilityCheck)
            {
                try
                {
                    await DeviceReachabilityChecker.EnsureReachableAsync(host, _wmi.ReachabilityTimeoutMs, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    row.IsReachable = false;
                    row.ErrorMessage = ex.Message;
                    PendingRebootAnalyzer.FinalizeRow(row, maintenanceWindows);
                    return row;
                }
            }

            // 3. Query LastBootUpTime from Win32_OperatingSystem
            try
            {
                var osRows = await _wmi.QueryAsync(host, @"root\cimv2", "SELECT LastBootUpTime FROM Win32_OperatingSystem", ct: ct).ConfigureAwait(false);
                var os = osRows.FirstOrDefault();
                if (os != null)
                {
                    row.LastBootTime = WmiClient.GetDmtfDateTime(os, "LastBootUpTime");
                }
            }
            catch (Exception ex)
            {
                row.IsReachable = false;
                row.ErrorMessage = ex.Message;
                PendingRebootAnalyzer.FinalizeRow(row, maintenanceWindows);
                return row;
            }

            // 4. Query ConfigMgr ClientSDK CCM_ClientUtilities.DetermineIfRebootPending
            try
            {
                using var ccmOut = await _wmi.InvokeStaticMethodAsync(
                    host,
                    @"root\ccm\ClientSDK",
                    "CCM_ClientUtilities",
                    "DetermineIfRebootPending",
                    parameters: null,
                    ct: ct).ConfigureAwait(false);

                if (ccmOut != null)
                {
                    row.CcmClientPending = ccmOut["RebootPending"] is bool b1 && b1;
                    row.CcmHardRebootPending = ccmOut["IsHardRebootPending"] is bool b2 && b2;
                    row.CcmInGracePeriod = ccmOut["InGracePeriod"] is bool b3 && b3;
                }
            }
            catch
            {
                // Optional if ConfigMgr client is not installed or ClientSDK unavailable
            }

            // 5. Inspect Remote Registry reboot indicators (CBS, Windows Update, PendingFileRenameOperations, ComputerName)
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var hklm = RegistryKey.OpenRemoteBaseKey(RegistryHive.LocalMachine, host);

                    using (var cbs = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
                    {
                        row.CbsRebootPending = cbs != null;
                    }

                    using (var wu = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                    {
                        row.WindowsUpdateRebootRequired = wu != null;
                    }

                    using (var sm = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
                    {
                        if (sm?.GetValue("PendingFileRenameOperations") is string[] pendingOps)
                        {
                            var nonEmpty = pendingOps.Count(s => !string.IsNullOrWhiteSpace(s));
                            if (nonEmpty > 0)
                            {
                                row.PendingFileRename = true;
                                row.PendingFileRenameCount = nonEmpty;
                            }
                        }
                    }

                    string? activeName = null;
                    string? pendingName = null;
                    using (var activeKey = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName"))
                    {
                        activeName = activeKey?.GetValue("ComputerName")?.ToString();
                    }
                    using (var compKey = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName"))
                    {
                        pendingName = compKey?.GetValue("ComputerName")?.ToString();
                    }
                    if (!string.IsNullOrWhiteSpace(activeName) && !string.IsNullOrWhiteSpace(pendingName) &&
                        !string.Equals(activeName!.Trim(), pendingName!.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        row.ComputerRenamePending = true;
                    }
                }
                catch (Exception ex)
                {
                    if (string.IsNullOrWhiteSpace(row.ErrorMessage))
                    {
                        row.ErrorMessage = $"Remote Registry unavailable ({ex.Message}); showing WMI/CCM checks only.";
                    }
                }
            }, ct).ConfigureAwait(false);

            PendingRebootAnalyzer.FinalizeRow(row, maintenanceWindows);
            return row;
        }
    }
}
