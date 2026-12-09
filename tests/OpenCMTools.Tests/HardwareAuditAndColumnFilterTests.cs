using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;
using Xunit;

namespace OpenCMTools.Tests
{
    public sealed class HardwareAuditAndColumnFilterTests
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
        public void HardwareFirmwareAnalyzer_NormalizesCpuBaseboardMemoryStorageAndNewCharts()
        {
            // CPU normalization
            Assert.Equal("Intel(R) Core(TM) i7-1365U", HardwareFirmwareAnalyzer.NormalizeCpuName(new[] { "  Intel(R)   Core(TM)   i7-1365U  " }));
            Assert.Equal("2x Intel(R) Xeon(R) Gold 6338", HardwareFirmwareAnalyzer.NormalizeCpuName(new[] { "Intel(R) Xeon(R) Gold 6338", "Intel(R) Xeon(R) Gold 6338" }));
            Assert.Equal("Unknown", HardwareFirmwareAnalyzer.NormalizeCpuName(Array.Empty<string>()));

            // Baseboard normalization & OEM placeholder filtering
            Assert.Equal("0X8F1T", HardwareFirmwareAnalyzer.NormalizeBaseboard("0X8F1T", "Latitude 7440", "Dell Inc."));
            Assert.Equal("OptiPlex 7010", HardwareFirmwareAnalyzer.NormalizeBaseboard("To be filled by O.E.M.", "OptiPlex 7010", "Dell Inc."));
            Assert.Equal("Unknown", HardwareFirmwareAnalyzer.NormalizeBaseboard("Default string", "None", "To be filled by O.E.M."));

            // Memory capacity bucketing (accounts for hardware-reserved memory like 15.7 GB -> 16 GB)
            Assert.Equal("Unknown", HardwareFirmwareAnalyzer.FormatMemoryCapacityBucket(null));
            Assert.Equal("8 GB", HardwareFirmwareAnalyzer.FormatMemoryCapacityBucket(7.8));
            Assert.Equal("16 GB", HardwareFirmwareAnalyzer.FormatMemoryCapacityBucket(15.7));
            Assert.Equal("32 GB", HardwareFirmwareAnalyzer.FormatMemoryCapacityBucket(31.6));
            Assert.Equal("> 64 GB", HardwareFirmwareAnalyzer.FormatMemoryCapacityBucket(128.0));

            // Multi-drive storage aggregation & free % tiers
            var rowMulti = new HardwareFirmwareAuditRow { Name = "WS-MULTI" };
            HardwareFirmwareAnalyzer.PopulateStorageMetrics(rowMulti, new[]
            {
                new HardwareStorageDriveInfo { DriveLetter = "D:", CapacityGb = 931.5, FreeGb = 745.2 },
                new HardwareStorageDriveInfo { DriveLetter = "C:", CapacityGb = 237.9, FreeGb = 20.2 }
            });
            Assert.Equal(1169.4, rowMulti.TotalStorageGb);
            Assert.Equal("C: 237.9 GB, D: 931.5 GB", rowMulti.StorageSummary);
            Assert.Equal(8.5, rowMulti.StorageFreePercent);
            Assert.Equal("C: 8.5%, D: 80%", rowMulti.StorageFreeDisplay);
            Assert.Equal("Critical (< 10%)", HardwareFirmwareAnalyzer.GetDimensionValue(rowMulti, HardwareAuditDimension.StorageFreeHealth));
            Assert.Equal("~1 TB", HardwareFirmwareAnalyzer.GetDimensionValue(rowMulti, HardwareAuditDimension.StorageCapacity));

            // Single drive row
            var rowSingle = new HardwareFirmwareAuditRow
            {
                Name = "WS-SINGLE",
                Cpu = "AMD Ryzen 7 PRO 7840U",
                MemoryGb = 31.8,
                Baseboard = "21K3001BUS"
            };
            HardwareFirmwareAnalyzer.PopulateStorageMetrics(rowSingle, new[]
            {
                new HardwareStorageDriveInfo { DriveLetter = "C:", CapacityGb = 476.9, FreeGb = 238.5 }
            });
            Assert.Equal("C: 476.9 GB", rowSingle.StorageSummary);
            Assert.Equal(50.0, rowSingle.StorageFreePercent);
            Assert.Equal("50%", rowSingle.StorageFreeDisplay);
            Assert.Equal("Healthy (>= 40%)", HardwareFirmwareAnalyzer.GetDimensionValue(rowSingle, HardwareAuditDimension.StorageFreeHealth));
            Assert.Equal("~512 GB", HardwareFirmwareAnalyzer.GetDimensionValue(rowSingle, HardwareAuditDimension.StorageCapacity));

            var rows = new[] { rowMulti, rowSingle };
            var freeSlices = HardwareFirmwareAnalyzer.BuildSlices(rows, HardwareAuditDimension.StorageFreeHealth);
            Assert.Equal(2, freeSlices.Count);
            Assert.Equal("#EF4444", freeSlices.Single(s => s.Key == "Critical (< 10%)").ColorHex);
            Assert.Equal("#10B981", freeSlices.Single(s => s.Key == "Healthy (>= 40%)").ColorHex);

            var filteredCritical = HardwareFirmwareAnalyzer.ApplyFilters(rows, new Dictionary<HardwareAuditDimension, string>
            {
                [HardwareAuditDimension.StorageFreeHealth] = "Critical (< 10%)"
            });
            Assert.Single(filteredCritical);
            Assert.Equal("WS-MULTI", filteredCritical[0].Name);
        }

        [Fact]
        public void ColumnFilterEngine_AppliesTextValuesNumericRangesAndExclusions()
        {
            var r1 = new HardwareFirmwareAuditRow { Name = "PC-01", Manufacturer = "Dell", Cpu = "Intel i7-1365U", MemoryGb = 15.8, Baseboard = "0X8F1T" };
            HardwareFirmwareAnalyzer.PopulateStorageMetrics(r1, new[] { new HardwareStorageDriveInfo { DriveLetter = "C:", CapacityGb = 476, FreeGb = 38 } }); // 8% free

            var r2 = new HardwareFirmwareAuditRow { Name = "PC-02", Manufacturer = "Lenovo", Cpu = "AMD Ryzen 7", MemoryGb = 31.7, Baseboard = "21K3" };
            HardwareFirmwareAnalyzer.PopulateStorageMetrics(r2, new[]
            {
                new HardwareStorageDriveInfo { DriveLetter = "C:", CapacityGb = 238, FreeGb = 119 }, // 50%
                new HardwareStorageDriveInfo { DriveLetter = "D:", CapacityGb = 500, FreeGb = 100 }  // 20% -> min 20%
            }); // total 738 GB

            var r3 = new HardwareFirmwareAuditRow { Name = "PC-03", Manufacturer = "Dell", Cpu = "Intel i5-1245U", MemoryGb = 15.8, Baseboard = "Unknown" };
            // No storage data (StorageFreePercent == null)

            var allRows = new[] { r1, r2, r3 };
            var defs = new Dictionary<string, ColumnFilterDefinition<HardwareFirmwareAuditRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Manufacturer"] = new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "Manufacturer",
                    HeaderText = "Manufacturer",
                    Kind = ColumnFilterKind.TextAndValues,
                    TextSelector = r => r.Manufacturer
                },
                ["StorageFreePercent"] = new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "StorageFreePercent",
                    HeaderText = "Storage Free (%)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.StorageFreeDisplay,
                    NumericSelector = r => r.StorageFreePercent,
                    UnitSuffix = "%"
                },
                ["StorageSummary"] = new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "StorageSummary",
                    HeaderText = "Storage (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    AllowTextFilterOnNumeric = true,
                    TextSelector = r => r.StorageSummary,
                    NumericSelector = r => r.TotalStorageGb,
                    UnitSuffix = " GB"
                }
            };

            // 1. Numeric range filter on Storage Free % (0 to 25%, excluding blanks) -> PC-01 (8%) and PC-02 (20%)
            var criteria = new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["StorageFreePercent"] = new ColumnFilterCriterion
                {
                    ColumnKey = "StorageFreePercent",
                    DisplayName = "Storage Free (%)",
                    Kind = ColumnFilterKind.NumericRange,
                    UnitSuffix = "%",
                    MinValue = 0,
                    MaxValue = 25,
                    IncludeBlanksInRange = false
                }
            };

            var rangeOnly = ColumnFilterEngine.Apply(allRows, defs, criteria);
            Assert.Equal(2, rangeOnly.Count);
            Assert.DoesNotContain(rangeOnly, r => r.Name == "PC-03");

            // Include blanks toggle -> PC-03 included too
            criteria["StorageFreePercent"].IncludeBlanksInRange = true;
            Assert.Equal(3, ColumnFilterEngine.Apply(allRows, defs, criteria).Count);

            // Stack Manufacturer = Dell on top (with IncludeBlanks = false) -> PC-01 only
            criteria["StorageFreePercent"].IncludeBlanksInRange = false;
            criteria["Manufacturer"] = new ColumnFilterCriterion
            {
                ColumnKey = "Manufacturer",
                DisplayName = "Manufacturer",
                Kind = ColumnFilterKind.TextAndValues,
                SelectedValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Dell" }
            };
            var stacked = ColumnFilterEngine.Apply(allRows, defs, criteria);
            Assert.Single(stacked);
            Assert.Equal("PC-01", stacked[0].Name);

            // AutoFilter excludeColumnKey for Manufacturer dropdown still offers Lenovo from StorageFreePercent filter
            var contextForMfg = ColumnFilterEngine.Apply(allRows, defs, criteria, excludeColumnKey: "Manufacturer");
            var distinctMfg = ColumnFilterEngine.GetDistinctValueCounts(contextForMfg, defs["Manufacturer"]);
            Assert.Equal(2, distinctMfg.Count);

            // Combined text + numeric range on Storage (GB): "D:" AND >= 600 GB -> PC-02 only
            var storageCriteria = new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["StorageSummary"] = new ColumnFilterCriterion
                {
                    ColumnKey = "StorageSummary",
                    DisplayName = "Storage (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    UnitSuffix = " GB",
                    MinValue = 600,
                    ContainsText = "D:"
                }
            };
            var storageMatches = ColumnFilterEngine.Apply(allRows, defs, storageCriteria);
            Assert.Single(storageMatches);
            Assert.Equal("PC-02", storageMatches[0].Name);

            // Summary formatting
            var summary = ColumnFilterEngine.BuildFilterSummary(criteria.Values);
            Assert.Contains("Storage Free (%): 0%-25%", summary);
            Assert.Contains("Manufacturer=Dell", summary);
        }

        [Fact]
        public void HardwareAuditColumns_SelectChartsScrollViewer_AndColumnFilterControls_AreWiredCorrectly()
        {
            var root = FindRepoRoot();
            var hwXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "HardwareFirmwareAuditDashboardView.xaml"));
            var hwCs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "HardwareFirmwareAuditDashboardView.xaml.cs"));
            var dlgXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "SelectChartsDialog.xaml"));
            var lightTheme = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Themes", "LightTheme.xaml"));
            var darkTheme = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Themes", "DarkTheme.xaml"));
            var filterPopupXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "ColumnFilterPopup.xaml"));
            var filterHeaderXaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Controls", "ColumnFilterHeaderControl.xaml"));

            // 5 new grid columns & SortMemberPaths
            Assert.Contains("Header=\"CPU\"", hwXaml);
            Assert.Contains("Header=\"Memory (GB)\"", hwXaml);
            Assert.Contains("SortMemberPath=\"MemoryGb\"", hwXaml);
            Assert.Contains("Header=\"Baseboard\"", hwXaml);
            Assert.Contains("Header=\"Storage (GB)\"", hwXaml);
            Assert.Contains("SortMemberPath=\"TotalStorageGb\"", hwXaml);
            Assert.Contains("Header=\"Storage Free (%)\"", hwXaml);
            Assert.Contains("SortMemberPath=\"StorageFreePercent\"", hwXaml);

            // Column filter manager integration + pie filter stacking
            Assert.Contains("DataGridColumnFilterManager<HardwareFirmwareAuditRow>", hwCs);
            Assert.Contains("_columnFilterManager.ApplyFilters(_allRows)", hwCs);
            Assert.Contains("HardwareFirmwareAnalyzer.ApplyFilters(columnFiltered, _activeFilters)", hwCs);

            // SelectChartsDialog supports scrolling for 13 charts
            Assert.Contains("<ScrollViewer", dlgXaml);

            // Theme styles stretch column headers for filter buttons + no forbidden StaticResource usage
            Assert.Contains("HorizontalContentAlignment\" Value=\"Stretch\"", lightTheme);
            Assert.Contains("HorizontalContentAlignment\" Value=\"Stretch\"", darkTheme);
            Assert.DoesNotContain("{StaticResource", filterPopupXaml);
            Assert.DoesNotContain("{StaticResource", filterHeaderXaml);
            Assert.Contains("x:Name=\"PresetsHeaderText\"", filterPopupXaml);
        }

        [Fact]
        public void AllDashboardsAndDetailWindows_WireColumnFilterManagerForEveryGridColumn()
        {
            var root = FindRepoRoot();
            var viewsDir = Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards");
            var viewNames = new[]
            {
                "AdCleanupDashboardView",
                "BitLockerComplianceDashboardView",
                "BoundaryAuditDashboardView",
                "ClientHealthDashboardView",
                "ComplianceBaselinesDashboardView",
                "ContentDistributionDashboardView",
                "ContentStatusDetailWindow",
                "DeploymentStatusDashboardView",
                "DeploymentDetailWindow",
                "HardwareFirmwareAuditDashboardView",
                "LapsDashboardView",
                "Office365AppsDashboardView",
                "OsServicingReadinessDashboardView",
                "SiteHealthDashboardView",
                "SoftwareUpdatesDashboardView"
            };

            var headerRegex = new System.Text.RegularExpressions.Regex("<DataGridTextColumn\\b[^>]*\\bHeader=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.Compiled);

            foreach (var name in viewNames)
            {
                var xaml = File.ReadAllText(Path.Combine(viewsDir, $"{name}.xaml"));
                var cs = File.ReadAllText(Path.Combine(viewsDir, $"{name}.xaml.cs"));

                var matches = headerRegex.Matches(xaml);
                Assert.True(matches.Count > 0, $"{name}.xaml should declare at least one DataGridTextColumn.");

                foreach (System.Text.RegularExpressions.Match m in matches)
                {
                    var decodedHeader = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                    Assert.True(
                        cs.Contains($"HeaderText = \"{decodedHeader}\""),
                        $"{name}.xaml.cs is missing ColumnFilterDefinition with HeaderText = \"{decodedHeader}\".");
                }

                Assert.True(cs.Contains("DataGridColumnFilterManager<"), $"{name}.xaml.cs should instantiate DataGridColumnFilterManager<T>.");
                Assert.True(cs.Contains(".ApplyFilters("), $"{name}.xaml.cs should apply column filters via ApplyFilters.");
                Assert.True(cs.Contains(".ClearAll()"), $"{name}.xaml.cs should clear column filters via ClearAll().");
                Assert.True(xaml.Contains("x:Name=\"ClearFiltersButton\""), $"{name}.xaml should define ClearFiltersButton.");
                Assert.True(cs.Contains("ClearFilters_Click"), $"{name}.xaml.cs should handle ClearFilters_Click.");
            }

            var siteHealthXaml = File.ReadAllText(Path.Combine(viewsDir, "SiteHealthDashboardView.xaml"));
            Assert.Contains("SortMemberPath=\"PercentFree\"", siteHealthXaml);
        }

        [Fact]
        public void ColumnFilterEngine_FiltersOtherDashboardsNumericAndTextModels()
        {
            // 1. DeploymentSummaryRow (Compliance % range)
            var deployments = new[]
            {
                new DeploymentSummaryRow { SoftwareName = "App A", TargetedCount = 100, SuccessCount = 95 }, // 95%
                new DeploymentSummaryRow { SoftwareName = "App B", TargetedCount = 100, SuccessCount = 40 }, // 40%
                new DeploymentSummaryRow { SoftwareName = "App C", TargetedCount = 0, SuccessCount = 0 }     // 0%
            };
            var depDefs = new Dictionary<string, ColumnFilterDefinition<DeploymentSummaryRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["CompliancePercent"] = new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "CompliancePercent",
                    HeaderText = "Compliance %",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = d => $"{d.CompliancePercent:0.0}%",
                    NumericSelector = d => d.CompliancePercent,
                    UnitSuffix = "%"
                }
            };
            var depCrit = new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["CompliancePercent"] = new ColumnFilterCriterion
                {
                    ColumnKey = "CompliancePercent",
                    DisplayName = "Compliance %",
                    Kind = ColumnFilterKind.NumericRange,
                    MinValue = 90,
                    MaxValue = 100
                }
            };
            var depFiltered = ColumnFilterEngine.Apply(deployments, depDefs, depCrit);
            Assert.Single(depFiltered);
            Assert.Equal("App A", depFiltered[0].SoftwareName);

            // 2. SiteSystemHealthRow (% Free with SQL Auto-Grow, normal %, and N/A)
            var siteSystems = new[]
            {
                new SiteSystemHealthRow { SiteSystem = "DP1", PercentFree = 15, FreeSpaceGb = 30, TotalSpaceGb = 200 },
                new SiteSystemHealthRow { SiteSystem = "SQL1", PercentFree = -2, FreeSpaceGb = 80, TotalSpaceGb = 100 }, // 80% Auto-Grow
                new SiteSystemHealthRow { SiteSystem = "DP2", PercentFree = -1, FreeSpaceGb = 0, TotalSpaceGb = 0 }      // N/A -> null
            };
            var sysDefs = new Dictionary<string, ColumnFilterDefinition<SiteSystemHealthRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["PercentFree"] = new ColumnFilterDefinition<SiteSystemHealthRow>
                {
                    ColumnKey = "PercentFree",
                    HeaderText = "% Free",
                    Kind = ColumnFilterKind.NumericRange,
                    AllowTextFilterOnNumeric = true,
                    TextSelector = s => s.PercentFreeDisplay,
                    NumericSelector = s => s.PercentFree >= 0
                        ? (double?)s.PercentFree
                        : (s.PercentFree == -2 && s.TotalSpaceGb > 0
                            ? (double?)Math.Round((s.FreeSpaceGb * 100.0) / s.TotalSpaceGb, 1)
                            : null),
                    UnitSuffix = "%"
                }
            };
            var sysRangeCrit = new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["PercentFree"] = new ColumnFilterCriterion
                {
                    ColumnKey = "PercentFree",
                    DisplayName = "% Free",
                    Kind = ColumnFilterKind.NumericRange,
                    MinValue = 0,
                    MaxValue = 20,
                    IncludeBlanksInRange = false
                }
            };
            var sysLow = ColumnFilterEngine.Apply(siteSystems, sysDefs, sysRangeCrit);
            Assert.Single(sysLow);
            Assert.Equal("DP1", sysLow[0].SiteSystem);

            var sysAutoGrowText = ColumnFilterEngine.Apply(siteSystems, sysDefs, new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["PercentFree"] = new ColumnFilterCriterion
                {
                    ColumnKey = "PercentFree",
                    DisplayName = "% Free",
                    Kind = ColumnFilterKind.NumericRange,
                    ContainsText = "Auto-Grow"
                }
            });
            Assert.Single(sysAutoGrowText);
            Assert.Equal("SQL1", sysAutoGrowText[0].SiteSystem);

            // 3. OsServicingReadinessRow (RAM & Free C: GB)
            var osRows = new[]
            {
                new OsServicingReadinessRow { Name = "PC-LOW", TotalRamGb = 8.0, FreeDiskGb = 15.5 },
                new OsServicingReadinessRow { Name = "PC-OK", TotalRamGb = 16.0, FreeDiskGb = 120.0 }
            };
            var osDefs = new Dictionary<string, ColumnFilterDefinition<OsServicingReadinessRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["TotalRamGb"] = new ColumnFilterDefinition<OsServicingReadinessRow>
                {
                    ColumnKey = "TotalRamGb",
                    HeaderText = "RAM (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.TotalRamGb?.ToString("0.0") ?? string.Empty,
                    NumericSelector = r => r.TotalRamGb
                },
                ["FreeDiskGb"] = new ColumnFilterDefinition<OsServicingReadinessRow>
                {
                    ColumnKey = "FreeDiskGb",
                    HeaderText = "Free C: (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.FreeDiskGb?.ToString("0.0") ?? string.Empty,
                    NumericSelector = r => r.FreeDiskGb
                }
            };
            var osFiltered = ColumnFilterEngine.Apply(osRows, osDefs, new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["TotalRamGb"] = new ColumnFilterCriterion { ColumnKey = "TotalRamGb", Kind = ColumnFilterKind.NumericRange, MinValue = 16 },
                ["FreeDiskGb"] = new ColumnFilterCriterion { ColumnKey = "FreeDiskGb", Kind = ColumnFilterKind.NumericRange, MinValue = 64 }
            });
            Assert.Single(osFiltered);
            Assert.Equal("PC-OK", osFiltered[0].Name);

            // 4. DeviceUpdateComplianceRow (Missing Updates count)
            var updRows = new[]
            {
                new DeviceUpdateComplianceRow { DeviceName = "PC-1", MissingCount = 0 },
                new DeviceUpdateComplianceRow { DeviceName = "PC-2", MissingCount = 7 },
                new DeviceUpdateComplianceRow { DeviceName = "PC-3", MissingCount = 15 }
            };
            var updDefs = new Dictionary<string, ColumnFilterDefinition<DeviceUpdateComplianceRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["MissingCount"] = new ColumnFilterDefinition<DeviceUpdateComplianceRow>
                {
                    ColumnKey = "MissingCount",
                    HeaderText = "Missing Updates",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.MissingCount.ToString(),
                    NumericSelector = r => r.MissingCount
                }
            };
            var updFiltered = ColumnFilterEngine.Apply(updRows, updDefs, new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase)
            {
                ["MissingCount"] = new ColumnFilterCriterion { ColumnKey = "MissingCount", Kind = ColumnFilterKind.NumericRange, MinValue = 5, MaxValue = 10 }
            });
            Assert.Single(updFiltered);
            Assert.Equal("PC-2", updFiltered[0].DeviceName);
        }
    }
}
