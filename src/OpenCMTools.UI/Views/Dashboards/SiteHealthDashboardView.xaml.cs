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
    public partial class SiteHealthDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private SiteHealthSnapshot _snapshot = new SiteHealthSnapshot();
        private string? _componentStatusFilter;
        private string? _diskHealthFilter;
        private readonly DataGridColumnFilterManager<SiteComponentStatusRow> _componentsFilterManager;
        private readonly DataGridColumnFilterManager<SiteSystemHealthRow> _siteSystemsFilterManager;
        private readonly DataGridColumnFilterManager<SupSyncStatusRow> _supSyncFilterManager;

        public SiteHealthDashboardView(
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

            _componentsFilterManager = new DataGridColumnFilterManager<SiteComponentStatusRow>(
                ComponentsGrid,
                BuildComponentFilterDefinitions(),
                GetPreColumnFilteredComponents,
                ApplyFilters,
                _settings.Theme);

            _siteSystemsFilterManager = new DataGridColumnFilterManager<SiteSystemHealthRow>(
                SiteSystemsGrid,
                BuildSiteSystemFilterDefinitions(),
                GetPreColumnFilteredSiteSystems,
                ApplyFilters,
                _settings.Theme);

            _supSyncFilterManager = new DataGridColumnFilterManager<SupSyncStatusRow>(
                SupSyncGrid,
                BuildSupSyncFilterDefinitions(),
                GetPreColumnFilteredSupSyncs,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<SiteComponentStatusRow>> BuildComponentFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "SiteCode", HeaderText = "Site", TextSelector = c => c.SiteCode },
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "MachineName", HeaderText = "Server", TextSelector = c => c.MachineName },
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "ComponentName", HeaderText = "Component", TextSelector = c => c.ComponentName },
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "Status", HeaderText = "Status", TextSelector = c => c.Status },
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "State", HeaderText = "State", TextSelector = c => c.State },
                new ColumnFilterDefinition<SiteComponentStatusRow> { ColumnKey = "AvailabilityState", HeaderText = "Availability", TextSelector = c => c.AvailabilityState },
                new ColumnFilterDefinition<SiteComponentStatusRow>
                {
                    ColumnKey = "Errors",
                    HeaderText = "Errors",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = c => c.Errors.ToString(),
                    NumericSelector = c => c.Errors,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<SiteComponentStatusRow>
                {
                    ColumnKey = "Warnings",
                    HeaderText = "Warnings",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = c => c.Warnings.ToString(),
                    NumericSelector = c => c.Warnings,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<SiteComponentStatusRow>
                {
                    ColumnKey = "Infos",
                    HeaderText = "Infos",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = c => c.Infos.ToString(),
                    NumericSelector = c => c.Infos,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = ">= 1", Min = 1, Max = null },
                        new NumericRangePreset { Label = ">= 100", Min = 100, Max = null }
                    }
                }
            };

        private static IReadOnlyList<ColumnFilterDefinition<SiteSystemHealthRow>> BuildSiteSystemFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "SiteCode", HeaderText = "Site", TextSelector = s => s.SiteCode },
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "SiteSystem", HeaderText = "Site System", TextSelector = s => s.SiteSystem },
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "Role", HeaderText = "Role", TextSelector = s => s.Role },
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "StorageObject", HeaderText = "Storage Object", TextSelector = s => s.StorageObject },
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "Status", HeaderText = "Status", TextSelector = s => s.Status },
                new ColumnFilterDefinition<SiteSystemHealthRow> { ColumnKey = "DiskHealth", HeaderText = "Disk Health", TextSelector = s => s.DiskHealth },
                new ColumnFilterDefinition<SiteSystemHealthRow>
                {
                    ColumnKey = "PercentFree",
                    HeaderText = "% Free",
                    Kind = ColumnFilterKind.NumericRange,
                    AllowTextFilterOnNumeric = true,
                    TextFilterLabel = "Contains text (e.g. Auto-Grow, N/A)",
                    HardMin = 0,
                    HardMax = 100,
                    UnitSuffix = "%",
                    TextSelector = s => s.PercentFreeDisplay,
                    NumericSelector = s => s.PercentFree >= 0
                        ? (double?)s.PercentFree
                        : (s.PercentFree == -2 && s.TotalSpaceGb > 0
                            ? (double?)Math.Round((s.FreeSpaceGb * 100.0) / s.TotalSpaceGb, 1)
                            : null),
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 10%", Min = 0, Max = 10 },
                        new NumericRangePreset { Label = "< 20%", Min = 0, Max = 20 },
                        new NumericRangePreset { Label = "20-50%", Min = 20, Max = 50 },
                        new NumericRangePreset { Label = ">= 50%", Min = 50, Max = 100 }
                    }
                },
                new ColumnFilterDefinition<SiteSystemHealthRow>
                {
                    ColumnKey = "FreeSpaceGb",
                    HeaderText = "Free (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    UnitSuffix = " GB",
                    TextSelector = s => s.FreeSpaceGb.ToString("0.0"),
                    NumericSelector = s => s.TotalSpaceGb > 0 || s.FreeSpaceGb > 0 ? (double?)s.FreeSpaceGb : null,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 20 GB", Min = 0, Max = 20 },
                        new NumericRangePreset { Label = "< 100 GB", Min = 0, Max = 100 },
                        new NumericRangePreset { Label = ">= 100 GB", Min = 100, Max = null }
                    }
                },
                new ColumnFilterDefinition<SiteSystemHealthRow>
                {
                    ColumnKey = "TotalSpaceGb",
                    HeaderText = "Total (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    UnitSuffix = " GB",
                    TextSelector = s => s.TotalSpaceGb.ToString("0.0"),
                    NumericSelector = s => s.TotalSpaceGb > 0 ? (double?)s.TotalSpaceGb : null,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 100 GB", Min = 0, Max = 100 },
                        new NumericRangePreset { Label = "100-500 GB", Min = 100, Max = 500 },
                        new NumericRangePreset { Label = ">= 500 GB", Min = 500, Max = null }
                    }
                }
            };

        private static IReadOnlyList<ColumnFilterDefinition<SupSyncStatusRow>> BuildSupSyncFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "SiteCode", HeaderText = "Site", TextSelector = s => s.SiteCode },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "SyncServer", HeaderText = "WSUS / SUP Server", TextSelector = s => s.SyncServer },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "SyncState", HeaderText = "Last Sync State", TextSelector = s => s.SyncState },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "LastSyncTime", HeaderText = "Last Sync Time", TextSelector = s => s.LastSyncTime.HasValue ? s.LastSyncTime.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "LastSuccessfulSyncTime", HeaderText = "Last Successful Sync", TextSelector = s => s.LastSuccessfulSyncTime.HasValue ? s.LastSuccessfulSyncTime.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "LastSyncErrorCode", HeaderText = "Error Code", TextSelector = s => s.LastSyncErrorCode.ToString() },
                new ColumnFilterDefinition<SupSyncStatusRow> { ColumnKey = "StatusSummary", HeaderText = "Summary", TextSelector = s => s.StatusSummary }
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
                _snapshot = await _smsClient.GetSiteHealthSnapshotAsync(_smsServer, _siteCode);
                ComponentChart.SelectedSliceKey = _componentStatusFilter;
                DiskChart.SelectedSliceKey = _diskHealthFilter;
                ComponentChart.Slices = _snapshot.ComponentStatusSlices;
                DiskChart.Slices = _snapshot.DiskHealthSlices;

                foreach (var err in _snapshot.Errors) _errors.Add(err);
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

        private void ComponentChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _componentStatusFilter = slice?.Key;
            ComponentChart.SelectedSliceKey = _componentStatusFilter;
            if (!string.IsNullOrWhiteSpace(_componentStatusFilter)) HealthTabs.SelectedItem = ComponentsTab;
            ApplyFilters();
        }

        private void DiskChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _diskHealthFilter = slice?.Key;
            DiskChart.SelectedSliceKey = _diskHealthFilter;
            if (!string.IsNullOrWhiteSpace(_diskHealthFilter)) HealthTabs.SelectedItem = SiteSystemsTab;
            ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _componentStatusFilter = null;
            _diskHealthFilter = null;
            ComponentChart.SelectedSliceKey = null;
            DiskChart.SelectedSliceKey = null;
            SearchBox.Text = string.Empty;
            _componentsFilterManager.ClearAll();
            _siteSystemsFilterManager.ClearAll();
            _supSyncFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<SiteComponentStatusRow> GetPreColumnFilteredComponents()
        {
            var q = SearchBox.Text?.Trim();
            var comps = _snapshot.Components.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_componentStatusFilter))
                comps = comps.Where(c => string.Equals(c.Status, _componentStatusFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(q))
                comps = comps.Where(c =>
                    c.ComponentName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.MachineName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.Status.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            return comps;
        }

        private IEnumerable<SiteSystemHealthRow> GetPreColumnFilteredSiteSystems()
        {
            var q = SearchBox.Text?.Trim();
            var sys = _snapshot.SiteSystems.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_diskHealthFilter))
                sys = sys.Where(s => string.Equals(s.DiskHealth, _diskHealthFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(q))
                sys = sys.Where(s =>
                    s.SiteSystem.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.Role.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.StorageObject.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            return sys;
        }

        private IEnumerable<SupSyncStatusRow> GetPreColumnFilteredSupSyncs()
        {
            var q = SearchBox.Text?.Trim();
            var sup = _snapshot.SupSyncStatuses.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(q))
                sup = sup.Where(s =>
                    s.SyncServer.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.SyncState.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            return sup;
        }

        private void ApplyFilters()
        {
            var q = SearchBox.Text?.Trim();

            var compsList = _componentsFilterManager.ApplyFilters(GetPreColumnFilteredComponents());
            ComponentsGrid.ItemsSource = compsList;

            var sysList = _siteSystemsFilterManager.ApplyFilters(GetPreColumnFilteredSiteSystems());
            SiteSystemsGrid.ItemsSource = sysList;

            var supList = _supSyncFilterManager.ApplyFilters(GetPreColumnFilteredSupSyncs());
            SupSyncGrid.ItemsSource = supList;

            ComponentsTab.Header = compsList.Count == _snapshot.Components.Count
                ? $"Site Components ({_snapshot.Components.Count})"
                : $"Site Components ({compsList.Count}/{_snapshot.Components.Count})";
            SiteSystemsTab.Header = sysList.Count == _snapshot.SiteSystems.Count
                ? $"Site System Storage ({_snapshot.SiteSystems.Count})"
                : $"Site System Storage ({sysList.Count}/{_snapshot.SiteSystems.Count})";
            SupSyncTab.Header = supList.Count == _snapshot.SupSyncStatuses.Count
                ? $"WSUS / SUP Sync ({_snapshot.SupSyncStatuses.Count})"
                : $"WSUS / SUP Sync ({supList.Count}/{_snapshot.SupSyncStatuses.Count})";

            bool hasColFilter = _componentsFilterManager.HasActiveFilters || _siteSystemsFilterManager.HasActiveFilters || _supSyncFilterManager.HasActiveFilters;
            bool hasFilter = !string.IsNullOrWhiteSpace(_componentStatusFilter) || !string.IsNullOrWhiteSpace(_diskHealthFilter) || !string.IsNullOrWhiteSpace(q) || hasColFilter;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            int crit = _snapshot.Components.Count(c => c.Status == "Critical");
            int warn = _snapshot.Components.Count(c => c.Status == "Warning");
            var baseStatus = $"Components: {compsList.Count}/{_snapshot.Components.Count} (Critical: {crit}, Warning: {warn})  |  Storage Objects: {sysList.Count}/{_snapshot.SiteSystems.Count}";
            var colSummaries = new[]
            {
                _componentsFilterManager.GetActiveSummary(),
                _siteSystemsFilterManager.GetActiveSummary(),
                _supSyncFilterManager.GetActiveSummary()
            }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

            FilterStatusText.Text = colSummaries.Count > 0
                ? $"{baseStatus}  |  Column Filters: {string.Join(" ; ", colSummaries)}"
                : baseStatus;
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new SiteHealthDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("MECM Site and Infrastructure Health", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (HealthTabs.SelectedItem == ComponentsTab)
            {
                var rows = (ComponentsGrid.ItemsSource as IEnumerable<SiteComponentStatusRow>)?.ToList() ?? _snapshot.Components;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "SiteComponentsHealth.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<SiteComponentStatusRow>("Site", r => r.SiteCode),
                    new CsvColumn<SiteComponentStatusRow>("Server", r => r.MachineName),
                    new CsvColumn<SiteComponentStatusRow>("Component", r => r.ComponentName),
                    new CsvColumn<SiteComponentStatusRow>("Status", r => r.Status),
                    new CsvColumn<SiteComponentStatusRow>("State", r => r.State),
                    new CsvColumn<SiteComponentStatusRow>("Availability", r => r.AvailabilityState),
                    new CsvColumn<SiteComponentStatusRow>("Errors", r => r.Errors),
                    new CsvColumn<SiteComponentStatusRow>("Warnings", r => r.Warnings),
                    new CsvColumn<SiteComponentStatusRow>("Infos", r => r.Infos)
                });
            }
            else if (HealthTabs.SelectedItem == SiteSystemsTab)
            {
                var rows = (SiteSystemsGrid.ItemsSource as IEnumerable<SiteSystemHealthRow>)?.ToList() ?? _snapshot.SiteSystems;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "SiteSystemStorageHealth.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<SiteSystemHealthRow>("Site", r => r.SiteCode),
                    new CsvColumn<SiteSystemHealthRow>("Site System", r => r.SiteSystem),
                    new CsvColumn<SiteSystemHealthRow>("Role", r => r.Role),
                    new CsvColumn<SiteSystemHealthRow>("Storage Object", r => r.StorageObject),
                    new CsvColumn<SiteSystemHealthRow>("Status", r => r.Status),
                    new CsvColumn<SiteSystemHealthRow>("Disk Health", r => r.DiskHealth),
                    new CsvColumn<SiteSystemHealthRow>("Percent Free", r => r.PercentFreeDisplay),
                    new CsvColumn<SiteSystemHealthRow>("Free (GB)", r => r.FreeSpaceGb),
                    new CsvColumn<SiteSystemHealthRow>("Total (GB)", r => r.TotalSpaceGb)
                });
            }
            else
            {
                var rows = (SupSyncGrid.ItemsSource as IEnumerable<SupSyncStatusRow>)?.ToList() ?? _snapshot.SupSyncStatuses;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "SupSyncStatus.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<SupSyncStatusRow>("Site", r => r.SiteCode),
                    new CsvColumn<SupSyncStatusRow>("WSUS / SUP Server", r => r.SyncServer),
                    new CsvColumn<SupSyncStatusRow>("Sync State", r => r.SyncState),
                    new CsvColumn<SupSyncStatusRow>("Last Sync Time", r => r.LastSyncTime),
                    new CsvColumn<SupSyncStatusRow>("Last Successful Sync", r => r.LastSuccessfulSyncTime),
                    new CsvColumn<SupSyncStatusRow>("Error Code", r => r.LastSyncErrorCode),
                    new CsvColumn<SupSyncStatusRow>("Summary", r => r.StatusSummary)
                });
            }
        }
    }
}
