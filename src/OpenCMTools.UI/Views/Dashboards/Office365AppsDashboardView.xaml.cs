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
    public partial class Office365AppsDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<Office365ClientRow> _allRows = new List<Office365ClientRow>();
        private List<Office365AuditDimension> _selectedDimensions = new List<Office365AuditDimension>
        {
            Office365AuditDimension.Channel,
            Office365AuditDimension.UpdateCurrency,
            Office365AuditDimension.Platform,
            Office365AuditDimension.ConfigMgrManaged
        };
        private readonly Dictionary<Office365AuditDimension, string> _activeFilters = new Dictionary<Office365AuditDimension, string>();
        private readonly Dictionary<Office365AuditDimension, InteractivePieChart> _chartControls = new Dictionary<Office365AuditDimension, InteractivePieChart>();
        private readonly DataGridColumnFilterManager<Office365ClientRow> _columnFilterManager;

        public Office365AppsDashboardView(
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
            _columnFilterManager = new DataGridColumnFilterManager<Office365ClientRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                () => Office365AppsAnalyzer.ApplyFilters(ApplySearchFilter(_allRows), _activeFilters),
                RefreshChartsAndGrid,
                _settings.Theme);

            RebuildChartStrip();

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<Office365ClientRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "Name", HeaderText = "Device Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "Channel", HeaderText = "Update Channel", TextSelector = r => r.Channel },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "VersionToReport", HeaderText = "Installed Version", TextSelector = r => r.VersionToReport },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "LatestKnownChannelVersion", HeaderText = "Channel Latest", TextSelector = r => r.LatestKnownChannelVersion },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "UpdateCurrency", HeaderText = "Update Currency", TextSelector = r => r.UpdateCurrency },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "VersionSource", HeaderText = "Ref Source", TextSelector = r => r.VersionSource },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "Platform", HeaderText = "Arch", TextSelector = r => r.Platform },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "OfficeMgmtCom", HeaderText = "ConfigMgr Managed", TextSelector = r => r.OfficeMgmtCom },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "UpdatesEnabled", HeaderText = "Updates Enabled", TextSelector = r => r.UpdatesEnabled },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "SharedComputerLicensing", HeaderText = "Shared Comp. Lic.", TextSelector = r => r.SharedComputerLicensing },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "ProductSuiteSummary", HeaderText = "Product Suite", TextSelector = r => r.ProductSuiteSummary },
                new ColumnFilterDefinition<Office365ClientRow> { ColumnKey = "ProductReleaseIds", HeaderText = "Release IDs", TextSelector = r => r.ProductReleaseIds }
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
                var result = await _smsClient.GetOffice365InventoryAsync(_smsServer, _siteCode, selectedCols);
                _allRows = result.Rows;
                CurrencySourceBadge.Text = $"Version Reference: {result.VersionCurrencySource}";

                foreach (var err in result.Errors) _errors.Add(err);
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
                _selectedDimensions = dlg.SelectedOffice365Dimensions;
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

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshChartsAndGrid();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _activeFilters.Clear();
            SearchBox.Text = string.Empty;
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
                    ChartTitle = Office365AppsAnalyzer.GetDimensionDisplayName(dim),
                    Width = 370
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

        private void OnChartSliceClicked(Office365AuditDimension dim, PieSliceData? slice)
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

        private List<Office365ClientRow> ApplySearchFilter(IEnumerable<Office365ClientRow> rows)
        {
            var search = SearchBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(search)) return rows.ToList();

            return rows.Where(r =>
                r.Name.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.Channel.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.VersionToReport.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ProductReleaseIds.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        private void RefreshChartsAndGrid()
        {
            bool nested = NestedFilteringCheck.IsChecked == true;
            var searchFiltered = ApplySearchFilter(_allRows);
            var columnFiltered = _columnFilterManager.ApplyFilters(searchFiltered);
            var filteredRows = Office365AppsAnalyzer.ApplyFilters(columnFiltered, _activeFilters);

            foreach (var kv in _chartControls)
            {
                var dim = kv.Key;
                var chart = kv.Value;

                List<Office365ClientRow> sourceForChart;
                if (nested && _activeFilters.Count > 0)
                {
                    var otherFilters = _activeFilters
                        .Where(f => f.Key != dim)
                        .ToDictionary(f => f.Key, f => f.Value);
                    sourceForChart = Office365AppsAnalyzer.ApplyFilters(columnFiltered, otherFilters);
                }
                else
                {
                    sourceForChart = columnFiltered;
                }

                chart.SelectedSliceKey = _activeFilters.TryGetValue(dim, out var sel) ? sel : null;
                chart.Slices = Office365AppsAnalyzer.BuildSlices(sourceForChart, dim);
            }

            ResultsGrid.ItemsSource = filteredRows;
            var search = SearchBox.Text?.Trim();
            bool hasFilter = _activeFilters.Count > 0 || !string.IsNullOrWhiteSpace(search) || _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFilter)
            {
                FilterStatusText.Text = $"Showing all {filteredRows.Count} device(s)";
            }
            else
            {
                var parts = new List<string>();
                if (_activeFilters.Count > 0)
                {
                    parts.Add(string.Join(" AND ", _activeFilters.Select(kv => $"{Office365AppsAnalyzer.GetDimensionDisplayName(kv.Key)}={kv.Value}")));
                }
                if (!string.IsNullOrWhiteSpace(search))
                {
                    parts.Add($"Search=\"{search}\"");
                }
                var colSummary = _columnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(colSummary))
                {
                    parts.Add(colSummary);
                }
                FilterStatusText.Text = $"Filtered ({string.Join(" AND ", parts)}): {filteredRows.Count} of {_allRows.Count} device(s)";
            }
        }

        private TargetDevice[] ToTargets(IEnumerable<Office365ClientRow> rows) =>
            rows.Select(r => new TargetDevice
            {
                Name = r.Name,
                ResourceId = r.ResourceId,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            }).ToArray();

        private void DispatchSelected(string actionKey)
        {
            var targets = ToTargets(ResultsGrid.SelectedItems.OfType<Office365ClientRow>());
            if (targets.Length == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = actionKey,
                Devices = targets,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void AddFilteredToCollection_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<Office365ClientRow>)?.ToList() ?? _allRows;
            var targets = ToTargets(rows);
            if (targets.Length == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.AddDevicesToCollection,
                Devices = targets,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void AddToCollection_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.AddDevicesToCollection);
        private void UpdatesScan_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.SoftwareUpdatesScan);
        private void UpdatesEval_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.SoftwareUpdatesDeploymentEval);
        private void HardwareInventory_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.HardwareInventory);
        private void RemoteSoftwareCenter_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RemoteSoftwareCenter);
        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new Office365AppsDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Microsoft 365 Apps (Office 365)", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<Office365ClientRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "Microsoft365AppsAudit.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<Office365ClientRow>("Device Name", r => r.Name),
                new CsvColumn<Office365ClientRow>("Operating System", r => r.OperatingSystem),
                new CsvColumn<Office365ClientRow>("Update Channel", r => r.Channel),
                new CsvColumn<Office365ClientRow>("Installed Version", r => r.VersionToReport),
                new CsvColumn<Office365ClientRow>("Channel Latest", r => r.LatestKnownChannelVersion),
                new CsvColumn<Office365ClientRow>("Update Currency", r => r.UpdateCurrency),
                new CsvColumn<Office365ClientRow>("Version Reference Source", r => r.VersionSource),
                new CsvColumn<Office365ClientRow>("Architecture", r => r.Platform),
                new CsvColumn<Office365ClientRow>("ConfigMgr Managed (OfficeMgmtCOM)", r => r.OfficeMgmtCom),
                new CsvColumn<Office365ClientRow>("Updates Enabled", r => r.UpdatesEnabled),
                new CsvColumn<Office365ClientRow>("Shared Computer Licensing", r => r.SharedComputerLicensing),
                new CsvColumn<Office365ClientRow>("Product Suite", r => r.ProductSuiteSummary),
                new CsvColumn<Office365ClientRow>("Product Release IDs", r => r.ProductReleaseIds),
                new CsvColumn<Office365ClientRow>("CDN Base URL", r => r.CdnBaseUrl)
            });
        }
    }
}
