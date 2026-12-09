using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public partial class DeploymentStatusDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<DeploymentSummaryRow> _allDeployments = new List<DeploymentSummaryRow>();
        private string? _healthFilter;
        private string? _typeSliceFilter;
        private readonly DataGridColumnFilterManager<DeploymentSummaryRow> _columnFilterManager;

        public DeploymentStatusDashboardView(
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

            _columnFilterManager = new DataGridColumnFilterManager<DeploymentSummaryRow>(
                DeploymentsGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredDeployments,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<DeploymentSummaryRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<DeploymentSummaryRow> { ColumnKey = "SoftwareName", HeaderText = "Software / Deployment", TextSelector = r => r.SoftwareName },
                new ColumnFilterDefinition<DeploymentSummaryRow> { ColumnKey = "DeploymentTypeLabel", HeaderText = "Type", TextSelector = r => r.DeploymentTypeLabel },
                new ColumnFilterDefinition<DeploymentSummaryRow> { ColumnKey = "CollectionName", HeaderText = "Collection", TextSelector = r => r.CollectionName },
                new ColumnFilterDefinition<DeploymentSummaryRow> { ColumnKey = "IntentLabel", HeaderText = "Intent", TextSelector = r => r.IntentLabel },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "TargetedCount",
                    HeaderText = "Targeted",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.TargetedCount.ToString(),
                    NumericSelector = r => r.TargetedCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 50", Min = 50, Max = null },
                        new NumericRangePreset { Label = ">= 250", Min = 250, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "SuccessCount",
                    HeaderText = "Success",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.SuccessCount.ToString(),
                    NumericSelector = r => r.SuccessCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 50", Min = 50, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "InProgressCount",
                    HeaderText = "In Progress",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.InProgressCount.ToString(),
                    NumericSelector = r => r.InProgressCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "ErrorCount",
                    HeaderText = "Errors",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.ErrorCount.ToString(),
                    NumericSelector = r => r.ErrorCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "RequirementsNotMetCount",
                    HeaderText = "Req. Not Met",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.RequirementsNotMetCount.ToString(),
                    NumericSelector = r => r.RequirementsNotMetCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "UnknownCount",
                    HeaderText = "Unknown",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.UnknownCount.ToString(),
                    NumericSelector = r => r.UnknownCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow>
                {
                    ColumnKey = "CompliancePercent",
                    HeaderText = "Compliance %",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    HardMax = 100,
                    UnitSuffix = "%",
                    TextSelector = r => $"{r.CompliancePercent:0.0}%",
                    NumericSelector = r => r.CompliancePercent,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 50%", Min = 0, Max = 50 },
                        new NumericRangePreset { Label = "50-90%", Min = 50, Max = 90 },
                        new NumericRangePreset { Label = ">= 90%", Min = 90, Max = 100 },
                        new NumericRangePreset { Label = "100%", Min = 100, Max = 100 }
                    }
                },
                new ColumnFilterDefinition<DeploymentSummaryRow> { ColumnKey = "DeploymentId", HeaderText = "Deployment ID", TextSelector = r => r.DeploymentId }
            };

        private async Task LoadAsync()
        {
            if (string.IsNullOrWhiteSpace(_smsServer) || string.IsNullOrWhiteSpace(_siteCode))
            {
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured." });
                return;
            }

            RefreshButton.IsEnabled = false;
            RefreshButton.Content = "Loading...";
            _errors.Clear();

            try
            {
                var snap = await _smsClient.GetDeploymentStatusSnapshotAsync(_smsServer, _siteCode);
                _allDeployments = snap.Deployments;

                HealthChart.SelectedSliceKey = _healthFilter;
                TypeChart.SelectedSliceKey = _typeSliceFilter;
                HealthChart.Slices = snap.HealthSlices;
                TypeChart.Slices = snap.TypeSlices;

                foreach (var err in snap.Errors) _errors.Add(err);
                ApplyFilters();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _smsServer, Message = ex.Message, Details = ex.ToString() });
            }
            finally
            {
                RefreshButton.Content = "Refresh";
                RefreshButton.IsEnabled = true;
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

        private void HealthChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _healthFilter = slice?.Key;
            HealthChart.SelectedSliceKey = _healthFilter;
            ApplyFilters();
        }

        private void TypeChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _typeSliceFilter = slice?.Key;
            TypeChart.SelectedSliceKey = _typeSliceFilter;
            ApplyFilters();
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyFilters(); }
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _healthFilter = null;
            _typeSliceFilter = null;
            HealthChart.SelectedSliceKey = null;
            TypeChart.SelectedSliceKey = null;
            TypeFilterCombo.SelectedIndex = 0;
            SearchBox.Text = string.Empty;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<DeploymentSummaryRow> GetPreColumnFilteredDeployments()
        {
            var comboType = (TypeFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
            var effectiveType = !string.IsNullOrWhiteSpace(_typeSliceFilter) ? _typeSliceFilter : comboType;
            return DeploymentStatusAnalyzer.Filter(_allDeployments, effectiveType, _healthFilter, SearchBox.Text);
        }

        private void ApplyFilters()
        {
            var comboType = (TypeFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
            var filtered = _columnFilterManager.ApplyFilters(GetPreColumnFilteredDeployments());
            DeploymentsGrid.ItemsSource = filtered;

            var colSummary = _columnFilterManager.GetActiveSummary();
            bool hasFilter = !string.IsNullOrWhiteSpace(_healthFilter) ||
                             !string.IsNullOrWhiteSpace(_typeSliceFilter) ||
                             (!string.IsNullOrWhiteSpace(comboType) && !string.Equals(comboType, "All", StringComparison.OrdinalIgnoreCase)) ||
                             !string.IsNullOrWhiteSpace(SearchBox.Text) ||
                             _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = hasFilter
                ? (string.IsNullOrWhiteSpace(colSummary)
                    ? $"Showing {filtered.Count} of {_allDeployments.Count} deployment(s) (double-click a row for asset details)"
                    : $"Filtered ({colSummary}): {filtered.Count} of {_allDeployments.Count} deployment(s)")
                : $"Showing all {filtered.Count} deployment(s) (double-click a row for asset details)";
        }

        private void DeploymentsGrid_DoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedDetail();
        private void InspectAssets_Click(object sender, RoutedEventArgs e) => OpenSelectedDetail();

        private void OpenSelectedDetail()
        {
            var row = DeploymentsGrid.SelectedItem as DeploymentSummaryRow;
            if (row == null) return;
            var dlg = new DeploymentDetailWindow(_smsClient, _smsServer, _siteCode, row, _settings);
            var owner = Window.GetWindow(this);
            if (owner != null) dlg.Owner = owner;
            dlg.Show();
        }

        private void DispatchCollectionAction(string actionKey)
        {
            var row = DeploymentsGrid.SelectedItem as DeploymentSummaryRow;
            if (row == null || string.IsNullOrWhiteSpace(row.CollectionId)) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = actionKey,
                CollectionId = row.CollectionId,
                CollectionName = row.CollectionName,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void TargetCollectionPolicy_Click(object sender, RoutedEventArgs e) => DispatchCollectionAction(ClientActionRegistry.MachinePolicyRetrievalAndEval);
        private void TargetCollectionAppEval_Click(object sender, RoutedEventArgs e) => DispatchCollectionAction(ClientActionRegistry.AppDeploymentEval);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new DeploymentStatusDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Deployment Status Monitor", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (DeploymentsGrid.ItemsSource as IEnumerable<DeploymentSummaryRow>)?.ToList() ?? _allDeployments;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "DeploymentStatus.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<DeploymentSummaryRow>("Software Name", r => r.SoftwareName),
                new CsvColumn<DeploymentSummaryRow>("Type", r => r.DeploymentTypeLabel),
                new CsvColumn<DeploymentSummaryRow>("Collection", r => r.CollectionName),
                new CsvColumn<DeploymentSummaryRow>("Collection ID", r => r.CollectionId),
                new CsvColumn<DeploymentSummaryRow>("Intent", r => r.IntentLabel),
                new CsvColumn<DeploymentSummaryRow>("Targeted", r => r.TargetedCount),
                new CsvColumn<DeploymentSummaryRow>("Success", r => r.SuccessCount),
                new CsvColumn<DeploymentSummaryRow>("In Progress", r => r.InProgressCount),
                new CsvColumn<DeploymentSummaryRow>("Errors", r => r.ErrorCount),
                new CsvColumn<DeploymentSummaryRow>("Requirements Not Met", r => r.RequirementsNotMetCount),
                new CsvColumn<DeploymentSummaryRow>("Unknown", r => r.UnknownCount),
                new CsvColumn<DeploymentSummaryRow>("Compliance %", r => r.CompliancePercent),
                new CsvColumn<DeploymentSummaryRow>("Deployment ID", r => r.DeploymentId)
            });
        }
    }
}
