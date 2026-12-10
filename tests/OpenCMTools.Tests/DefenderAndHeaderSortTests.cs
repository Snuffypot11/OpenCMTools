using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;
using Xunit;

namespace OpenCMTools.Tests
{
    public sealed class DefenderAndHeaderSortTests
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
        public void DefenderHealthAnalyzer_DecodesProductStatusBitmaskAndThreatEnums()
        {
            Assert.Equal(string.Empty, DefenderHealthAnalyzer.DecodeProductStatusBitmask(0u));
            Assert.Equal("Healthy (Well Initialized)", DefenderHealthAnalyzer.DecodeProductStatusBitmask(524288u));

            var decoded = DefenderHealthAnalyzer.DecodeProductStatusBitmask(1u | 8u | 32u | 32768u | 8388608u);
            Assert.Contains("Service not running", decoded);
            Assert.Contains("Pending reboot", decoded);
            Assert.Contains("AV sigs out of date", decoded);
            Assert.Contains("Offline scan required", decoded);
            Assert.Contains("Signature/platform EOL", decoded);

            Assert.Equal("Low", DefenderHealthAnalyzer.MapThreatSeverity(1));
            Assert.Equal("Moderate", DefenderHealthAnalyzer.MapThreatSeverity(2));
            Assert.Equal("High", DefenderHealthAnalyzer.MapThreatSeverity(4));
            Assert.Equal("Severe", DefenderHealthAnalyzer.MapThreatSeverity(5));

            Assert.Equal("Trojan", DefenderHealthAnalyzer.MapThreatCategory(8));
            Assert.Equal("Potentially Unwanted Software", DefenderHealthAnalyzer.MapThreatCategory(27));
            Assert.Equal("Real-Time", DefenderHealthAnalyzer.MapDetectionSource(3));
            Assert.Equal("Quarantine", DefenderHealthAnalyzer.MapCleaningAction(2));
            Assert.Equal("Quarantined", DefenderHealthAnalyzer.MapThreatStatus(3));
            Assert.Equal("Quarantine Failed", DefenderHealthAnalyzer.MapThreatStatus(102));

            Assert.Equal("Reboot, Offline Scan", DefenderHealthAnalyzer.DecodePendingActionsBitmask(8u | 32768u));
            Assert.Equal("None", DefenderHealthAnalyzer.DecodePendingActionsBitmask(0u));

            Assert.Equal(string.Empty, DefenderHealthAnalyzer.FormatErrorCodeHex(0));
            Assert.Equal(string.Empty, DefenderHealthAnalyzer.FormatErrorCodeHex(null));
            Assert.Equal("0x80070005", DefenderHealthAnalyzer.FormatErrorCodeHex(unchecked((int)0x80070005)));
        }

        [Fact]
        public void DefenderHealthAnalyzer_ClassifiesHealthSignaturesMdeAndNestedSlicing()
        {
            var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

            var rawDevices = new[]
            {
                new DefenderDeviceStatusRow
                {
                    ResourceId = "1",
                    Name = "PC-PROTECTED",
                    EpEnabled = true,
                    AntivirusEnabled = true,
                    RtpEnabled = true,
                    AntivirusSignatureUpdated = now.AddHours(-6),
                    DeploymentStateCode = 3,
                    InfectionStatusCode = 1,
                    MdeOnboardingStateCode = 1,
                    MdeSenseRunning = true,
                    ClientVersion = "4.18.24090.11",
                    EngineVersion = "1.1.24090.10",
                    ProductStatusMask = 524288u
                },
                new DefenderDeviceStatusRow
                {
                    ResourceId = "2",
                    Name = "PC-ACTION",
                    EpEnabled = true,
                    AntivirusEnabled = true,
                    RtpEnabled = true,
                    AntivirusSignatureUpdated = now.AddDays(-5),
                    DeploymentStateCode = 3,
                    InfectionStatusCode = 2,
                    PendingReboot = true,
                    MdeOnboardingStateCode = 1,
                    MdeSenseRunning = false,
                    ClientVersion = "4.18.24090.11",
                    EngineVersion = "1.1.24090.10"
                },
                new DefenderDeviceStatusRow
                {
                    ResourceId = "3",
                    Name = "PC-ATRISK",
                    EpEnabled = true,
                    AntivirusEnabled = true,
                    RtpEnabled = false,
                    AntivirusSignatureUpdated = now.AddDays(-12),
                    DeploymentStateCode = 3,
                    InfectionStatusCode = 4,
                    MdeOnboardingStateCode = 0,
                    ClientVersion = "4.18.24050.7",
                    EngineVersion = "1.1.24050.6",
                    ProductStatusMask = 32u | 262144u
                },
                new DefenderDeviceStatusRow
                {
                    ResourceId = "4",
                    Name = "PC-UNMANAGED",
                    DeploymentStateCode = 1
                }
            };

            var rawThreats = new[]
            {
                new DefenderThreatEventRow
                {
                    ResourceId = "3",
                    DeviceName = "PC-ATRISK",
                    ThreatName = "Trojan:Win32/Test",
                    SeverityId = 5,
                    CategoryId = 8,
                    DetectionSourceId = 3,
                    CleaningActionId = 2,
                    ActionSuccess = false,
                    PendingActionsMask = 8u,
                    ErrorCode = unchecked((int)0x80508023),
                    DetectionTime = now.AddHours(-2)
                }
            };

            var snap = DefenderHealthAnalyzer.Analyze(rawDevices, rawThreats, nowUtc: now);
            Assert.Equal(4, snap.Devices.Count);
            Assert.Equal("PC-ATRISK", snap.Devices[0].Name); // Sorted At Risk first

            var p = snap.Devices.Single(d => d.Name == "PC-PROTECTED");
            Assert.Equal("Protected", p.ProtectionHealth);
            Assert.Equal("Current (<= 1d)", p.SignatureCurrency);
            Assert.Equal("Onboarded (Sense Running)", p.MdeOnboardingStatus);
            Assert.Equal("No Threats", p.InfectionStatus);
            Assert.Equal("None", p.PendingActionsSummary);

            var a = snap.Devices.Single(d => d.Name == "PC-ACTION");
            Assert.Equal("Action Required", a.ProtectionHealth);
            Assert.Equal("4-7 Days Old", a.SignatureCurrency);
            Assert.Equal("Onboarded (Sense Stopped)", a.MdeOnboardingStatus);
            Assert.Equal("Recently Cleaned", a.InfectionStatus);
            Assert.Equal("Reboot", a.PendingActionsSummary);

            var r = snap.Devices.Single(d => d.Name == "PC-ATRISK");
            Assert.Equal("At Risk", r.ProtectionHealth);
            Assert.Equal("Stale (> 7d)", r.SignatureCurrency);
            Assert.Equal("Not Onboarded", r.MdeOnboardingStatus);
            Assert.Equal("Disabled", r.RealTimeProtection);
            Assert.Equal("Remediation Failed", r.InfectionStatus);

            var u = snap.Devices.Single(d => d.Name == "PC-UNMANAGED");
            Assert.Equal("Unmanaged / No Data", u.ProtectionHealth);
            Assert.Equal("Not Reported", u.MdeOnboardingStatus);

            // Threat normalization
            Assert.Single(snap.Threats);
            var t = snap.Threats[0];
            Assert.Equal("Severe", t.Severity);
            Assert.Equal("Trojan", t.Category);
            Assert.Equal("Real-Time", t.DetectionSource);
            Assert.Equal("Quarantine", t.CleaningAction);
            Assert.Equal("Failed", t.ActionOutcome);
            Assert.Equal("Reboot", t.PendingActions);
            Assert.Equal("0x80508023", t.ErrorCodeHex);

            // Semantic pie slices & nested filters
            var healthSlices = DefenderHealthAnalyzer.BuildSlices(snap.Devices, DefenderAuditDimension.ProtectionHealth);
            Assert.Equal("#10B981", healthSlices.Single(s => s.Key == "Protected").ColorHex);
            Assert.Equal("#F59E0B", healthSlices.Single(s => s.Key == "Action Required").ColorHex);
            Assert.Equal("#EF4444", healthSlices.Single(s => s.Key == "At Risk").ColorHex);

            var nested = DefenderHealthAnalyzer.ApplyFilters(snap.Devices, new Dictionary<DefenderAuditDimension, string>
            {
                [DefenderAuditDimension.ProtectionHealth] = "At Risk",
                [DefenderAuditDimension.MdeOnboarding] = "Not Onboarded"
            });
            Assert.Single(nested);
            Assert.Equal("PC-ATRISK", nested[0].Name);
        }

        [Fact]
        public void MultiDeviceGrouper_GroupsDefenderThreatDetectionsWithActivePrioritization()
        {
            var baseTime = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
            var detections = new[]
            {
                new DefenderThreatDetectionInfo
                {
                    DeviceName = "WS-01",
                    ThreatName = "Adware:Win32/Sample",
                    Severity = "Low",
                    Category = "Adware",
                    Status = "Quarantined",
                    CleaningAction = "Quarantine",
                    IsActive = false,
                    Resources = @"C:\Temp\a.exe",
                    ProcessName = "explorer.exe",
                    InitialDetectionTime = baseTime
                },
                new DefenderThreatDetectionInfo
                {
                    DeviceName = "WS-02",
                    ThreatName = "Trojan:Win32/Critical",
                    Severity = "Severe",
                    Category = "Trojan",
                    Status = "Detected",
                    CleaningAction = "Remove",
                    IsActive = true,
                    Resources = @"C:\Temp\bad.dll",
                    ProcessName = "powershell.exe",
                    ErrorCodeHex = "0x80070005",
                    PendingActions = "Reboot",
                    InitialDetectionTime = baseTime.AddHours(1)
                },
                new DefenderThreatDetectionInfo
                {
                    DeviceName = "WS-03",
                    ThreatName = "Trojan:Win32/Critical",
                    Severity = "Severe",
                    Category = "Trojan",
                    Status = "Quarantined",
                    CleaningAction = "Quarantine",
                    IsActive = false,
                    Resources = @"C:\Users\jdoe\Downloads\bad.dll",
                    InitialDetectionTime = baseTime.AddMinutes(30)
                }
            };

            var groups = MultiDeviceGrouper.GroupDefenderThreatDetections(detections);
            Assert.Equal(2, groups.Count);
            Assert.Equal("Trojan:Win32/Critical", groups[0].Name); // Active threat prioritized first
            Assert.Equal(2, groups[0].DeviceCount);
            Assert.Equal("WS-02", groups[0].Children[0].DeviceName); // Newest child first
            Assert.Contains("Detected (Active)", groups[0].Children[0].Status);
            Assert.Contains("0x80070005", groups[0].Children[0].ErrorCode);
            Assert.Contains("Pending: Reboot", groups[0].Children[0].ErrorCode);
        }

        [Fact]
        public void ColumnSortHelper_InfersSortKindAndLabelsForTextNumericDateAndGeneric()
        {
            Assert.Equal(ColumnSortKind.Text, ColumnSortHelper.InferSortKindFromFilterKind(ColumnFilterKind.TextAndValues));
            Assert.Equal(ColumnSortKind.Numeric, ColumnSortHelper.InferSortKindFromFilterKind(ColumnFilterKind.NumericRange));
            Assert.Equal(ColumnSortKind.Date, ColumnSortHelper.InferSortKindFromFilterKind(ColumnFilterKind.DateRange));

            Assert.Equal(ColumnSortKind.Text, ColumnSortHelper.InferSortKindFromType(typeof(string)));
            Assert.Equal(ColumnSortKind.Numeric, ColumnSortHelper.InferSortKindFromType(typeof(int)));
            Assert.Equal(ColumnSortKind.Numeric, ColumnSortHelper.InferSortKindFromType(typeof(double?)));
            Assert.Equal(ColumnSortKind.Date, ColumnSortHelper.InferSortKindFromType(typeof(DateTime?)));
            Assert.Equal(ColumnSortKind.Generic, ColumnSortHelper.InferSortKindFromType(typeof(bool)));

            Assert.Equal(ColumnSortKind.Numeric, ColumnSortHelper.InferSortKindForProperty(typeof(DefenderDeviceStatusRow), "SignatureAgeDays"));
            Assert.Equal(ColumnSortKind.Date, ColumnSortHelper.InferSortKindForProperty(typeof(DefenderDeviceStatusRow), "AntivirusSignatureUpdated"));
            Assert.Equal(ColumnSortKind.Text, ColumnSortHelper.InferSortKindForProperty(typeof(DefenderDeviceStatusRow), "Name"));
            Assert.Equal(ColumnSortKind.Numeric, ColumnSortHelper.InferSortKindForProperty(typeof(PendingRebootInspectionRow), "UptimeHours"));
            Assert.Equal(ColumnSortKind.Date, ColumnSortHelper.InferSortKindForProperty(typeof(DefenderDeviceStatusRow), "AntivirusSignatureUpdated.Value.Date"));

            var textLabels = ColumnSortHelper.GetSortLabels(ColumnSortKind.Text);
            Assert.Equal("Sort A to Z", textLabels.AscendingLabel);
            Assert.Equal("Sort Z to A", textLabels.DescendingLabel);

            var numLabels = ColumnSortHelper.GetSortLabels(ColumnSortKind.Numeric);
            Assert.Equal("Sort Lowest to Highest", numLabels.AscendingLabel);
            Assert.Equal("Sort Highest to Lowest", numLabels.DescendingLabel);

            var dateLabels = ColumnSortHelper.GetSortLabels(ColumnSortKind.Date);
            Assert.Equal("Sort Earliest to Latest", dateLabels.AscendingLabel);
            Assert.Equal("Sort Latest to Earliest", dateLabels.DescendingLabel);

            var genLabels = ColumnSortHelper.GetSortLabels(ColumnSortKind.Generic);
            Assert.Equal("Sort Ascending", genLabels.AscendingLabel);
            Assert.Equal("Sort Descending", genLabels.DescendingLabel);
        }

        [Fact]
        public void DefenderDashboard_ThreatDetectionsTab_AndHeaderContextMenu_AreWiredEndToEnd()
        {
            var root = FindRepoRoot();

            // 1. Defender icons exist and Duotone differs from Outline
            var duoPath = Path.Combine(root, "src", "OpenCMTools.Icons", "Icons", "DashDefender.ico");
            var outPath = Path.Combine(root, "src", "OpenCMTools.Icons", "IconsOutline", "DashDefender.ico");
            Assert.True(File.Exists(duoPath), $"Missing Duotone icon: {duoPath}");
            Assert.True(File.Exists(outPath), $"Missing Outline icon: {outPath}");
            Assert.False(File.ReadAllBytes(duoPath).SequenceEqual(File.ReadAllBytes(outPath)));

            // 2. VectorIcon keys
            var vectorIconCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "VectorIcon.cs"));
            Assert.Contains("\"DashDefender\"", vectorIconCs);
            Assert.Contains("\"SecThreatDetections\"", vectorIconCs);

            // 3. Console Extension XML + C# 5.0 DashboardConsoleViews
            var nodesXml = File.ReadAllText(Path.Combine(root, "console-extensions", "XmlStorage", "Extensions", "Nodes", "OpenCMTools_Nodes.xml"));
            var nodesDoc = XDocument.Parse(nodesXml);
            var defenderNode = nodesDoc.Descendants("RootNodeDescription")
                .SingleOrDefault(e => string.Equals((string?)e.Attribute("Id"), "OpenCMToolsDefenderNode", StringComparison.Ordinal));
            Assert.NotNull(defenderNode);
            Assert.Contains("--action Dashboard.Defender", defenderNode!.ToString());
            Assert.Contains("DefenderDashboardConsoleView", defenderNode.ToString());
            Assert.Contains("DashDefender", defenderNode.ToString());

            var consoleViewsCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.ConsoleExtension", "DashboardConsoleViews.cs"));
            Assert.Contains("DefenderDashboardController", consoleViewsCs);
            Assert.Contains("DefenderDashboardConsoleView", consoleViewsCs);
            Assert.Contains("ToolActionKeys.DashboardDefender", consoleViewsCs);
            // Whole DashboardConsoleViews.cs must remain strict C# 5.0 (no =>, ?., $", nameof)
            Assert.DoesNotContain("=>", consoleViewsCs);
            Assert.DoesNotContain("?.", consoleViewsCs);
            Assert.DoesNotContain("$\"", consoleViewsCs);
            Assert.DoesNotContain("nameof(", consoleViewsCs);

            // 4. ToolDispatcher, Home view, Launcher
            var dispatcherCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "ToolDispatcher.cs"));
            Assert.Contains("ToolActionKeys.DashboardDefender", dispatcherCs);
            Assert.Contains("DefenderDashboardView", dispatcherCs);

            var homeCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "OpenCMToolsHomeDashboardView.cs"));
            Assert.Contains("DashDefender", homeCs);
            Assert.Contains("ToolActionKeys.DashboardDefender", homeCs);

            var launcherXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.App", "MainLauncherWindow.xaml"));
            Assert.Contains("Dashboards (14)", launcherXaml);
            Assert.Contains("Dashboard.Defender", launcherXaml);

            // 5. Remote Windows Security Threat Detections tab
            var secXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Tools", "RemoteWindowsSecurityWindow.xaml"));
            var secCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Tools", "RemoteWindowsSecurityWindow.xaml.cs"));
            Assert.Contains("Tag=\"ThreatDetections\"", secXaml);
            Assert.Contains("SecThreatDetections", secXaml);
            Assert.Contains("GetDefenderThreatDetectionsAsync", secCs);
            Assert.Contains("GroupDefenderThreatDetections", secCs);
            Assert.Contains("string? initialTab = null", secCs);

            // 6. Themes + DataGridColumnFilterManager header context menu wiring
            var lightTheme = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Themes", "LightTheme.xaml"));
            var darkTheme = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Themes", "DarkTheme.xaml"));
            var filterManagerCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "DataGridColumnFilterManager.cs"));

            Assert.Contains("DataGridHeaderSortHelper.EnableHeaderContextMenu", lightTheme);
            Assert.Contains("TargetType=\"ContextMenu\"", lightTheme);
            Assert.Contains("DataGridHeaderSortHelper.EnableHeaderContextMenu", darkTheme);
            Assert.Contains("IDataGridColumnFilterBridge", filterManagerCs);
            Assert.Contains("DataGridHeaderSortHelper.SetFilterBridge", filterManagerCs);
        }
    }
}
