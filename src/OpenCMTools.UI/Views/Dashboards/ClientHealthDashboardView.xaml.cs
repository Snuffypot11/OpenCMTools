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
    public partial class ClientHealthDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<ClientHealthRow> _allRows = new List<ClientHealthRow>();
        private string? _healthFilter;
        private string? _checkFilter;
        private string? _versionFilter;
        private readonly DataGridColumnFilterManager<ClientHealthRow> _columnFilterManager;

        public ClientHealthDashboardView(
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
            _columnFilterManager = new DataGridColumnFilterManager<ClientHealthRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredRows,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<ClientHealthRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "Name", HeaderText = "Device Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "HealthStatus", HeaderText = "Health Status", TextSelector = r => r.HealthStatus },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "ClientCheckResult", HeaderText = "Client Check", TextSelector = r => r.ClientCheckResult },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "ClientVersion", HeaderText = "Client Version", TextSelector = r => r.ClientVersion },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "VersionStatus", HeaderText = "Version Status", TextSelector = r => r.VersionStatus },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "PendingRebootState", HeaderText = "Pending Reboot", TextSelector = r => r.PendingRebootState },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "LastPolicyRequest", HeaderText = "Last Policy Request", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastPolicyRequest, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "LastHardwareScan", HeaderText = "Last HW Scan", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastHardwareScan, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "LastActiveTime", HeaderText = "Last Active", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastActiveTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<ClientHealthRow> { ColumnKey = "HealthIssues", HeaderText = "Issues", TextSelector = r => r.HealthIssues }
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

            int staleDays = 14;
            if (int.TryParse(StaleDaysBox.Text?.Trim(), out var parsed) && parsed >= 1 && parsed <= 365)
            {
                staleDays = parsed;
            }
            else
            {
                StaleDaysBox.Text = "14";
            }

            ScanButton.IsEnabled = false;
            ScanButton.Content = "Scanning...";
            _errors.Clear();
            _healthFilter = null;
            _checkFilter = null;
            _versionFilter = null;
            _columnFilterManager.ClearAll();

            try
            {
                var selectedCols = CollectionDropdown.GetSelectedKeys();
                var result = await _smsClient.GetClientHealthAsync(_smsServer, _siteCode, selectedCols, staleDays);
                _allRows = result.Rows;

                SiteVersionBadge.Text = string.IsNullOrWhiteSpace(result.SiteClientVersion)
                    ? string.Empty
                    : $"Site Client Version: {result.SiteClientVersion}";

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

        private void HealthChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _healthFilter = slice?.Key;
            ApplyFilters();
        }

        private void CheckChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _checkFilter = slice?.Key;
            ApplyFilters();
        }

        private void VersionChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _versionFilter = slice?.Key;
            ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _healthFilter = null;
            _checkFilter = null;
            _versionFilter = null;
            SearchBox.Text = string.Empty;
            HealthChart.SelectedSliceKey = null;
            CheckChart.SelectedSliceKey = null;
            VersionChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<ClientHealthRow> ApplySearchFilter(IEnumerable<ClientHealthRow> rows)
        {
            var search = SearchBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(search)) return rows;

            return rows.Where(r =>
                r.Name.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.HealthIssues.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ClientVersion.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private IEnumerable<ClientHealthRow> ApplyPieFilters(
            IEnumerable<ClientHealthRow> rows,
            bool includeHealth,
            bool includeCheck,
            bool includeVersion)
        {
            var q = rows;
            if (includeHealth && !string.IsNullOrWhiteSpace(_healthFilter))
                q = q.Where(r => string.Equals(r.HealthStatus, _healthFilter, StringComparison.OrdinalIgnoreCase));
            if (includeCheck && !string.IsNullOrWhiteSpace(_checkFilter))
                q = q.Where(r => string.Equals(r.ClientCheckResult, _checkFilter, StringComparison.OrdinalIgnoreCase));
            if (includeVersion && !string.IsNullOrWhiteSpace(_versionFilter))
                q = q.Where(r => string.Equals(r.VersionStatus, _versionFilter, StringComparison.OrdinalIgnoreCase));
            return q;
        }

        private IEnumerable<ClientHealthRow> GetPreColumnFilteredRows() =>
            ApplyPieFilters(ApplySearchFilter(_allRows), includeHealth: true, includeCheck: true, includeVersion: true);

        private void ApplyFilters()
        {
            var searchAndCol = _columnFilterManager.ApplyFilters(ApplySearchFilter(_allRows));

            HealthChart.SelectedSliceKey = _healthFilter;
            HealthChart.Slices = ClientHealthAnalyzer.BuildHealthStatusSlices(
                ApplyPieFilters(searchAndCol, includeHealth: false, includeCheck: true, includeVersion: true));

            CheckChart.SelectedSliceKey = _checkFilter;
            CheckChart.Slices = ClientHealthAnalyzer.BuildClientCheckSlices(
                ApplyPieFilters(searchAndCol, includeHealth: true, includeCheck: false, includeVersion: true));

            VersionChart.SelectedSliceKey = _versionFilter;
            VersionChart.Slices = ClientHealthAnalyzer.BuildVersionCurrencySlices(
                ApplyPieFilters(searchAndCol, includeHealth: true, includeCheck: true, includeVersion: false));

            var filtered = ApplyPieFilters(searchAndCol, includeHealth: true, includeCheck: true, includeVersion: true).ToList();
            ResultsGrid.ItemsSource = filtered;

            var search = SearchBox.Text?.Trim();
            var colSummary = _columnFilterManager.GetActiveSummary();
            bool hasFilter = !string.IsNullOrWhiteSpace(_healthFilter) || !string.IsNullOrWhiteSpace(_checkFilter) ||
                             !string.IsNullOrWhiteSpace(_versionFilter) || !string.IsNullOrWhiteSpace(search) ||
                             _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFilter)
            {
                FilterStatusText.Text = $"Showing all {filtered.Count} device(s)";
            }
            else
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(_healthFilter)) parts.Add($"Health={_healthFilter}");
                if (!string.IsNullOrWhiteSpace(_checkFilter)) parts.Add($"Check={_checkFilter}");
                if (!string.IsNullOrWhiteSpace(_versionFilter)) parts.Add($"Version={_versionFilter}");
                if (!string.IsNullOrWhiteSpace(search)) parts.Add($"Search=\"{search}\"");
                if (!string.IsNullOrWhiteSpace(colSummary)) parts.Add(colSummary);
                FilterStatusText.Text = $"Filtered ({string.Join(" AND ", parts)}): {filtered.Count} of {_allRows.Count} device(s)";
            }
        }

        private TargetDevice[] GetSelectedDevices() =>
            ResultsGrid.SelectedItems.OfType<ClientHealthRow>()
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
                Devices = targets,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void ClientInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ClientInformation);
        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);
        private void RunClientCheck_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RunClientCheck);
        private void RestartCcmExec_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RestartSmsAgentHost);
        private void HardwareInventory_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.HardwareInventory);
        private void RepairClient_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RepairClient);
        private void ScheduleRestart_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ScheduleRestartOrShutdown);
        private void AddToCollection_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.AddDevicesToCollection);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new ClientHealthDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Client Health and Activity", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<ClientHealthRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "ClientHealthAudit.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<ClientHealthRow>("Device Name", r => r.Name),
                new CsvColumn<ClientHealthRow>("Domain", r => r.Domain),
                new CsvColumn<ClientHealthRow>("Site Code", r => r.SiteCode),
                new CsvColumn<ClientHealthRow>("Health Status", r => r.HealthStatus),
                new CsvColumn<ClientHealthRow>("Client Check", r => r.ClientCheckResult),
                new CsvColumn<ClientHealthRow>("Client Version", r => r.ClientVersion),
                new CsvColumn<ClientHealthRow>("Site Client Version", r => r.SiteClientVersion),
                new CsvColumn<ClientHealthRow>("Version Status", r => r.VersionStatus),
                new CsvColumn<ClientHealthRow>("Pending Reboot", r => r.PendingRebootState),
                new CsvColumn<ClientHealthRow>("Last Policy Request", r => r.LastPolicyRequest),
                new CsvColumn<ClientHealthRow>("Last Hardware Scan", r => r.LastHardwareScan),
                new CsvColumn<ClientHealthRow>("Last Software Scan", r => r.LastSoftwareScan),
                new CsvColumn<ClientHealthRow>("Last Active", r => r.LastActiveTime),
                new CsvColumn<ClientHealthRow>("Issues", r => r.HealthIssues)
            });
        }
    }
}
