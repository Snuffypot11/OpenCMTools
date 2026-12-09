using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Export;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Controls;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Dashboards
{
    public partial class HardwareFirmwareAuditDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<HardwareFirmwareAuditRow> _allRows = new List<HardwareFirmwareAuditRow>();
        private List<HardwareAuditDimension> _selectedDimensions = new List<HardwareAuditDimension>
        {
            HardwareAuditDimension.Chassis,
            HardwareAuditDimension.Manufacturer,
            HardwareAuditDimension.Model
        };
        private readonly Dictionary<HardwareAuditDimension, string> _activeFilters = new Dictionary<HardwareAuditDimension, string>();
        private readonly Dictionary<HardwareAuditDimension, InteractivePieChart> _chartControls = new Dictionary<HardwareAuditDimension, InteractivePieChart>();
        private readonly DataGridColumnFilterManager<HardwareFirmwareAuditRow> _columnFilterManager;

        public HardwareFirmwareAuditDashboardView(
            ISmsProviderClient smsClient,
            string smsServer,
            string siteCode,
            OpenCMToolsSettings settings,
            bool isPoppedOut = false)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();
            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _settings = settings;

            ErrorDrawer.Errors = _errors;
            if (isPoppedOut) PopOutButton.Visibility = Visibility.Collapsed;

            CollectionDropdown.PlaceholderText = "Select ConfigMgr Collection(s) (blank = all devices)";
            _columnFilterManager = new DataGridColumnFilterManager<HardwareFirmwareAuditRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                () => HardwareFirmwareAnalyzer.ApplyFilters(_allRows, _activeFilters),
                RefreshChartsAndGrid,
                _settings.Theme);

            RebuildChartStrip();

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<HardwareFirmwareAuditRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "Name", HeaderText = "Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "DistinguishedName", HeaderText = "Distinguished Name", TextSelector = r => r.DistinguishedName },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "Manufacturer", HeaderText = "Manufacturer", TextSelector = r => r.Manufacturer },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "Model", HeaderText = "Model", TextSelector = r => r.Model },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "ChassisType", HeaderText = "Chassis Type", TextSelector = r => r.ChassisType },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "Cpu", HeaderText = "CPU", TextSelector = r => r.Cpu },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "MemoryGb",
                    HeaderText = "Memory (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.MemoryGbDisplay,
                    NumericSelector = r => r.MemoryGb,
                    UnitSuffix = " GB",
                    HardMin = 0,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "<= 8 GB", Min = 0, Max = 8 },
                        new NumericRangePreset { Label = "8-16 GB", Min = 8, Max = 16 },
                        new NumericRangePreset { Label = ">= 32 GB", Min = 32, Max = null }
                    }
                },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "Baseboard", HeaderText = "Baseboard", TextSelector = r => r.Baseboard },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "StorageSummary",
                    HeaderText = "Storage (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    AllowTextFilterOnNumeric = true,
                    TextFilterLabel = "Drive / text contains",
                    TextSelector = r => r.StorageSummary,
                    NumericSelector = r => r.TotalStorageGb,
                    UnitSuffix = " GB",
                    HardMin = 0,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 128 GB", Min = 0, Max = 128 },
                        new NumericRangePreset { Label = "128-512 GB", Min = 128, Max = 512 },
                        new NumericRangePreset { Label = ">= 512 GB", Min = 512, Max = null }
                    }
                },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow>
                {
                    ColumnKey = "StorageFreePercent",
                    HeaderText = "Storage Free (%)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.StorageFreeDisplay,
                    NumericSelector = r => r.StorageFreePercent,
                    UnitSuffix = "%",
                    HardMin = 0,
                    HardMax = 100,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 10%", Min = 0, Max = 10 },
                        new NumericRangePreset { Label = "< 20%", Min = 0, Max = 20 },
                        new NumericRangePreset { Label = "10-25%", Min = 10, Max = 25 },
                        new NumericRangePreset { Label = "25-50%", Min = 25, Max = 50 },
                        new NumericRangePreset { Label = ">= 50%", Min = 50, Max = 100 }
                    }
                },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "UefiStatus", HeaderText = "UEFI Status", TextSelector = r => r.UefiStatus },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "SecureBootStatus", HeaderText = "SecureBoot Status", TextSelector = r => r.SecureBootStatus },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "TpmStatus", HeaderText = "TPM Status", TextSelector = r => r.TpmStatus },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "BiosVersion", HeaderText = "BIOS Version", TextSelector = r => r.BiosVersion },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "BiosReleaseDate", HeaderText = "BIOS Date", TextSelector = r => r.BiosReleaseDate.HasValue ? r.BiosReleaseDate.Value.ToString("yyyy-MM-dd") : string.Empty },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "OperatingSystem", HeaderText = "OS", TextSelector = r => r.OperatingSystem },
                new ColumnFilterDefinition<HardwareFirmwareAuditRow> { ColumnKey = "OsVersion", HeaderText = "OS Version", TextSelector = r => r.OsVersion }
            };

        private async Task LoadCollectionsAsync()
        {
            if (string.IsNullOrWhiteSpace(_smsServer) || string.IsNullOrWhiteSpace(_siteCode))
            {
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured." });
                return;
            }

            try
            {
                var cols = await _smsClient.GetDeviceCollectionsAsync(_smsServer, _siteCode);
                CollectionDropdown.SetItems(cols.Select(c => new SelectableItem { Key = c.CollectionId, DisplayText = $"{c.Name} ({c.CollectionId})" }));
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _smsServer, Message = ex.Message });
            }
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_smsServer) || string.IsNullOrWhiteSpace(_siteCode))
            {
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured." });
                return;
            }

            ScanButton.IsEnabled = false;
            ScanButton.Content = "Scanning...";
            _errors.Clear();
            _activeFilters.Clear();
            _columnFilterManager.ClearAll();

            try
            {
                var selectedCols = CollectionDropdown.GetSelectedKeys();
                var rows = await _smsClient.GetHardwareFirmwareInventoryAsync(_smsServer, _siteCode, selectedCols);
                _allRows = rows.ToList();
                RefreshChartsAndGrid();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _smsServer, Message = ex.Message, Details = ex.ToString() });
            }
            finally
            {
                ScanButton.Content = "Scan";
                ScanButton.IsEnabled = true;
            }
        }

        private void SelectCharts_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SelectChartsDialog(_selectedDimensions, _settings);
            var owner = Window.GetWindow(this);
            if (owner != null) dlg.Owner = owner;

            if (dlg.ShowDialog() == true)
            {
                _selectedDimensions = dlg.SelectedDimensions;
                foreach (var key in _activeFilters.Keys.Where(k => !_selectedDimensions.Contains(k)).ToList())
                {
                    _activeFilters.Remove(key);
                }
                RebuildChartStrip();
                RefreshChartsAndGrid();
            }
        }

        private void NestedFiltering_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            if (NestedFilteringCheck.IsChecked != true && _activeFilters.Count > 1)
            {
                var last = _activeFilters.Last();
                _activeFilters.Clear();
                _activeFilters[last.Key] = last.Value;
            }
            RefreshChartsAndGrid();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _activeFilters.Clear();
            _columnFilterManager.ClearAll();
            RefreshChartsAndGrid();
        }

        private void RebuildChartStrip()
        {
            ChartsStripPanel.Children.Clear();
            _chartControls.Clear();

            for (int i = 0; i < _selectedDimensions.Count; i++)
            {
                var dim = _selectedDimensions[i];
                var chart = new InteractivePieChart
                {
                    ChartTitle = HardwareFirmwareAnalyzer.GetDimensionDisplayName(dim),
                    Width = 390
                };
                chart.SliceClicked += (_, slice) => OnChartSliceClicked(dim, slice);

                var border = new Border
                {
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, i < _selectedDimensions.Count - 1 ? 10 : 0, 0),
                    Child = chart
                };
                border.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                border.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSubtle");

                _chartControls[dim] = chart;
                ChartsStripPanel.Children.Add(border);
            }
        }

        private void OnChartSliceClicked(HardwareAuditDimension dim, PieSliceData? slice)
        {
            bool nested = NestedFilteringCheck.IsChecked == true;
            if (!nested)
            {
                _activeFilters.Clear();
            }

            if (slice == null)
            {
                _activeFilters.Remove(dim);
            }
            else
            {
                _activeFilters[dim] = slice.Key;
            }

            RefreshChartsAndGrid();
        }

        private void RefreshChartsAndGrid()
        {
            bool nested = NestedFilteringCheck.IsChecked == true;
            var columnFiltered = _columnFilterManager.ApplyFilters(_allRows);
            var filteredRows = HardwareFirmwareAnalyzer.ApplyFilters(columnFiltered, _activeFilters);

            foreach (var kv in _chartControls)
            {
                var dim = kv.Key;
                var chart = kv.Value;

                // Each pie chart respects active column filters, plus all OTHER pie filters when Nested Filtering is enabled
                List<HardwareFirmwareAuditRow> sourceForChart;
                if (nested && _activeFilters.Count > 0)
                {
                    var otherFilters = _activeFilters
                        .Where(f => f.Key != dim)
                        .ToDictionary(f => f.Key, f => f.Value);
                    sourceForChart = HardwareFirmwareAnalyzer.ApplyFilters(columnFiltered, otherFilters);
                }
                else
                {
                    sourceForChart = columnFiltered;
                }

                chart.SelectedSliceKey = _activeFilters.TryGetValue(dim, out var sel) ? sel : null;
                chart.Slices = HardwareFirmwareAnalyzer.BuildSlices(sourceForChart, dim);
            }

            ResultsGrid.ItemsSource = filteredRows;
            bool hasAnyFilter = _activeFilters.Count > 0 || _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasAnyFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasAnyFilter)
            {
                FilterStatusText.Text = $"Showing all {filteredRows.Count} device(s)";
            }
            else
            {
                var parts = new List<string>();
                if (_activeFilters.Count > 0)
                {
                    parts.Add(string.Join(" AND ", _activeFilters.Select(kv => $"{HardwareFirmwareAnalyzer.GetDimensionDisplayName(kv.Key)}={kv.Value}")));
                }
                var colSummary = _columnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(colSummary))
                {
                    parts.Add(colSummary);
                }
                FilterStatusText.Text = $"Filtered ({string.Join(" AND ", parts)}): {filteredRows.Count} of {_allRows.Count} device(s)";
            }
        }

        private TargetDevice[] GetSelectedDevices() =>
            ResultsGrid.SelectedItems.OfType<HardwareFirmwareAuditRow>()
                .Select(r => new TargetDevice
                {
                    Name = r.Name,
                    ResourceId = r.ResourceId,
                    SmsProviderServer = _smsServer,
                    SiteCode = _siteCode
                }).ToArray();

        private void DispatchSelected(string actionKey)
        {
            var targets = GetSelectedDevices();
            if (targets.Length == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = actionKey,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets
            });
        }

        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);
        private void ClientInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ClientInformation);
        private void HardwareInventoryCycle_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.HardwareInventory);
        private void PingSystems_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.PingSystems);

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<HardwareFirmwareAuditRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = $"OpenCMTools_HardwareFirmwareAudit_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
            if (dlg.ShowDialog() == true)
            {
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<HardwareFirmwareAuditRow>("Name", r => r.Name),
                    new CsvColumn<HardwareFirmwareAuditRow>("Distinguished Name", r => r.DistinguishedName),
                    new CsvColumn<HardwareFirmwareAuditRow>("Manufacturer", r => r.Manufacturer),
                    new CsvColumn<HardwareFirmwareAuditRow>("Model", r => r.Model),
                    new CsvColumn<HardwareFirmwareAuditRow>("Chassis Type", r => r.ChassisType),
                    new CsvColumn<HardwareFirmwareAuditRow>("CPU", r => r.Cpu),
                    new CsvColumn<HardwareFirmwareAuditRow>("Memory (GB)", r => r.MemoryGbDisplay),
                    new CsvColumn<HardwareFirmwareAuditRow>("Baseboard", r => r.Baseboard),
                    new CsvColumn<HardwareFirmwareAuditRow>("Storage (GB)", r => r.StorageSummary),
                    new CsvColumn<HardwareFirmwareAuditRow>("Total Storage (GB)", r => r.TotalStorageGb),
                    new CsvColumn<HardwareFirmwareAuditRow>("Storage Free (%)", r => r.StorageFreeDisplay),
                    new CsvColumn<HardwareFirmwareAuditRow>("Min Storage Free (%)", r => r.StorageFreePercent),
                    new CsvColumn<HardwareFirmwareAuditRow>("UEFI Status", r => r.UefiStatus),
                    new CsvColumn<HardwareFirmwareAuditRow>("SecureBoot Status", r => r.SecureBootStatus),
                    new CsvColumn<HardwareFirmwareAuditRow>("TPM Status", r => r.TpmStatus),
                    new CsvColumn<HardwareFirmwareAuditRow>("BIOS Version", r => r.BiosVersion),
                    new CsvColumn<HardwareFirmwareAuditRow>("BIOS Release Date", r => r.BiosReleaseDate),
                    new CsvColumn<HardwareFirmwareAuditRow>("OS", r => r.OperatingSystem),
                    new CsvColumn<HardwareFirmwareAuditRow>("OS Version", r => r.OsVersion)
                });
            }
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new HardwareFirmwareAuditDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Hardware and Firmware Audit", popped, _settings).Show();
        }
    }
}
