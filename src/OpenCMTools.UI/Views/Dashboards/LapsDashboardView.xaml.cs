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
    public partial class LapsDashboardView : UserControl
    {
        private readonly IActiveDirectoryClient _adClient;
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<LapsDashboardRow> _allRows = new List<LapsDashboardRow>();
        private string? _passwordFilter;
        private string? _clientStateFilter;
        private readonly DataGridColumnFilterManager<LapsDashboardRow> _columnFilterManager;

        public LapsDashboardView(
            IActiveDirectoryClient adClient,
            ISmsProviderClient smsClient,
            string smsServer,
            string siteCode,
            OpenCMToolsSettings settings,
            bool isPoppedOut = false)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();
            _adClient = adClient;
            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _settings = settings;

            ErrorDrawer.Errors = _errors;
            if (isPoppedOut) PopOutButton.Visibility = Visibility.Collapsed;

            OuDropdown.PlaceholderText = "Select Organizational Unit(s) (blank = entire domain)";
            _columnFilterManager = new DataGridColumnFilterManager<LapsDashboardRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetChartFilteredRows,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadOusAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<LapsDashboardRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "Name", HeaderText = "Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "DistinguishedName", HeaderText = "Distinguished Name", TextSelector = r => r.DistinguishedName },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "PasswordLastSet", HeaderText = "Password Last Set", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.PasswordLastSet, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "Os", HeaderText = "OS", TextSelector = r => r.Os },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "OsVersion", HeaderText = "OS Version", TextSelector = r => r.OsVersion },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "LapsPasswordExpiration", HeaderText = "LAPS Password Expiration", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LapsPasswordExpiration, DatePresets = ColumnFilterPresets.LapsExpiration() },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "ClientInstallStateLabel", HeaderText = "Laps Client Install State", TextSelector = r => r.ClientInstallStateLabel },
                new ColumnFilterDefinition<LapsDashboardRow> { ColumnKey = "Created", HeaderText = "Created", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.Created }
            };

        private async Task LoadOusAsync()
        {
            try
            {
                var ous = await _adClient.GetOrganizationalUnitsAsync();
                OuDropdown.SetItems(ous.Select(o => new SelectableItem { Key = o.DistinguishedName, DisplayText = o.CanonicalPath, Tag = o }));
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "Active Directory", Message = $"Failed to load OUs: {ex.Message}", Details = ex.ToString() });
            }
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            ScanButton.IsEnabled = false;
            FilterStatusText.Text = "Scanning LAPS compliance...";
            _errors.Clear();
            _passwordFilter = null;
            _clientStateFilter = null;
            PasswordChart.SelectedSliceKey = null;
            ClientStateChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();

            try
            {
                var adComputers = await _adClient.GetComputersInOusAsync(OuDropdown.GetSelectedKeys());
                IReadOnlyList<ConfigMgrDeviceRecord> cmDevices = Array.Empty<ConfigMgrDeviceRecord>();
                if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
                {
                    try
                    {
                        cmDevices = await _smsClient.GetCollectionDeviceRecordsAsync(_smsServer, _siteCode, Array.Empty<string>());
                    }
                    catch (Exception ex)
                    {
                        _errors.Add(new DeviceErrorEntry { Source = "ConfigMgr", Message = ex.Message, Details = ex.ToString() });
                    }
                }

                var result = LapsComplianceAnalyzer.Analyze(adComputers, cmDevices, _errors);
                _allRows = result.Rows;
                ApplyFilters();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "LAPS Scan", Message = ex.Message, Details = ex.ToString() });
            }
            finally
            {
                ScanButton.IsEnabled = true;
            }
        }

        private void PasswordChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _passwordFilter = slice?.Key;
            ApplyFilters();
        }

        private void ClientStateChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _clientStateFilter = slice?.Key;
            ApplyFilters();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _passwordFilter = null;
            _clientStateFilter = null;
            PasswordChart.SelectedSliceKey = null;
            ClientStateChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<LapsDashboardRow> FilterByPassword(IEnumerable<LapsDashboardRow> rows)
        {
            if (_passwordFilter == "WithPassword") return rows.Where(r => r.HasLapsPassword);
            if (_passwordFilter == "WithoutPassword") return rows.Where(r => !r.HasLapsPassword);
            return rows;
        }

        private IEnumerable<LapsDashboardRow> FilterByClientState(IEnumerable<LapsDashboardRow> rows) =>
            string.IsNullOrEmpty(_clientStateFilter)
                ? rows
                : rows.Where(r => string.Equals(r.ClientInstallState.ToString(), _clientStateFilter, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<LapsDashboardRow> GetChartFilteredRows() =>
            FilterByClientState(FilterByPassword(_allRows));

        private void ApplyFilters()
        {
            var colFiltered = _columnFilterManager.ApplyFilters(_allRows);
            PasswordChart.SelectedSliceKey = _passwordFilter;
            PasswordChart.Slices = LapsComplianceAnalyzer.BuildPasswordSlices(FilterByClientState(colFiltered));
            ClientStateChart.SelectedSliceKey = _clientStateFilter;
            ClientStateChart.Slices = LapsComplianceAnalyzer.BuildClientInstallStateSlices(FilterByPassword(colFiltered));

            var list = FilterByClientState(FilterByPassword(colFiltered)).ToList();
            ResultsGrid.ItemsSource = list;

            bool hasFilter = !string.IsNullOrEmpty(_passwordFilter) || !string.IsNullOrEmpty(_clientStateFilter) || _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFilter)
            {
                FilterStatusText.Text = $"Showing all {list.Count} computer(s)";
            }
            else
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(_passwordFilter)) parts.Add(_passwordFilter!);
                if (!string.IsNullOrEmpty(_clientStateFilter)) parts.Add(_clientStateFilter!);
                var colSummary = _columnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(colSummary)) parts.Add(colSummary);
                FilterStatusText.Text = $"Filtered ({string.Join(" AND ", parts)}): {list.Count} of {_allRows.Count} computer(s)";
            }
        }

        private void ViewLapsPassword_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResultsGrid.SelectedItems.OfType<LapsDashboardRow>()
                .Select(r => new TargetDevice { Name = r.Name, SiteCode = _siteCode, SmsProviderServer = _smsServer })
                .ToArray();
            if (targets.Length == 0) return;

            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.ViewLapsPassword,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets
            });
        }

        private void SystemInfo_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResultsGrid.SelectedItems.OfType<LapsDashboardRow>()
                .Select(r => new TargetDevice { Name = r.Name, SiteCode = _siteCode, SmsProviderServer = _smsServer })
                .ToArray();
            if (targets.Length == 0) return;

            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.SystemInformation,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets
            });
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var host = new DashboardHostWindow("LAPS Dashboard",
                new LapsDashboardView(_adClient, _smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true),
                _settings);
            host.Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = ResultsGrid.ItemsSource as IEnumerable<LapsDashboardRow> ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = $"OpenCMTools_LAPS_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<LapsDashboardRow>("Name", r => r.Name),
                new CsvColumn<LapsDashboardRow>("Distinguished Name", r => r.DistinguishedName),
                new CsvColumn<LapsDashboardRow>("Password Last Set", r => r.PasswordLastSet),
                new CsvColumn<LapsDashboardRow>("OS", r => r.Os),
                new CsvColumn<LapsDashboardRow>("OS Version", r => r.OsVersion),
                new CsvColumn<LapsDashboardRow>("LAPS Password Expiration", r => r.LapsPasswordExpiration),
                new CsvColumn<LapsDashboardRow>("Laps Client Install State", r => r.ClientInstallStateLabel),
                new CsvColumn<LapsDashboardRow>("Created", r => r.Created)
            });
        }
    }
}
