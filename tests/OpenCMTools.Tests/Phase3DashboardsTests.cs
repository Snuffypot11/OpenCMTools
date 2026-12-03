using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;
using Xunit;

namespace OpenCMTools.Tests
{
    public sealed class Phase3DashboardsTests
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
        public void LifecycleCatalogService_ResolvesThreeTierWindowsLifecycleAndOfficeChannels()
        {
            var refDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

            // Built-in catalog: Win10 22H2 (EOS 2025-10-14) is End of Servicing in June 2026
            var win10 = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 10 Enterprise", "10.0.19045", refDate);
            Assert.Equal("Win10 22H2", win10.DisplayVersion);
            Assert.Equal(OsServicingStatus.EndOfServicing, win10.Status);
            Assert.Equal("Built-In Catalog", win10.Source);

            // Built-in catalog: Win11 23H2 Enterprise (EOS 2026-11-10) is Approaching EOS (<=180d)
            var win11_23h2 = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 11 Enterprise", "10.0.22631", refDate);
            Assert.Equal("Win11 23H2", win11_23h2.DisplayVersion);
            Assert.Equal(OsServicingStatus.ApproachingEos, win11_23h2.Status);

            // Built-in catalog: Win11 24H2 Enterprise (EOS 2027-10-12) is Supported
            var win11_24h2 = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 11 Enterprise", "10.0.26100", refDate);
            Assert.Equal("Win11 24H2", win11_24h2.DisplayVersion);
            Assert.Equal(OsServicingStatus.Supported, win11_24h2.Status);

            // Tier 1: Live MECM date overrides Built-In Catalog
            var mecmOverride = LifecycleCatalogService.ResolveWindowsLifecycle(
                "Microsoft Windows 11 Enterprise", "10.0.26100", refDate, new DateTime(2028, 10, 10));
            Assert.Equal("MECM Lifecycle", mecmOverride.Source);
            Assert.Equal(new DateTime(2028, 10, 10), mecmOverride.EndOfServicingDate);

            // Tier 2: Local JSON override file supports future builds without an app release
            var tempJson = Path.Combine(Path.GetTempPath(), $"opencmtools-lc-{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(tempJson,
                    "{\"WindowsBuilds\":[{\"BuildNumber\":\"29000\",\"DisplayVersion\":\"Win11 26H2\",\"EndOfServicingDate\":\"2029-10-09\",\"EditionHint\":\"\"}],\"OfficeChannels\":[{\"ChannelGuid\":\"11111111-2222-3333-4444-555555555555\",\"ChannelName\":\"Custom Lab Channel\"}],\"OfficeChannelLatestVersions\":[{\"ChannelName\":\"Custom Lab Channel\",\"LatestVersion\":\"16.0.19000.20000\"}]}",
                    Encoding.UTF8);
                var loaded = LifecycleCatalogService.TryLoadLocalOverride(tempJson);
                Assert.NotNull(loaded);

                var futureBuild = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 11 Enterprise", "10.0.29000", refDate, null, loaded);
                Assert.Equal("Win11 26H2", futureBuild.DisplayVersion);
                Assert.Equal("Local Override", futureBuild.Source);
                Assert.Equal(OsServicingStatus.Supported, futureBuild.Status);

                var customChannel = LifecycleCatalogService.DecodeOffice365Channel(
                    "http://officecdn.microsoft.com/pr/11111111-2222-3333-4444-555555555555", null, null, loaded);
                Assert.Equal("Custom Lab Channel", customChannel);
            }
            finally
            {
                if (File.Exists(tempJson)) File.Delete(tempJson);
            }

            // Built-in M365 CDN channel GUIDs & SUP title version parsing
            Assert.Equal("Monthly Enterprise Channel",
                LifecycleCatalogService.DecodeOffice365Channel("http://officecdn.microsoft.com/pr/55336b82-a18d-4dd6-b5f6-9e5095c314a6"));
            Assert.Equal("Current Channel",
                LifecycleCatalogService.DecodeOffice365Channel("http://officecdn.microsoft.com/pr/492350f6-3a01-4f97-b9c0-c7c6ddf67d60"));
            Assert.Equal("16.0.17928.20156",
                LifecycleCatalogService.TryExtractVersionFromTitle("Microsoft 365 Apps Update - Monthly Enterprise Channel Version 2408 for x64 based Edition (Build 16.0.17928.20156)"));
            Assert.Contains("Content not found", LifecycleCatalogService.DescribeCommonErrorCode(unchecked((int)0x87D00607)));
        }

        [Fact]
        public void ClientHealthAnalyzer_ClassifiesHealthyUnhealthyInactiveNoClientAndObsolete()
        {
            var now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            var rows = new[]
            {
                new ClientHealthRow { Name = "PC-OK", HasClient = true, IsActive = true, ClientVersion = "5.00.9128.1007", ClientCheckResult = "Passed", LastPolicyRequest = now.AddDays(-1), LastHardwareScan = now.AddDays(-2) },
                new ClientHealthRow { Name = "PC-STALE", HasClient = true, IsActive = true, ClientVersion = "5.00.9000.1000", ClientCheckResult = "Failed", LastPolicyRequest = now.AddDays(-30), LastHardwareScan = now.AddDays(-20), HasPendingReboot = true, PendingRebootState = ClientHealthAnalyzer.MapPendingRebootFlags(5) },
                new ClientHealthRow { Name = "PC-INACTIVE", HasClient = true, IsActive = false, ClientVersion = "5.00.9128.1007", ClientCheckResult = "No Result" },
                new ClientHealthRow { Name = "PC-NOCLIENT", HasClient = false, IsActive = false },
                new ClientHealthRow { Name = "PC-OBSOLETE", HasClient = true, IsActive = false, IsObsolete = true }
            };

            var res = ClientHealthAnalyzer.Analyze(rows, "5.00.9128.1000", staleDays: 14, nowUtc: now);
            Assert.Equal(5, res.Rows.Count);
            Assert.Equal(ClientHealthBucket.Healthy, res.Rows.Single(r => r.Name == "PC-OK").HealthBucket);
            Assert.Equal("Current", res.Rows.Single(r => r.Name == "PC-OK").VersionStatus);

            var stale = res.Rows.Single(r => r.Name == "PC-STALE");
            Assert.Equal(ClientHealthBucket.Unhealthy, stale.HealthBucket);
            Assert.Equal("Outdated", stale.VersionStatus);
            Assert.Contains("ConfigMgr", stale.PendingRebootState);
            Assert.Contains("Windows Update", stale.PendingRebootState);

            Assert.Equal(ClientHealthBucket.Inactive, res.Rows.Single(r => r.Name == "PC-INACTIVE").HealthBucket);
            Assert.Equal(ClientHealthBucket.NoClient, res.Rows.Single(r => r.Name == "PC-NOCLIENT").HealthBucket);
            Assert.Equal(ClientHealthBucket.Obsolete, res.Rows.Single(r => r.Name == "PC-OBSOLETE").HealthBucket);
            Assert.Equal(5, res.HealthStatusSlices.Sum(s => s.Value));
        }

        [Fact]
        public void DeploymentStatusAndComplianceAnalyzers_AggregateAndFilterCorrectly()
        {
            var deployments = new[]
            {
                new DeploymentSummaryRow { DeploymentId = "DEP1", SoftwareName = "7-Zip 24.08", CollectionName = "All Workstations", FeatureType = DeploymentStatusAnalyzer.MapFeatureType(1), TargetedCount = 10, SuccessCount = 8, ErrorCount = 2 },
                new DeploymentSummaryRow { DeploymentId = "DEP2", SoftwareName = "Win11 24H2 IPU", CollectionName = "Pilot", FeatureType = DeploymentStatusAnalyzer.MapFeatureType(7), TargetedCount = 5, SuccessCount = 5, ErrorCount = 0 }
            };

            var depSnap = DeploymentStatusAnalyzer.Analyze(deployments);
            Assert.Equal("DEP1", depSnap.Deployments[0].DeploymentId); // ordered by ErrorCount desc
            Assert.Equal(80.0, depSnap.Deployments[0].CompliancePercent);
            Assert.Equal("Errors", depSnap.Deployments[0].HealthState);
            Assert.Equal("Healthy", depSnap.Deployments[1].HealthState);

            var onlyTs = DeploymentStatusAnalyzer.Filter(depSnap.Deployments, "Task Sequence", null, "Win11");
            Assert.Single(onlyTs);
            Assert.Equal("DEP2", onlyTs[0].DeploymentId);

            var baselines = new[]
            {
                new ComplianceBaselineSummary { AssignmentId = "1", BaselineName = "CIS Win11 Benchmark", CollectionName = "Workstations", CompliantCount = 1, NonCompliantCount = 1 }
            };
            var blRows = new[]
            {
                new ComplianceBaselineDeviceRow { DeviceName = "PC-01", BaselineName = "CIS Win11 Benchmark", ComplianceState = "Compliant" },
                new ComplianceBaselineDeviceRow { DeviceName = "PC-02", BaselineName = "CIS Win11 Benchmark", ComplianceState = "Non-Compliant", NonCompliantRules = "BitLocker Required" }
            };
            var blRes = ComplianceBaselineAnalyzer.Analyze(baselines, blRows);
            Assert.Equal(2, blRes.ComplianceSlices.Sum(s => s.Value));
            Assert.Single(blRes.BaselineNonComplianceSlices);
            Assert.Equal("CIS Win11 Benchmark", blRes.BaselineNonComplianceSlices[0].Key);
        }

        [Fact]
        public void OsServicingReadinessAnalyzer_DetectsWin11ReadyAndHardwareBlockers()
        {
            var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            var rows = new[]
            {
                new OsServicingReadinessRow { Name = "W11-PC", OperatingSystem = "Microsoft Windows 11 Enterprise", OsBuild = "10.0.26100", TpmStatus = "TPM 2.0 Ready", SecureBootStatus = "Enabled", TotalRamGb = 16, FreeDiskGb = 120 },
                new OsServicingReadinessRow { Name = "W10-READY", OperatingSystem = "Microsoft Windows 10 Enterprise", OsBuild = "10.0.19045", UpgExU = "Green", TpmStatus = "TPM 2.0 Ready", SecureBootStatus = "Enabled", TotalRamGb = 16, FreeDiskGb = 80 },
                new OsServicingReadinessRow { Name = "W10-BLOCKED", OperatingSystem = "Microsoft Windows 10 Enterprise", OsBuild = "10.0.19045", UpgExU = "Red", RedReason = "Tpm", TpmStatus = "TPM 1.2 Ready", SecureBootStatus = "Disabled", TotalRamGb = 4, FreeDiskGb = 12 }
            };

            var res = OsServicingReadinessAnalyzer.Analyze(rows, now);
            Assert.Equal(OsReadinessState.AlreadyWindows11, res.Rows.Single(r => r.Name == "W11-PC").UpgradeReadiness);
            Assert.Equal(OsReadinessState.Ready, res.Rows.Single(r => r.Name == "W10-READY").UpgradeReadiness);

            var blocked = res.Rows.Single(r => r.Name == "W10-BLOCKED");
            Assert.Equal(OsReadinessState.NotReady, blocked.UpgradeReadiness);
            Assert.Contains("Appraiser: Tpm", blocked.BlockerReasons);
            Assert.Contains("Secure Boot", blocked.BlockerReasons);
            Assert.Contains("Free Disk", blocked.BlockerReasons);
            Assert.Equal(3, res.ReadinessSlices.Sum(s => s.Value));
        }

        [Fact]
        public void BoundaryAuditAndSiteHealthAnalyzers_DetectOverlapsOrphansAndDiskWarnings()
        {
            var groups = new[]
            {
                new BoundaryGroupAuditRow { GroupId = "1", GroupName = "HQ Group", MemberCount = 2, SiteSystemCount = 1, AssignedSiteSystems = "CM01.lab.local" },
                new BoundaryGroupAuditRow { GroupId = "2", GroupName = "Branch Group", MemberCount = 1, SiteSystemCount = 0 }
            };
            var boundaries = new[]
            {
                new BoundaryItemRow { BoundaryId = "10", DisplayName = "HQ Range A", BoundaryType = "IP Address Range", Value = "10.0.1.1-10.0.1.254", GroupCount = 1, GroupNames = "HQ Group" },
                new BoundaryItemRow { BoundaryId = "11", DisplayName = "HQ Range Overlap", BoundaryType = "IP Address Range", Value = "10.0.1.200-10.0.2.50", GroupCount = 1, GroupNames = "HQ Group" },
                new BoundaryItemRow { BoundaryId = "12", DisplayName = "Unassigned Subnet", BoundaryType = "IP Subnet", Value = "192.168.50.0", GroupCount = 0 }
            };
            var clients = new[]
            {
                ("1", "WS-COVERED", new[] { "10.0.1.0" }, new[] { "10.0.1.42" }, "Default-First-Site-Name"),
                ("2", "WS-ORPHAN", new[] { "172.16.99.0" }, new[] { "172.16.99.10" }, "RemoteSite")
            };

            var bSnap = BoundaryAuditAnalyzer.Analyze(groups, boundaries, clients);
            Assert.Equal("Overlapping", bSnap.Boundaries.Single(b => b.BoundaryId == "10").OverlapStatus);
            Assert.Equal("Unassigned", bSnap.Boundaries.Single(b => b.BoundaryId == "12").OverlapStatus);
            Assert.True(bSnap.BoundaryGroups.Single(g => g.GroupId == "1").HasOverlapWarning);
            Assert.Equal("No Site Systems", bSnap.BoundaryGroups.Single(g => g.GroupId == "2").HealthStatus);
            Assert.Single(bSnap.OrphanedDevices);
            Assert.Equal("WS-ORPHAN", bSnap.OrphanedDevices[0].DeviceName);
            Assert.Equal(1, bSnap.CoveredClients);

            var siteSnap = SiteHealthAnalyzer.Analyze(
                new[]
                {
                    new SiteComponentStatusRow { ComponentName = "SMS_MP_CONTROL_MANAGER", Status = SiteHealthAnalyzer.MapSummarizerStatus(0) },
                    new SiteComponentStatusRow { ComponentName = "SMS_WSUS_SYNC_MANAGER", Status = SiteHealthAnalyzer.MapSummarizerStatus(2), Errors = 4 }
                },
                new[]
                {
                    new SiteSystemHealthRow { SiteSystem = "CM01.lab.local", PercentFree = 8 },
                    new SiteSystemHealthRow { SiteSystem = "DP01.lab.local", PercentFree = 45 }
                },
                new[]
                {
                    new SupSyncStatusRow { SyncServer = "CM01.lab.local", SyncState = SiteHealthAnalyzer.MapSupSyncStatus(6702) }
                });

            Assert.Equal("SMS_WSUS_SYNC_MANAGER", siteSnap.Components[0].ComponentName);
            Assert.Equal("Critical (<=10%)", siteSnap.SiteSystems[0].DiskHealth);
            Assert.Equal("Sync Succeeded", siteSnap.SupSyncStatuses[0].SyncState);
        }

        [Fact]
        public void Office365AppsAnalyzer_ResolvesSupCurrencyPeerFallbackAndNestedFiltering()
        {
            var rows = new[]
            {
                new Office365ClientRow { Name = "PC-01", Channel = "Monthly Enterprise Channel", VersionToReport = "16.0.17928.20156", Platform = "x64", OfficeMgmtCom = "Managed by ConfigMgr", ProductReleaseIds = "O365ProPlusRetail,VisioProRetail" },
                new Office365ClientRow { Name = "PC-02", Channel = "Monthly Enterprise Channel", VersionToReport = "16.0.17531.20120", Platform = "x86", OfficeMgmtCom = "Unmanaged / CDN", ProductReleaseIds = "O365ProPlusRetail" },
                new Office365ClientRow { Name = "PC-03", Channel = "Current Channel", VersionToReport = "16.0.18025.20104", Platform = "x64", OfficeMgmtCom = "Managed by ConfigMgr", ProductReleaseIds = "O365ProPlusRetail" },
                new Office365ClientRow { Name = "PC-04", Channel = "Legacy MSI Office", VersionToReport = "16.0.4266.1001", Platform = "x86", OfficeMgmtCom = "N/A (MSI)" }
            };

            var supLatest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Monthly Enterprise Channel"] = "16.0.17928.20156"
            };

            var res = Office365AppsAnalyzer.Analyze(rows, supLatest);
            Assert.Equal("MECM Software Updates (SUP)", res.VersionCurrencySource);

            var r1 = res.Rows.Single(r => r.Name == "PC-01");
            Assert.Equal("Up to Date", r1.UpdateCurrency);
            Assert.Equal("MECM SUP", r1.VersionSource);
            Assert.Equal("M365 Apps + Visio", r1.ProductSuiteSummary);

            var r2 = res.Rows.Single(r => r.Name == "PC-02");
            Assert.Equal("Outdated", r2.UpdateCurrency);

            var r3 = res.Rows.Single(r => r.Name == "PC-03");
            Assert.Equal("Up to Date", r3.UpdateCurrency);
            Assert.Equal("Peer Highest", r3.VersionSource);

            var r4 = res.Rows.Single(r => r.Name == "PC-04");
            Assert.Equal("Legacy MSI", r4.UpdateCurrency);

            // Nested filtering: Monthly Enterprise + Outdated -> PC-02 only
            var filtered = Office365AppsAnalyzer.ApplyFilters(res.Rows, new Dictionary<Office365AuditDimension, string>
            {
                [Office365AuditDimension.Channel] = "Monthly Enterprise Channel",
                [Office365AuditDimension.UpdateCurrency] = "Outdated"
            });
            Assert.Single(filtered);
            Assert.Equal("PC-02", filtered[0].Name);

            var channelSlices = Office365AppsAnalyzer.BuildSlices(res.Rows, Office365AuditDimension.Channel);
            Assert.Equal(4, channelSlices.Sum(s => s.Value));
        }

        [Fact]
        public void Phase3A_All7Dashboards_AreWiredInNodesDispatcherLauncherAndDistinctIcons()
        {
            var root = FindRepoRoot();
            var nodesXml = File.ReadAllText(Path.Combine(root, "console-extensions", "XmlStorage", "Extensions", "Nodes", "OpenCMTools_Nodes.xml"));
            var consoleViewsCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.ConsoleExtension", "DashboardConsoleViews.cs"));
            var dispatcherCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "ToolDispatcher.cs"));
            var launcherXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.App", "MainLauncherWindow.xaml"));
            var vectorIconCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "VectorIcon.cs"));

            var expectedDashboards = new[]
            {
                (Key: ToolActionKeys.DashboardClientHealth, Icon: "DashClientHealth", View: "ClientHealthConsoleView"),
                (Key: ToolActionKeys.DashboardDeploymentStatus, Icon: "DashDeploymentStatus", View: "DeploymentStatusConsoleView"),
                (Key: ToolActionKeys.DashboardComplianceBaselines, Icon: "DashComplianceBaselines", View: "ComplianceBaselinesConsoleView"),
                (Key: ToolActionKeys.DashboardOsServicingReadiness, Icon: "DashOsServicing", View: "OsServicingReadinessConsoleView"),
                (Key: ToolActionKeys.DashboardBoundaryAudit, Icon: "DashBoundaryAudit", View: "BoundaryAuditConsoleView"),
                (Key: ToolActionKeys.DashboardSiteHealth, Icon: "DashSiteHealth", View: "SiteHealthConsoleView"),
                (Key: ToolActionKeys.DashboardOffice365Apps, Icon: "DashOffice365", View: "Office365AppsConsoleView")
            };

            foreach (var d in expectedDashboards)
            {
                Assert.Contains($"--action {d.Key}", nodesXml);
                Assert.Contains(d.View, nodesXml);
                Assert.Contains(d.View, consoleViewsCs);
                Assert.Contains(d.Key, launcherXaml);
                Assert.Contains($"\"{d.Icon}\"", vectorIconCs);
                Assert.Contains(d.Icon, nodesXml);

                var duotonePath = Path.Combine(root, "src", "OpenCMTools.Icons", "Icons", d.Icon + ".ico");
                var outlinePath = Path.Combine(root, "src", "OpenCMTools.Icons", "IconsOutline", d.Icon + ".ico");
                Assert.True(File.Exists(duotonePath), $"Missing Duotone icon: {duotonePath}");
                Assert.True(File.Exists(outlinePath), $"Missing Outline icon: {outlinePath}");
                Assert.False(File.ReadAllBytes(duotonePath).SequenceEqual(File.ReadAllBytes(outlinePath)),
                    $"Duotone and Outline icons for {d.Icon} must differ.");
            }

            Assert.Contains("ToolActionKeys.DashboardOffice365Apps", dispatcherCs);
            Assert.Contains("ToolActionKeys.DashboardOsServicingReadiness", dispatcherCs);
            Assert.Contains("ToolActionKeys.DashboardClientHealth", dispatcherCs);
        }

        [Fact]
        public void Phase3A_LabBugFixRegressions_Win11_26H2_SqlAutoGrowth_WmiSchemas_PieChart_AddToCollection()
        {
            var refDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

            // 1. Win11 26H2 (build 26300) is recognized + future Win11 build (e.g. 27000) uses Forward Build Detection (Supported, not Unknown)
            var win11_26h2 = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 11 Enterprise", "10.0.26300", refDate);
            Assert.Equal("Win11 26H2", win11_26h2.DisplayVersion);
            Assert.Equal(OsServicingStatus.Supported, win11_26h2.Status);

            var futureWin11 = LifecycleCatalogService.ResolveWindowsLifecycle("Microsoft Windows 11 Enterprise", "10.0.27000", refDate);
            Assert.Equal(OsServicingStatus.Supported, futureWin11.Status);
            Assert.Equal("Forward Build Detection", futureWin11.Source);

            // 2. SQL Server Auto-Growth (-2%) & ObjectType labels in SiteHealthAnalyzer
            Assert.Equal("SQL Database (CM_LAB)", SiteHealthAnalyzer.MapStorageObjectType(1, "CM_LAB"));
            Assert.Equal("SQL Transaction Log (CM_LAB_log)", SiteHealthAnalyzer.MapStorageObjectType(2, "CM_LAB_log"));
            Assert.Equal("Disk Drive (C:\\)", SiteHealthAnalyzer.MapStorageObjectType(0, "[\"Display=\\\\LAB-CM01\\\"]MSWNET:[\"SMS_SITE=LAB\"]\\\\LAB-CM01\\C:\\"));

            var sqlRow = new SiteSystemHealthRow { SiteSystem = "LAB-CM01", Role = "SMS SQL Server", PercentFree = -2, FreeSpaceGb = 2.7, TotalSpaceGb = 5.0 };
            Assert.Equal("54% (Auto-Grow)", sqlRow.PercentFreeDisplay);
            var siteSnap = SiteHealthAnalyzer.Analyze(Array.Empty<SiteComponentStatusRow>(), new[] { sqlRow }, Array.Empty<SupSyncStatusRow>());
            Assert.Equal("Auto-Growth (OK)", siteSnap.SiteSystems[0].DiskHealth);
            Assert.Single(siteSnap.DiskHealthSlices);
            Assert.Equal("Auto-Growth (OK)", siteSnap.DiskHealthSlices[0].Key);

            // 3. Structural regression checks for WMI queries, Pie Chart StrokeLineJoin, and AddToCollectionWindow
            var root = FindRepoRoot();
            var smsPhase3 = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.Connectors", "SmsProvider", "SmsProviderClient.Phase3Dashboards.cs"));
            Assert.Contains("WHERE FeatureType = 6", smsPhase3);
            Assert.DoesNotContain("WHERE FeatureType = 3", smsPhase3);
            Assert.Contains("SELECT * FROM SMS_AppDeploymentAssetDetails", smsPhase3);
            Assert.Contains("SELECT * FROM SMS_SUPSyncStatus", smsPhase3);
            Assert.Contains("WSUSServerName", smsPhase3);
            Assert.Contains("SELECT * FROM SMS_G_System_UPGRADE_EXPERIENCE_INDICATORS", smsPhase3);
            Assert.DoesNotContain("Build01", smsPhase3);
            Assert.Contains("Build, BuildExt FROM SMS_R_System", smsPhase3);

            var pieCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "InteractivePieChart.xaml.cs"));
            Assert.Contains("StrokeLineJoin = PenLineJoin.Round", pieCs);

            var addColCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Tools", "AddToCollectionWindow.xaml.cs"));
            Assert.DoesNotContain("DialogResult =", addColCs);
            Assert.Contains("Cancel_Click", addColCs);
            Assert.Contains("CreateDeviceCollectionAsync", addColCs);

            var depDashXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "DeploymentStatusDashboardView.xaml"));
            Assert.DoesNotContain("Content=\"Inspect Assets\"", depDashXaml);
        }

        [Fact]
        public void WindowsLapsBlobParser_StripsHeaderDecodesUtf16AndParsesEscapedPasswords()
        {
            // 16-byte header: 8 bytes timestamp + 4 bytes length (5) + 4 bytes flags + 5 payload bytes + 2 trailing pad bytes
            var blob = new byte[16 + 5 + 2];
            BitConverter.GetBytes((uint)5).CopyTo(blob, 8);
            blob[16] = 0xAA;
            blob[17] = 0xBB;
            blob[18] = 0xCC;
            blob[19] = 0xDD;
            blob[20] = 0xEE;
            blob[21] = 0x99;

            var payload = WindowsLapsBlobParser.ExtractDpapiNgPayload(blob);
            Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE }, payload);
            Assert.Empty(WindowsLapsBlobParser.ExtractDpapiNgPayload(new byte[16]));

            // Standard Windows LAPS UTF-16LE null-terminated JSON with escaped quote & backslash in password
            var json = "{\"n\":\"LocalAdmin\",\"t\":\"1d8161b41c41cde\",\"p\":\"P@ss\\\"w0rd\\\\123!\"}";
            var utf16Bytes = System.Text.Encoding.Unicode.GetBytes(json + "\0");
            var decoded = WindowsLapsBlobParser.DecodePlaintextBytes(utf16Bytes);
            Assert.Equal(json, decoded);

            var (account, password) = WindowsLapsBlobParser.ParseWindowsLapsJson(decoded);
            Assert.Equal("LocalAdmin", account);
            Assert.Equal("P@ss\"w0rd\\123!", password);

            // UTF-8 fallback
            var utf8Bytes = System.Text.Encoding.UTF8.GetBytes("{\"n\":\"Administrator\",\"p\":\"Simple#99\"}");
            var (acct2, pwd2) = WindowsLapsBlobParser.ParseWindowsLapsJson(WindowsLapsBlobParser.DecodePlaintextBytes(utf8Bytes));
            Assert.Equal("Administrator", acct2);
            Assert.Equal("Simple#99", pwd2);
        }
    }
}
