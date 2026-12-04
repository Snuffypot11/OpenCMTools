using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using Xunit;

namespace OpenCMTools.Tests
{
    public sealed class Phase3BToolsTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "OpenCMTools.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate OpenCMTools.sln repository root.");
        }

        [Fact]
        public void ConfigMgrLogCatalog_DescribesExactRotatedAndWildcardLogs()
        {
            var exact = ConfigMgrLogCatalog.Describe("AppEnforce.log");
            Assert.Equal("Application Management", exact.Category);
            Assert.Contains("enforcement actions", exact.Description, StringComparison.OrdinalIgnoreCase);

            var rotated = ConfigMgrLogCatalog.Describe("WUAHandler-20261202-143022.log");
            Assert.Equal("Software Updates", rotated.Category);
            Assert.Contains("Archived/Rotated Log", rotated.Description);
            Assert.Contains("Windows Update Agent", rotated.Description);

            var scClient = ConfigMgrLogCatalog.Describe("SCClient_CORP@jdoe_1.log");
            Assert.Equal("Software Center", scClient.Category);

            var smsts = ConfigMgrLogCatalog.Describe("smsts-20261202-090000.log");
            Assert.Equal("OS Deployment / TS", smsts.Category);

            var fallback = ConfigMgrLogCatalog.Describe("SomeCustomVendor.log");
            Assert.Equal("Client / Windows Log", fallback.Category);
        }

        [Fact]
        public void CmTraceLogParser_ParsesMultiLineCmTracePlainTextMergeAndErrorLookup()
        {
            var rawCmTrace =
                "<![LOG[Starting install\r\nCommand line: msiexec /i app.msi]LOG]!><time=\"10:00:05.123+480\" date=\"12-02-2026\" component=\"AppEnforce\" context=\"\" type=\"1\" thread=\"412\" file=\"appprovider.cpp:120\">\r\n" +
                "<![LOG[Content location warning: slow boundary]LOG]!><time=\"10:00:08.500+480\" date=\"12-02-2026\" component=\"AppEnforce\" context=\"\" type=\"2\" thread=\"412\" file=\"appprovider.cpp:180\">\r\n" +
                "<![LOG[Install failed with 0x87D00607]LOG]!><time=\"10:00:12.000+480\" date=\"12-02-2026\" component=\"AppEnforce\" context=\"\" type=\"3\" thread=\"412\" file=\"appprovider.cpp:250\">";

            var entries1 = CmTraceLogParser.Parse(rawCmTrace, "AppEnforce.log");
            Assert.Equal(3, entries1.Count);
            Assert.Equal(CmTraceSeverity.Info, entries1[0].Severity);
            Assert.Contains("Command line: msiexec /i app.msi", entries1[0].Message);
            Assert.Equal(CmTraceSeverity.Warning, entries1[1].Severity);
            Assert.Equal(CmTraceSeverity.Error, entries1[2].Severity);
            Assert.Equal(new DateTime(2026, 12, 2, 10, 0, 5, 123), entries1[0].Timestamp);

            var rawSecond =
                "<![LOG[BITS job created]LOG]!><time=\"10:00:07.000+480\" date=\"12-02-2026\" component=\"DataTransferService\" context=\"\" type=\"1\" thread=\"99\" file=\"dts.cpp:44\">";
            var entries2 = CmTraceLogParser.Parse(rawSecond, "DataTransferService.log");

            var merged = CmTraceLogParser.MergeChronologically(new[] { entries1, entries2 });
            Assert.Equal(4, merged.Count);
            Assert.Equal("AppEnforce.log", merged[0].SourceFile);
            Assert.Equal("DataTransferService.log", merged[1].SourceFile);
            Assert.Equal("AppEnforce.log", merged[2].SourceFile);
            Assert.Equal("AppEnforce.log", merged[3].SourceFile);

            // Plain-text fallback
            var plain = CmTraceLogParser.Parse("2026-12-02 10:01:00 INFO Starting setup\n2026-12-02 10:01:02 WARNING Retry needed\n2026-12-02 10:01:05 ERROR Fatal exit 1603", "setupact.log");
            Assert.Equal(3, plain.Count);
            Assert.Equal(CmTraceSeverity.Info, plain[0].Severity);
            Assert.Equal(CmTraceSeverity.Warning, plain[1].Severity);
            Assert.Equal(CmTraceSeverity.Error, plain[2].Severity);

            // Error code lookup (hex, decimal, fallback)
            Assert.Contains("Content not found", CmTraceLogParser.LookupErrorCode("0x87D00607"));
            Assert.Contains("3010", CmTraceLogParser.LookupErrorCode("3010"));
            Assert.Contains("ERROR_ACCESS_DENIED", CmTraceLogParser.LookupErrorCode("5"));
            Assert.Contains("Custom OS text", CmTraceLogParser.LookupErrorCode("0x12345678", _ => "Custom OS text"));
        }

        [Fact]
        public void NetworkDiagnosticsHelper_DetectsVpnsSplitsIpsAndFormatsSpeeds()
        {
            var (isVpn1, hint1) = NetworkDiagnosticsHelper.DetectVpn("Cisco AnyConnect Secure Mobility Client Virtual Miniport", "vpnva", "ROOT\\NET\\0001", "Ethernet 2");
            Assert.True(isVpn1);
            Assert.Equal("Cisco AnyConnect", hint1);

            var (isVpn2, hint2) = NetworkDiagnosticsHelper.DetectVpn("PANGP Virtual Ethernet Adapter", "pangpd", "", "Ethernet 3");
            Assert.True(isVpn2);
            Assert.Equal("GlobalProtect", hint2);

            var (isVpn3, hint3) = NetworkDiagnosticsHelper.DetectVpn("WireGuard Tunnel", "WireGuardTunnel", "", "wg0");
            Assert.True(isVpn3);
            Assert.Equal("WireGuard", hint3);

            var (isVpn4, hint4) = NetworkDiagnosticsHelper.DetectVpn("Intel(R) Ethernet Connection I219-LM", "e1dexpress", "PCI\\VEN_8086", "Ethernet");
            Assert.False(isVpn4);
            Assert.Equal(string.Empty, hint4);

            var (v4, v6) = NetworkDiagnosticsHelper.SplitIpAddresses(new[] { "10.20.30.40", "fe80::1a2b:3c4d", "192.168.1.5" });
            Assert.Equal("10.20.30.40, 192.168.1.5", v4);
            Assert.Equal("fe80::1a2b:3c4d", v6);

            Assert.Equal("1 Gbps", NetworkDiagnosticsHelper.FormatLinkSpeed(1_000_000_000UL));
            Assert.Equal("100 Mbps", NetworkDiagnosticsHelper.FormatLinkSpeed(100_000_000UL));
            Assert.Equal(string.Empty, NetworkDiagnosticsHelper.FormatLinkSpeed(9_223_372_036_854_775_807UL));
            Assert.Equal("Connected", NetworkDiagnosticsHelper.MapNetConnectionStatus(2));
        }

        [Fact]
        public void PendingRebootAnalyzer_EvaluatesAllSixFlagsGracePeriodAndMaintenanceWindows()
        {
            var now = new DateTime(2026, 12, 2, 14, 0, 0);

            var pendingRow = new PendingRebootInspectionRow
            {
                DeviceName = "WS-01",
                IsReachable = true,
                CcmHardRebootPending = true,
                CbsRebootPending = true,
                WindowsUpdateRebootRequired = true,
                PendingFileRename = true,
                PendingFileRenameCount = 4,
                ComputerRenamePending = true,
                LastBootTime = now.AddDays(-5).AddHours(-3)
            };

            var mws = new[]
            {
                new MaintenanceWindowInfo
                {
                    Name = "Monthly Patch Window",
                    CollectionName = "All Servers",
                    ServiceWindowType = "Software Updates",
                    IsEnabled = true,
                    StartTime = now.AddHours(2),
                    DurationMinutes = 180
                }
            };

            PendingRebootAnalyzer.FinalizeRow(pendingRow, mws, now);
            Assert.True(pendingRow.IsRebootPending);
            Assert.Equal("Reboot Pending", pendingRow.StatusLabel);
            Assert.Contains("ConfigMgr Hard Reboot", pendingRow.ReasonsSummary);
            Assert.Contains("Component-Based Servicing (CBS)", pendingRow.ReasonsSummary);
            Assert.Contains("Windows Update", pendingRow.ReasonsSummary);
            Assert.Contains("Pending File Rename (4)", pendingRow.ReasonsSummary);
            Assert.Contains("Computer/Domain Rename", pendingRow.ReasonsSummary);
            Assert.Equal("5d 3h", pendingRow.UptimeDisplay);
            Assert.Equal(1, pendingRow.MaintenanceWindowCount);
            Assert.Contains("Monthly Patch Window", pendingRow.NextMaintenanceWindow);

            // Grace period status + active maintenance window
            var graceRow = new PendingRebootInspectionRow
            {
                DeviceName = "WS-02",
                IsReachable = true,
                CcmInGracePeriod = true
            };
            var activeMw = new[]
            {
                new MaintenanceWindowInfo
                {
                    Name = "Emergency Window",
                    CollectionName = "Pilot",
                    ServiceWindowType = "All Deployments",
                    IsEnabled = true,
                    StartTime = now.AddMinutes(-15),
                    DurationMinutes = 60
                }
            };
            PendingRebootAnalyzer.FinalizeRow(graceRow, activeMw, now);
            Assert.Equal("In Grace Period", graceRow.StatusLabel);
            Assert.StartsWith("ACTIVE NOW:", graceRow.NextMaintenanceWindow);

            // Unreachable device
            var offline = new PendingRebootInspectionRow { DeviceName = "WS-OFF", IsReachable = false, ErrorMessage = "RPC server unavailable" };
            PendingRebootAnalyzer.FinalizeRow(offline, Array.Empty<MaintenanceWindowInfo>(), now);
            Assert.False(offline.IsRebootPending);
            Assert.Equal("Unreachable", offline.StatusLabel);
            Assert.Equal("None Assigned", offline.NextMaintenanceWindow);
        }

        [Fact]
        public void ExternalToolLocator_AndSettings_RoundTripAndValidate()
        {
            var autoOnly = ExternalToolLocator.ValidateOptionalTool(null, @"C:\Windows\CCM\CMTrace.exe", "CMTrace.exe", "CMTrace.exe");
            Assert.True(autoOnly.IsValid);
            Assert.False(autoOnly.IsConfigured);
            Assert.Contains("Auto-detected", autoOnly.Message);

            var missing = ExternalToolLocator.ValidateOptionalTool(@"C:\DoesNotExist\CMTrace.exe", null, "CMTrace.exe", "CMTrace.exe");
            Assert.False(missing.IsValid);
            Assert.True(missing.IsConfigured);

            var settings = new OpenCMToolsSettings
            {
                CmTracePath = " \"C:\\Tools\\CMTrace.exe\" ",
                OneTracePath = " \"C:\\Tools\\OneTrace.exe\" ",
                CmRcViewerPath = " \"C:\\Tools\\CmRcViewer.exe\" "
            };
            settings.Normalize();
            Assert.Equal(@"C:\Tools\CMTrace.exe", settings.CmTracePath);
            Assert.Equal(@"C:\Tools\OneTrace.exe", settings.OneTracePath);
            Assert.Equal(@"C:\Tools\CmRcViewer.exe", settings.CmRcViewerPath);
        }

        [Fact]
        public void Phase3B_ToolsAndNetworkTab_AreWiredInXmlDispatcherLauncherAndIcons()
        {
            var root = FindRepoRoot();
            var deviceXml = File.ReadAllText(Path.Combine(root, "console-extensions", "XmlStorage", "Extensions", "Actions", "OpenCMTools_DeviceActions.xml"));
            var collectionXml = File.ReadAllText(Path.Combine(root, "console-extensions", "XmlStorage", "Extensions", "Actions", "OpenCMTools_CollectionActions.xml"));
            var dispatcherCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "ToolDispatcher.cs"));
            var launcherXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.App", "MainLauncherWindow.xaml"));
            var launcherCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.App", "MainLauncherWindow.xaml.cs"));
            var vectorIconCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "VectorIcon.cs"));
            var sysInfoXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "SystemInfoWindow.xaml"));
            var remoteSupportXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Tools", "RemoteSupportLauncherWindow.xaml"));

            var logViewerXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Tools", "RemoteLogViewerWindow.xaml"));

            // DisplayName resolution
            Assert.Equal(ToolActionKeys.RemoteLogViewer, ToolActionKeys.ResolveByDisplayName("Remote Log Viewer"));
            Assert.Equal(ToolActionKeys.RemoteSupportLauncher, ToolActionKeys.ResolveByDisplayName("Remote Support Launcher"));
            Assert.Equal(ToolActionKeys.PendingRebootInspector, ToolActionKeys.ResolveByDisplayName("Pending Reboot and Maintenance Windows"));

            // Single-device enforcement in DeviceActions.xml (standalone CMTrace/OneTrace launcher removed; kept inside Remote Log Viewer)
            Assert.Contains("DisplayName=\"Remote Support Launcher\"", deviceXml);
            Assert.Contains("DisplayName=\"Remote Log Viewer\"", deviceXml);
            Assert.DoesNotContain("DisplayName=\"Launch CMTrace / OneTrace\"", deviceXml);
            Assert.Contains("DisplayName=\"Pending Reboot and Maintenance Windows\"", deviceXml);
            Assert.Contains("DisplayName=\"Pending Reboot and Maintenance Windows\"", collectionXml);

            // System Information Network tab + Flush DNS
            Assert.Contains("NetworkGrid", sysInfoXaml);
            Assert.Contains("FlushDnsButton", sysInfoXaml);
            Assert.Contains("\"SysNetwork\"", vectorIconCs);

            // Remote Log Viewer refinements: single-click checkbox template, presets, collapsible log pane, Live Tail default + interval selector, Open in CMTrace/OneTrace
            Assert.Contains("<DataGridTemplateColumn", logViewerXaml);
            Assert.Contains("Click=\"LogCheckBox_Click\"", logViewerXaml);
            Assert.Contains("Click=\"Preset_Click\"", logViewerXaml);
            Assert.Contains("x:Name=\"ToggleLogPaneButton\"", logViewerXaml);
            Assert.Contains("x:Name=\"LiveTailCheck\" Content=\"Live Tail\" IsChecked=\"True\"", logViewerXaml);
            Assert.Contains("x:Name=\"LiveTailIntervalCombo\"", logViewerXaml);
            Assert.Contains("x:Name=\"OpenCmTraceButton\"", logViewerXaml);
            Assert.Contains("x:Name=\"OpenOneTraceButton\"", logViewerXaml);

            // RemoteLogFileInfo raises PropertyChanged for live Modified time / Size / IsSelected updates
            var changedProps = new List<string>();
            var logInfo = new RemoteLogFileInfo { FileName = "CcmExec.log" };
            logInfo.PropertyChanged += (_, e) => { if (e.PropertyName != null) changedProps.Add(e.PropertyName); };
            logInfo.IsSelected = true;
            logInfo.SizeBytes = 2048;
            logInfo.LastWriteTime = new DateTime(2026, 12, 3, 1, 2, 3);
            Assert.Contains(nameof(RemoteLogFileInfo.IsSelected), changedProps);
            Assert.Contains(nameof(RemoteLogFileInfo.SizeBytes), changedProps);
            Assert.Contains(nameof(RemoteLogFileInfo.SizeDisplay), changedProps);
            Assert.Contains(nameof(RemoteLogFileInfo.LastWriteTime), changedProps);

            // Remote Support Launcher RDP Shadow defaults: Control ON + Consent ON + Warning banner
            Assert.Contains("x:Name=\"ShadowControlCheck\" Content=\"Allow Control (/control)\" IsChecked=\"True\"", remoteSupportXaml);
            Assert.Contains("x:Name=\"ShadowConsentCheck\" Content=\"Require User Consent\" IsChecked=\"True\"", remoteSupportXaml);
            Assert.Contains("x:Name=\"NoConsentWarningBanner\"", remoteSupportXaml);

            // Standalone launcher updated tab headers
            Assert.Contains("Remote Tools (11)", launcherXaml);
            Assert.Contains("Client Tools (14)", launcherXaml);
            Assert.Contains("Device &amp; Power (7)", launcherXaml);

            // Dispatcher + Launcher + Distinct Duotone/Outline icons
            var expectedTools = new[]
            {
                (ConstName: "ToolActionKeys.RemoteLogViewer", Icon: "ToolRemoteLogViewer"),
                (ConstName: "ToolActionKeys.RemoteSupportLauncher", Icon: "ToolRemoteSupport"),
                (ConstName: "ToolActionKeys.PendingRebootInspector", Icon: "ToolPendingReboot")
            };

            foreach (var t in expectedTools)
            {
                Assert.Contains(t.ConstName, launcherCs);
                Assert.Contains(t.ConstName, dispatcherCs);
                Assert.Contains($"\"{t.Icon}\"", vectorIconCs);
                Assert.Contains(t.Icon, deviceXml);

                var duotonePath = Path.Combine(root, "src", "OpenCMTools.Icons", "Icons", t.Icon + ".ico");
                var outlinePath = Path.Combine(root, "src", "OpenCMTools.Icons", "IconsOutline", t.Icon + ".ico");
                Assert.True(File.Exists(duotonePath), $"Missing Duotone icon: {duotonePath}");
                Assert.True(File.Exists(outlinePath), $"Missing Outline icon: {outlinePath}");
                Assert.False(File.ReadAllBytes(duotonePath).SequenceEqual(File.ReadAllBytes(outlinePath)),
                    $"Duotone and Outline icons for {t.Icon} must differ.");
            }
        }

        [Fact]
        public void MaintenanceWindows_MaterializesLazyCollectionSettings_AndMergesClientServiceWindows()
        {
            var root = FindRepoRoot();
            var smsClientCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.Connectors", "SmsProvider", "SmsProviderClient.cs"));

            // Regression check: ServiceWindows on SMS_CollectionSettings is a WMI lazy property — must call .Get()!
            Assert.Contains("settingsObj.Get();", smsClientCs);
            Assert.DoesNotContain("SELECT ServiceWindows FROM SMS_CollectionSettings", smsClientCs);

            var now = new DateTime(2026, 12, 3, 10, 0, 0);
            var smsWindows = new[]
            {
                new MaintenanceWindowInfo
                {
                    ServiceWindowId = "11111111-2222-3333-4444-555555555555",
                    CollectionId = "PRD00010",
                    CollectionName = "All Workstations",
                    Name = "Monthly Patching Window",
                    ServiceWindowType = "Software Updates",
                    Recurrence = "Monthly",
                    IsEnabled = true,
                    // Original seed date in the past (recurring window created 2 years ago)
                    StartTime = new DateTime(2024, 1, 10, 2, 0, 0),
                    DurationMinutes = 240
                }
            };

            var clientWindows = new[]
            {
                new MaintenanceWindowInfo
                {
                    ServiceWindowId = "{11111111-2222-3333-4444-555555555555}",
                    CollectionName = "Client Policy (Local WMI)",
                    Name = "Maintenance Window (Software Updates)",
                    ServiceWindowType = "Software Updates",
                    IsEnabled = true,
                    StartTime = new DateTime(2026, 12, 9, 2, 0, 0),
                    EndTime = new DateTime(2026, 12, 9, 6, 0, 0),
                    DurationMinutes = 240,
                    Source = "Client WMI"
                }
            };

            var merged = PendingRebootAnalyzer.MergeClientServiceWindows(smsWindows, clientWindows, now);
            Assert.Single(merged);
            Assert.Equal("All Workstations", merged[0].CollectionName);
            Assert.Equal("Monthly Patching Window", merged[0].Name);
            Assert.Equal(new DateTime(2026, 12, 9, 2, 0, 0), merged[0].StartTime);

            var row = new PendingRebootInspectionRow { DeviceName = "WKSTN-01", IsReachable = true };
            PendingRebootAnalyzer.FinalizeRow(row, merged, now);
            Assert.Equal(1, row.MaintenanceWindowCount);
            Assert.Contains("2026-12-09 02:00", row.NextMaintenanceWindow);
            Assert.Contains("Monthly Patching Window", row.NextMaintenanceWindow);

            // Fallback when SMS Provider returns empty (e.g. RBAC restricted) — client window still appears
            var fallback = PendingRebootAnalyzer.MergeClientServiceWindows(Array.Empty<MaintenanceWindowInfo>(), clientWindows, now);
            Assert.Single(fallback);
            Assert.Equal("Client Policy (Local WMI)", fallback[0].CollectionName);
        }

        [Fact]
        public void NetworkTab_CopyHelpers_ExtractValuesFormatDetailsAndWireContextMenu()
        {
            var adapters = new[]
            {
                new NetworkAdapterInfo
                {
                    DeviceName = "WS-01",
                    InterfaceAlias = "Ethernet",
                    AdapterName = "Intel(R) Ethernet Connection",
                    Status = "Connected",
                    IPv4Addresses = "10.10.1.50",
                    SubnetMask = "255.255.255.0",
                    DefaultGateway = "10.10.1.1",
                    DnsServers = "10.10.1.10, 10.10.1.11",
                    DhcpEnabled = true,
                    DhcpServer = "10.10.1.10",
                    MacAddress = "00:15:5D:01:02:03",
                    LinkSpeed = "1 Gbps",
                    IsVpn = false,
                    IPv6Addresses = "fe80::1"
                },
                new NetworkAdapterInfo
                {
                    DeviceName = "WS-02",
                    InterfaceAlias = "VPN",
                    AdapterName = "Cisco AnyConnect",
                    Status = "Connected",
                    IPv4Addresses = "",
                    MacAddress = "00:15:5D:04:05:06",
                    DnsServers = "10.20.0.10",
                    IsVpn = true,
                    VpnHint = "Cisco AnyConnect"
                }
            };

            // Empty / single / multi value extraction
            Assert.Equal(string.Empty, NetworkDiagnosticsHelper.ExtractCopyValues(Array.Empty<NetworkAdapterInfo>(), n => n.IPv4Addresses));
            Assert.Equal("10.10.1.50", NetworkDiagnosticsHelper.ExtractCopyValues(new[] { adapters[0] }, n => n.IPv4Addresses));
            Assert.Equal("00:15:5D:01:02:03" + Environment.NewLine + "00:15:5D:04:05:06",
                NetworkDiagnosticsHelper.ExtractCopyValues(adapters, n => n.MacAddress));
            // Blank IPv4 on second adapter is skipped rather than producing trailing blank lines
            Assert.Equal("10.10.1.50", NetworkDiagnosticsHelper.ExtractCopyValues(adapters, n => n.IPv4Addresses));

            // Full details formatting (1 item -> Key: Value block; >1 items -> TSV with header)
            var singleDetails = NetworkDiagnosticsHelper.FormatAdapterDetailsForCopy(new[] { adapters[0] });
            Assert.Contains("Device: WS-01", singleDetails);
            Assert.Contains("IPv4: 10.10.1.50", singleDetails);
            Assert.Contains("MAC Address: 00:15:5D:01:02:03", singleDetails);

            var multiDetails = NetworkDiagnosticsHelper.FormatAdapterDetailsForCopy(adapters);
            var lines = multiDetails.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, lines.Length);
            Assert.StartsWith("Device\tAlias\tAdapter\tIPv4", lines[0]);
            Assert.Contains("00:15:5D:01:02:03", lines[1]);
            Assert.Contains("00:15:5D:04:05:06", lines[2]);

            // Menu preview truncation & newline flattening
            Assert.Equal("abc def", NetworkDiagnosticsHelper.TruncateForMenuPreview("  abc\r\ndef  ", 36));
            Assert.Equal("1234567...", NetworkDiagnosticsHelper.TruncateForMenuPreview("1234567890ABC", 10));

            // Structural wiring check on SystemInfoWindow.xaml & SystemInfoWindow.xaml.cs
            var root = FindRepoRoot();
            var sysInfoXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "SystemInfoWindow.xaml"));
            var sysInfoCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "SystemInfoWindow.xaml.cs"));

            Assert.Contains("NetworkCopyIpv4MenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyMacMenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyIpv6MenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyDnsMenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyGatewayMenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyCellMenuItem", sysInfoXaml);
            Assert.Contains("NetworkCopyDetailsMenuItem", sysInfoXaml);
            Assert.Contains("NetworkFlushDnsMenuItem", sysInfoXaml);
            Assert.Contains("PreviewMouseRightButtonDown=\"DataGrid_PreviewMouseRightButtonDown\"", sysInfoXaml);
            Assert.Contains("ContextMenuOpening=\"NetworkGrid_ContextMenuOpening\"", sysInfoXaml);

            Assert.Contains("TryCopyToClipboard", sysInfoCs);
            Assert.Contains("FindVisualParent", sysInfoCs);
            Assert.Contains("EscapeMenuUnderscores", sysInfoCs);
        }
    }
}
