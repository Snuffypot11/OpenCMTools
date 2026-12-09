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
    public partial class ComplianceBaselinesDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<ComplianceBaselineDeviceRow> _allRows = new List<ComplianceBaselineDeviceRow>();
        private List<ComplianceBaselineSummary> _baselines = new List<ComplianceBaselineSummary>();
        private string? _stateFilter;
        private string? _baselineSliceFilter;
        private readonly DataGridColumnFilterManager<ComplianceBaselineDeviceRow> _columnFilterManager;

        public ComplianceBaselinesDashboardView(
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

            CollectionDropdown.PlaceholderText = "Select ConfigMgr Collection(s) (blank = all baselines)";
            BaselineFilterCombo.Items.Add("All Baselines");
            BaselineFilterCombo.SelectedIndex = 0;

            _columnFilterManager = new DataGridColumnFilterManager<ComplianceBaselineDeviceRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredRows,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<ComplianceBaselineDeviceRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "DeviceName", HeaderText = "Device Name", TextSelector = r => r.DeviceName },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "BaselineName", HeaderText = "Baseline Name", TextSelector = r => r.BaselineName },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "CollectionName", HeaderText = "Collection", TextSelector = r => r.CollectionName },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "ComplianceState", HeaderText = "Compliance State", TextSelector = r => r.ComplianceState },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "NonCompliantRules", HeaderText = "Non-Compliant Rule / CI", TextSelector = r => r.NonCompliantRules },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "ErrorCodeHex", HeaderText = "Error Hex", TextSelector = r => r.ErrorCodeHex },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "ErrorDescription", HeaderText = "Error Description", TextSelector = r => r.ErrorDescription },
                new ColumnFilterDefinition<ComplianceBaselineDeviceRow> { ColumnKey = "LastComplianceTime", HeaderText = "Last Evaluated", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastComplianceTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() }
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
            _stateFilter = null;
            _baselineSliceFilter = null;
            _columnFilterManager.ClearAll();

            try
            {
                var selectedCols = CollectionDropdown.GetSelectedKeys();
                var result = await _smsClient.GetComplianceBaselinesAsync(_smsServer, _siteCode, selectedCols);
                _allRows = result.DeviceRows;
                _baselines = result.Baselines;

                BaselineFilterCombo.Items.Clear();
                BaselineFilterCombo.Items.Add("All Baselines");
                foreach (var name in result.Baselines
                    .Select(b => b.BaselineName)
                    .Concat(_allRows.Select(r => r.BaselineName))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                {
                    BaselineFilterCombo.Items.Add(name);
                }
                BaselineFilterCombo.SelectedIndex = 0;

                foreach (var err in result.Errors) _errors.Add(err);
                ApplyFilters();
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

        private void ComplianceChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _stateFilter = slice?.Key;
            ComplianceChart.SelectedSliceKey = _stateFilter;
            ApplyFilters();
        }

        private void BaselineIssuesChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _baselineSliceFilter = slice?.Key;
            BaselineIssuesChart.SelectedSliceKey = _baselineSliceFilter;
            ApplyFilters();
        }

        private void BaselineFilter_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyFilters(); }
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _stateFilter = null;
            _baselineSliceFilter = null;
            ComplianceChart.SelectedSliceKey = null;
            BaselineIssuesChart.SelectedSliceKey = null;
            BaselineFilterCombo.SelectedIndex = 0;
            SearchBox.Text = string.Empty;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<ComplianceBaselineDeviceRow> ApplySearchAndComboBaseline(IEnumerable<ComplianceBaselineDeviceRow> rows)
        {
            var q = rows;
            var comboBaseline = BaselineFilterCombo.SelectedItem as string;
            if (!string.IsNullOrWhiteSpace(comboBaseline) && !string.Equals(comboBaseline, "All Baselines", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(r => string.Equals(r.BaselineName, comboBaseline, StringComparison.OrdinalIgnoreCase));
            }

            var search = SearchBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(search))
            {
                q = q.Where(r =>
                    r.DeviceName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.BaselineName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.NonCompliantRules.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.ErrorDescription.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return q;
        }

        private IEnumerable<ComplianceBaselineDeviceRow> FilterByStateSlice(IEnumerable<ComplianceBaselineDeviceRow> rows) =>
            string.IsNullOrWhiteSpace(_stateFilter)
                ? rows
                : rows.Where(r => string.Equals(r.ComplianceState, _stateFilter, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<ComplianceBaselineDeviceRow> FilterByBaselineSlice(IEnumerable<ComplianceBaselineDeviceRow> rows) =>
            string.IsNullOrWhiteSpace(_baselineSliceFilter)
                ? rows
                : rows.Where(r => string.Equals(r.BaselineName, _baselineSliceFilter, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<ComplianceBaselineDeviceRow> GetPreColumnFilteredRows() =>
            FilterByStateSlice(FilterByBaselineSlice(ApplySearchAndComboBaseline(_allRows)));

        private void ApplyFilters()
        {
            var baseSearchAndCol = _columnFilterManager.ApplyFilters(ApplySearchAndComboBaseline(_allRows));
            var fallback = _allRows.Count == 0 ? _baselines : null;

            ComplianceChart.SelectedSliceKey = _stateFilter;
            ComplianceChart.Slices = ComplianceBaselineAnalyzer.BuildComplianceSlices(FilterByBaselineSlice(baseSearchAndCol), fallback);

            BaselineIssuesChart.SelectedSliceKey = _baselineSliceFilter;
            BaselineIssuesChart.Slices = ComplianceBaselineAnalyzer.BuildBaselineNonComplianceSlices(FilterByStateSlice(baseSearchAndCol), fallback);

            var filtered = FilterByStateSlice(FilterByBaselineSlice(baseSearchAndCol)).ToList();
            ResultsGrid.ItemsSource = filtered;

            var comboBaseline = BaselineFilterCombo.SelectedItem as string;
            var effectiveBaseline = !string.IsNullOrWhiteSpace(_baselineSliceFilter)
                ? _baselineSliceFilter
                : (string.Equals(comboBaseline, "All Baselines", StringComparison.OrdinalIgnoreCase) ? null : comboBaseline);
            var search = SearchBox.Text?.Trim();
            var colSummary = _columnFilterManager.GetActiveSummary();

            bool hasFilter = !string.IsNullOrWhiteSpace(_stateFilter) || !string.IsNullOrWhiteSpace(effectiveBaseline) ||
                             !string.IsNullOrWhiteSpace(search) || _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = hasFilter
                ? (string.IsNullOrWhiteSpace(colSummary)
                    ? $"Showing {filtered.Count} of {_allRows.Count} compliance record(s)"
                    : $"Filtered ({colSummary}): {filtered.Count} of {_allRows.Count} compliance record(s)")
                : $"Showing all {filtered.Count} compliance record(s)";
        }

        private void DispatchSelected(string actionKey)
        {
            var targets = ResultsGrid.SelectedItems.OfType<ComplianceBaselineDeviceRow>()
                .GroupBy(r => r.DeviceName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Select(r => new TargetDevice
                {
                    Name = r.DeviceName,
                    ResourceId = r.ResourceId,
                    SmsProviderServer = _smsServer,
                    SiteCode = _siteCode
                }).ToArray();
            if (targets.Length == 0) return;

            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = actionKey,
                Devices = targets,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void RemoteSoftwareCenter_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RemoteSoftwareCenter);
        private void MachinePolicy_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.MachinePolicyRetrievalAndEval);
        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);
        private void ClientInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ClientInformation);
        private void AddToCollection_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.AddDevicesToCollection);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new ComplianceBaselinesDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Compliance Baselines", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<ComplianceBaselineDeviceRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "ComplianceBaselines.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<ComplianceBaselineDeviceRow>("Device Name", r => r.DeviceName),
                new CsvColumn<ComplianceBaselineDeviceRow>("Baseline Name", r => r.BaselineName),
                new CsvColumn<ComplianceBaselineDeviceRow>("Collection", r => r.CollectionName),
                new CsvColumn<ComplianceBaselineDeviceRow>("Compliance State", r => r.ComplianceState),
                new CsvColumn<ComplianceBaselineDeviceRow>("Non-Compliant Rule / CI", r => r.NonCompliantRules),
                new CsvColumn<ComplianceBaselineDeviceRow>("Error Hex", r => r.ErrorCodeHex),
                new CsvColumn<ComplianceBaselineDeviceRow>("Error Description", r => r.ErrorDescription),
                new CsvColumn<ComplianceBaselineDeviceRow>("Last Evaluated", r => r.LastComplianceTime)
            });
        }
    }
}
