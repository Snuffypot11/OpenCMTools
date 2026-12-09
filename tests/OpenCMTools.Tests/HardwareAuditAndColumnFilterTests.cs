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
        }
    }
}
