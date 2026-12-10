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

            // Column filter manager integration + pie filter stacking (NestedFiltering always-on, no checkbox)
            Assert.Contains("DataGridColumnFilterManager<HardwareFirmwareAuditRow>", hwCs);
            Assert.Contains("_columnFilterManager.ApplyFilters(_allRows)", hwCs);
            Assert.Contains("HardwareFirmwareAnalyzer.ApplyFilters(columnFiltered, _activeFilters)", hwCs);
            Assert.DoesNotContain("NestedFilteringCheck", hwXaml);
            Assert.DoesNotContain("NestedFilteringCheck", hwCs);

            var o365Xaml = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "Office365AppsDashboardView.xaml"));
            var o365Cs = File.ReadAllText(Path.Combine(root, "src", "OpenCMTools.UI", "Views", "Dashboards", "Office365AppsDashboardView.xaml.cs"));
            Assert.DoesNotContain("NestedFilteringCheck", o365Xaml);
            Assert.DoesNotContain("NestedFilteringCheck", o365Cs);

            // SelectChartsDialog supports scrolling for 13 charts
            Assert.Contains("<ScrollViewer", dlgXaml);

            // Theme styles stretch column headers & style DatePicker + DateRange popup controls + no forbidden StaticResource usage
            Assert.Contains("HorizontalContentAlignment\" Value=\"Stretch\"", lightTheme);
            Assert.Contains("HorizontalContentAlignment\" Value=\"Stretch\"", darkTheme);
            Assert.Contains("TargetType=\"DatePicker\"", lightTheme);
            Assert.Contains("TargetType=\"DatePickerTextBox\"", lightTheme);
            Assert.Contains("TargetType=\"DatePicker\"", darkTheme);
            Assert.Contains("TargetType=\"DatePickerTextBox\"", darkTheme);
            Assert.DoesNotContain("{StaticResource", filterPopupXaml);
            Assert.DoesNotContain("{StaticResource", filterHeaderXaml);
            Assert.Contains("x:Name=\"PresetsHeaderText\"", filterPopupXaml);
            Assert.Contains("x:Name=\"DateSection\"", filterPopupXaml);
            Assert.Contains("x:Name=\"FromDatePicker\"", filterPopupXaml);
            Assert.Contains("x:Name=\"ToDatePicker\"", filterPopupXaml);
            Assert.Contains("x:Name=\"MinOpCombo\"", filterPopupXaml);
            Assert.Contains("x:Name=\"MaxOpCombo\"", filterPopupXaml);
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
                "DefenderDashboardView",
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

                Assert.DoesNotContain("{StaticResource", xaml);
                Assert.True(cs.Contains("DataGridColumnFilterManager<"), $"{name}.xaml.cs should instantiate DataGridColumnFilterManager<T>.");
                Assert.True(cs.Contains(".ApplyFilters("), $"{name}.xaml.cs should apply column filters via ApplyFilters.");
                Assert.True(cs.Contains(".ClearAll()"), $"{name}.xaml.cs should clear column filters via ClearAll().");
                Assert.True(xaml.Contains("x:Name=\"ClearFiltersButton\""), $"{name}.xaml should define ClearFiltersButton.");
                Assert.True(cs.Contains("ClearFilters_Click"), $"{name}.xaml.cs should handle ClearFilters_Click.");

                string expectedFooterRow = name switch
                {
                    "ContentStatusDetailWindow" => "2",
                    "DeploymentDetailWindow" => "3",
                    _ => "4"
                };
                int footerIdx = xaml.LastIndexOf($"<DockPanel Grid.Row=\"{expectedFooterRow}\"", StringComparison.Ordinal);
                Assert.True(footerIdx >= 0, $"{name}.xaml should place its footer inside <DockPanel Grid.Row=\"{expectedFooterRow}\">.");
                int clearIdx = xaml.IndexOf("x:Name=\"ClearFiltersButton\"", StringComparison.Ordinal);
                int lastClearIdx = xaml.LastIndexOf("x:Name=\"ClearFiltersButton\"", StringComparison.Ordinal);
                Assert.Equal(clearIdx, lastClearIdx);
                Assert.True(clearIdx > footerIdx, $"{name}.xaml must place ClearFiltersButton in the Grid.Row=\"{expectedFooterRow}\" footer bar.");
            }

            var siteHealthXaml = File.ReadAllText(Path.Combine(viewsDir, "SiteHealthDashboardView.xaml"));
            Assert.Contains("SortMemberPath=\"PercentFree\"", siteHealthXaml);

            // ClientHealth stacked slice clicks should preserve sibling pie chart filters
            var clientHealthCs = File.ReadAllText(Path.Combine(viewsDir, "ClientHealthDashboardView.xaml.cs"));
            Assert.Contains("ApplyPieFilters(", clientHealthCs);
            Assert.DoesNotContain("HealthChart_SliceClicked(object? sender, PieSliceData? slice)\n        {\n            _healthFilter = slice?.Key;\n            _checkFilter = null;", clientHealthCs.Replace("\r\n", "\n"));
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

        [Fact]
        public void ColumnFilterPresets_StrictNumericBounds_FilterBoundaryValuesAccurately()
        {
            var memPresets = ColumnFilterPresets.MemoryGb();
            Assert.Equal(new[] { "< 4 GB", "4-8 GB", "8-16 GB", "16-32 GB", ">= 32 GB" }, memPresets.Select(p => p.Label).ToArray());

            var freePresets = ColumnFilterPresets.FreePercent();
            Assert.Equal(new[] { "< 10%", "< 20%", "20-50%", ">= 50%" }, freePresets.Select(p => p.Label).ToArray());

            var compPresets = ColumnFilterPresets.DeploymentCompliancePercent();
            Assert.Equal(new[] { "< 10%", "< 20%", "20-50%", "50-80%", "> 80%", "> 90%", "100%" }, compPresets.Select(p => p.Label).ToArray());

            var rows = new[]
            {
                new HardwareFirmwareAuditRow { Name = "RAM-2", MemoryGb = 2.0 },
                new HardwareFirmwareAuditRow { Name = "RAM-4", MemoryGb = 4.0 },
                new HardwareFirmwareAuditRow { Name = "RAM-8", MemoryGb = 8.0 },
                new HardwareFirmwareAuditRow { Name = "RAM-24", MemoryGb = 24.0 },
                new HardwareFirmwareAuditRow { Name = "RAM-32", MemoryGb = 32.0 },
                new HardwareFirmwareAuditRow { Name = "RAM-UNK", MemoryGb = null }
            };
            var defs = new Dictionary<string, ColumnFilterDefinition<HardwareFirmwareAuditRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["MemoryGb"] = new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "MemoryGb",
                    HeaderText = "Memory (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    NumericSelector = r => r.MemoryGb,
                    UnitSuffix = " GB",
                    RangePresets = memPresets
                }
            };

            CriterionFromPreset(memPresets[0], "MemoryGb", "Memory (GB)", " GB", out var lt4Crit);
            var lt4 = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["MemoryGb"] = lt4Crit });
            Assert.Single(lt4);
            Assert.Equal("RAM-2", lt4[0].Name);

            CriterionFromPreset(memPresets[3], "MemoryGb", "Memory (GB)", " GB", out var between16And32Crit);
            var b16_32 = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["MemoryGb"] = between16And32Crit });
            Assert.Equal(new[] { "RAM-24", "RAM-32" }, b16_32.Select(r => r.Name).ToArray());

            CriterionFromPreset(memPresets[4], "MemoryGb", "Memory (GB)", " GB", out var ge32Crit);
            var ge32 = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["MemoryGb"] = ge32Crit });
            Assert.Single(ge32);
            Assert.Equal("RAM-32", ge32[0].Name);

            // Exclusive min bound (> 80% excludes exactly 80.0%)
            var deps = new[]
            {
                new DeploymentSummaryRow { SoftwareName = "D80", TargetedCount = 100, SuccessCount = 80 },
                new DeploymentSummaryRow { SoftwareName = "D81", TargetedCount = 100, SuccessCount = 81 },
                new DeploymentSummaryRow { SoftwareName = "D90", TargetedCount = 100, SuccessCount = 90 },
                new DeploymentSummaryRow { SoftwareName = "D100", TargetedCount = 100, SuccessCount = 100 }
            };
            var depDefs = new Dictionary<string, ColumnFilterDefinition<DeploymentSummaryRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["CompliancePercent"] = new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "CompliancePercent",
                    HeaderText = "Compliance %",
                    Kind = ColumnFilterKind.NumericRange,
                    NumericSelector = d => d.CompliancePercent,
                    UnitSuffix = "%"
                }
            };
            CriterionFromPreset(compPresets[4], "CompliancePercent", "Compliance %", "%", out var gt80Crit);
            var gt80 = ColumnFilterEngine.Apply(deps, depDefs, new Dictionary<string, ColumnFilterCriterion> { ["CompliancePercent"] = gt80Crit });
            Assert.Equal(new[] { "D81", "D90", "D100" }, gt80.Select(d => d.SoftwareName).ToArray());

            CriterionFromPreset(compPresets[5], "CompliancePercent", "Compliance %", "%", out var gt90Crit);
            var gt90 = ColumnFilterEngine.Apply(deps, depDefs, new Dictionary<string, ColumnFilterCriterion> { ["CompliancePercent"] = gt90Crit });
            Assert.Single(gt90);
            Assert.Equal("D100", gt90[0].SoftwareName);

            CriterionFromPreset(compPresets[6], "CompliancePercent", "Compliance %", "%", out var eq100Crit);
            var eq100 = ColumnFilterEngine.Apply(deps, depDefs, new Dictionary<string, ColumnFilterCriterion> { ["CompliancePercent"] = eq100Crit });
            Assert.Single(eq100);
            Assert.Equal("D100", eq100[0].SoftwareName);
            Assert.Contains("> 80%", gt80Crit.FormatSummary());
        }

        private static void CriterionFromPreset(NumericRangePreset preset, string key, string name, string unit, out ColumnFilterCriterion crit)
        {
            crit = new ColumnFilterCriterion
            {
                ColumnKey = key,
                DisplayName = name,
                Kind = ColumnFilterKind.NumericRange,
                UnitSuffix = unit,
                MinValue = preset.Min,
                MaxValue = preset.Max,
                MinExclusive = preset.MinExclusive,
                MaxExclusive = preset.MaxExclusive
            };
        }

        [Fact]
        public void ColumnFilterEngine_DateRangeFiltering_BeforeAfterBetweenBlanksAndPresets()
        {
            var today = DateTime.Today;
            var rows = new[]
            {
                new OsServicingReadinessRow { Name = "OLD-90", EndOfServicingDate = today.AddDays(-95).AddHours(14) },
                new OsServicingReadinessRow { Name = "EXACT-7", EndOfServicingDate = today.AddDays(-7).AddHours(9) },
                new OsServicingReadinessRow { Name = "TODAY", EndOfServicingDate = today.AddHours(18) },
                new OsServicingReadinessRow { Name = "NEXT-30", EndOfServicingDate = today.AddDays(30) },
                new OsServicingReadinessRow { Name = "NEXT-120", EndOfServicingDate = today.AddDays(120) },
                new OsServicingReadinessRow { Name = "BLANK", EndOfServicingDate = null }
            };
            var defs = new Dictionary<string, ColumnFilterDefinition<OsServicingReadinessRow>>(StringComparer.OrdinalIgnoreCase)
            {
                ["EndOfServicingDate"] = new ColumnFilterDefinition<OsServicingReadinessRow>
                {
                    ColumnKey = "EndOfServicingDate",
                    HeaderText = "EOS Date",
                    Kind = ColumnFilterKind.DateRange,
                    DateSelector = r => r.EndOfServicingDate
                }
            };

            // Between today and today+90 ignoring time-of-day, excluding blanks
            var next90 = ColumnFilterPresets.EosServicing().Single(p => p.Label == "Next 90d");
            var betweenCrit = new ColumnFilterCriterion
            {
                ColumnKey = "EndOfServicingDate",
                DisplayName = "EOS Date",
                Kind = ColumnFilterKind.DateRange,
                FromDate = today.AddDays(next90.FromOffsetDays!.Value),
                ToDate = today.AddDays(next90.ToOffsetDays!.Value),
                FromDateExclusive = next90.FromExclusive,
                ToDateExclusive = next90.ToExclusive,
                IncludeBlanksInRange = false
            };
            var inNext90 = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["EndOfServicingDate"] = betweenCrit });
            Assert.Equal(new[] { "TODAY", "NEXT-30" }, inNext90.Select(r => r.Name).ToArray());

            // Older than 7d (strictly before today-7 -> OLD-90 only, excludes EXACT-7)
            var older7 = ColumnFilterPresets.OlderThanAgeDays().Single(p => p.Label == "Older than 7d");
            var older7Crit = new ColumnFilterCriterion
            {
                ColumnKey = "EndOfServicingDate",
                DisplayName = "EOS Date",
                Kind = ColumnFilterKind.DateRange,
                ToDate = today.AddDays(older7.ToOffsetDays!.Value),
                ToDateExclusive = older7.ToExclusive,
                IncludeBlanksInRange = true
            };
            var older7Matches = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["EndOfServicingDate"] = older7Crit });
            Assert.Equal(new[] { "OLD-90", "BLANK" }, older7Matches.Select(r => r.Name).ToArray());

            // LAPS Expiration presets shape + Exclusive After (> TODAY)
            var lapsPresets = ColumnFilterPresets.LapsExpiration();
            Assert.Equal(new[] { "Expired", "Next 7d", "Next 14d", "Next 30d" }, lapsPresets.Select(p => p.Label).ToArray());
            var afterTodayCrit = new ColumnFilterCriterion
            {
                ColumnKey = "EndOfServicingDate",
                DisplayName = "EOS Date",
                Kind = ColumnFilterKind.DateRange,
                FromDate = today,
                FromDateExclusive = true,
                IncludeBlanksInRange = false
            };
            var afterToday = ColumnFilterEngine.Apply(rows, defs, new Dictionary<string, ColumnFilterCriterion> { ["EndOfServicingDate"] = afterTodayCrit });
            Assert.Equal(new[] { "NEXT-30", "NEXT-120" }, afterToday.Select(r => r.Name).ToArray());
            Assert.Contains(">", afterTodayCrit.FormatSummary());
        }

        [Fact]
        public void DynamicAnalyzerSliceBuilders_ReAggregateFilteredRowsAccurately()
        {
            var now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            var healthInput = new[]
            {
                new ClientHealthRow { Name = "PC-1", HasClient = true, IsActive = true, ClientVersion = "5.00.9128.1007", ClientCheckResult = "Passed", LastPolicyRequest = now.AddDays(-1), LastHardwareScan = now.AddDays(-2) },
                new ClientHealthRow { Name = "PC-2", HasClient = true, IsActive = true, ClientVersion = "5.00.9000.1000", ClientCheckResult = "Failed", LastPolicyRequest = now.AddDays(-30), LastHardwareScan = now.AddDays(-20) }
            };
            var healthRes = ClientHealthAnalyzer.Analyze(healthInput, "5.00.9128.1000", staleDays: 14, nowUtc: now);
            var onlyHealthy = healthRes.Rows.Where(r => r.HealthStatus == "Healthy");
            var hSlices = ClientHealthAnalyzer.BuildHealthStatusSlices(onlyHealthy);
            var cSlices = ClientHealthAnalyzer.BuildClientCheckSlices(onlyHealthy);
            var vSlices = ClientHealthAnalyzer.BuildVersionCurrencySlices(onlyHealthy);
            Assert.Single(hSlices);
            Assert.Equal("Healthy", hSlices[0].Key);
            Assert.Single(cSlices);
            Assert.Equal("Passed", cSlices[0].Key);
            Assert.Single(vSlices);
            Assert.Equal("Current", vSlices[0].Key);

            var depSnap = DeploymentStatusAnalyzer.Analyze(new[]
            {
                new DeploymentSummaryRow { DeploymentId = "D1", SoftwareName = "App 1", FeatureType = DeploymentStatusAnalyzer.MapFeatureType(1), TargetedCount = 10, SuccessCount = 10, ErrorCount = 0 },
                new DeploymentSummaryRow { DeploymentId = "D2", SoftwareName = "TS 1", FeatureType = DeploymentStatusAnalyzer.MapFeatureType(7), TargetedCount = 10, SuccessCount = 5, ErrorCount = 5 }
            });
            var depHealth = DeploymentStatusAnalyzer.BuildHealthSlices(depSnap.Deployments.Where(d => d.FeatureType == DeploymentFeatureType.TaskSequence));
            var depType = DeploymentStatusAnalyzer.BuildTypeSlices(depSnap.Deployments.Where(d => d.HealthState == "Healthy"));
            Assert.Single(depHealth);
            Assert.Equal("Errors", depHealth[0].Key);
            Assert.Single(depType);
            Assert.Equal("Application", depType[0].Key);

            var osRes = OsServicingReadinessAnalyzer.Analyze(new[]
            {
                new OsServicingReadinessRow { Name = "PC-A", OperatingSystem = "Microsoft Windows 10 Enterprise", OsBuild = "10.0.19045", UpgExU = "Green", TpmStatus = "TPM 2.0 Ready", SecureBootStatus = "Enabled", TotalRamGb = 16, FreeDiskGb = 80 },
                new OsServicingReadinessRow { Name = "PC-B", OperatingSystem = "Microsoft Windows 10 Enterprise", OsBuild = "10.0.19045", UpgExU = "Red", RedReason = "Tpm", TpmStatus = "TPM 1.2 Ready", SecureBootStatus = "Disabled", TotalRamGb = 4, FreeDiskGb = 12 }
            }, now);
            var readyOnly = OsServicingReadinessAnalyzer.BuildReadinessSlices(osRes.Rows.Where(r => r.Name == "PC-A"));
            var servOnly = OsServicingReadinessAnalyzer.BuildServicingSlices(osRes.Rows.Where(r => r.Name == "PC-B"));
            var verOnly = OsServicingReadinessAnalyzer.BuildVersionSlices(osRes.Rows.Where(r => r.Name == "PC-A"));
            Assert.Equal(1, readyOnly.Sum(s => s.Value));
            Assert.Equal(1, servOnly.Sum(s => s.Value));
            Assert.Equal("Win10 22H2", verOnly.Single().Key);

            var blRows = new[]
            {
                new ComplianceBaselineDeviceRow { DeviceName = "PC-1", BaselineName = "B1", ComplianceState = "Compliant" },
                new ComplianceBaselineDeviceRow { DeviceName = "PC-2", BaselineName = "B2", ComplianceState = "Non-Compliant" }
            };
            Assert.Equal(1, ComplianceBaselineAnalyzer.BuildComplianceSlices(blRows.Skip(1)).Sum(s => s.Value));
            Assert.Equal("B2", ComplianceBaselineAnalyzer.BuildBaselineNonComplianceSlices(blRows.Skip(1)).Single().Key);

            var bSnap = BoundaryAuditAnalyzer.Analyze(
                new[] { new BoundaryGroupAuditRow { GroupId = "1", GroupName = "HQ", SiteSystemCount = 1 } },
                new[]
                {
                    new BoundaryItemRow { BoundaryId = "10", DisplayName = "Assigned", BoundaryType = "IP Subnet", Value = "10.0.1.0", GroupCount = 1 },
                    new BoundaryItemRow { BoundaryId = "11", DisplayName = "Orphan", BoundaryType = "IP Subnet", Value = "192.168.1.0", GroupCount = 0 }
                },
                Array.Empty<(string, string, string[], string[], string)>());
            Assert.Equal("Unassigned", BoundaryAuditAnalyzer.BuildBoundaryHealthSlices(bSnap.Boundaries.Where(b => b.BoundaryId == "11")).Single().Key);

            var siteComps = new[] { new SiteComponentStatusRow { Status = "Critical" }, new SiteComponentStatusRow { Status = "Healthy" } };
            var siteSys = new[] { new SiteSystemHealthRow { DiskHealth = "Warning (<=20%)" }, new SiteSystemHealthRow { DiskHealth = "Healthy (>20%)" } };
            Assert.Equal("Critical", SiteHealthAnalyzer.BuildComponentStatusSlices(siteComps.Take(1)).Single(s => s.Value > 0).Key);
            Assert.Equal("Warning (<=20%)", SiteHealthAnalyzer.BuildDiskHealthSlices(siteSys.Take(1)).Single(s => s.Value > 0).Key);

            var updRes = SoftwareUpdatesAnalyzer.Analyze(
                new[]
                {
                    new TargetDevice { ResourceId = "1", Name = "PC-1" },
                    new TargetDevice { ResourceId = "2", Name = "PC-2" }
                },
                new[]
                {
                    new RawDeviceUpdateRecord { ResourceId = "1", DeviceName = "PC-1", StatusCode = 3, Classification = "Security Updates", IsDeployed = true },
                    new RawDeviceUpdateRecord { ResourceId = "2", DeviceName = "PC-2", StatusCode = 2, Classification = "Security Updates", IsDeployed = true }
                },
                new SoftwareUpdatesFilter { LimitToDeployedUpdates = false, UpdatesOlderThanDays = 0, IncludeSecurityUpdates = true },
                nowUtc: now);
            var nonCompRows = updRes.DeviceRows.Where(r => r.DeviceName == "PC-2").ToList();
            Assert.Equal("NonCompliant", SoftwareUpdatesAnalyzer.BuildComplianceSlices(nonCompRows).Single(s => s.Value > 0).Key);
            Assert.Equal("Security", SoftwareUpdatesAnalyzer.BuildMissingByCategorySlices(nonCompRows).Single(s => s.Value > 0).Key);
        }
    }
}
