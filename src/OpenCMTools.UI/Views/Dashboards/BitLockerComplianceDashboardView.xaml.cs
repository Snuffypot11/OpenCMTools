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
    public partial class BitLockerComplianceDashboardView : UserControl
    {
        private readonly IActiveDirectoryClient _adClient;
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<BitLockerComplianceRow> _allRows = new List<BitLockerComplianceRow>();
        private string? _selectedKeyBucket;
        private string? _selectedCompliance;
        private readonly DataGridColumnFilterManager<BitLockerComplianceRow> _columnFilterManager;

        public BitLockerComplianceDashboardView(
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
            CollectionDropdown.PlaceholderText = "Select ConfigMgr Collection(s) (blank = all devices)";

            _columnFilterManager = new DataGridColumnFilterManager<BitLockerComplianceRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetChartFilteredRows,
                ApplyFilter,
                _settings.Theme);

            Loaded += async (_, __) => await LoadSelectorsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<BitLockerComplianceRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "Name", HeaderText = "Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "KeyStorage", HeaderText = "Key Storage", TextSelector = r => r.KeyStorage },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "UnifiedCompliance", HeaderText = "Unified Compliance", TextSelector = r => r.UnifiedCompliance },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "CmBitLockerCompliance", HeaderText = "CM BitLocker Compliance", TextSelector = r => r.CmBitLockerCompliance },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "EncryptionMethod", HeaderText = "Encryption Method", TextSelector = r => r.EncryptionMethod },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "ProtectionStatus", HeaderText = "Protection Status", TextSelector = r => r.ProtectionStatus },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "DistinguishedName", HeaderText = "Distinguished Name", TextSelector = r => r.DistinguishedName },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "PasswordLastSet", HeaderText = "Password Last Set", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.PasswordLastSet, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "OperatingSystem", HeaderText = "OS", TextSelector = r => r.OperatingSystem },
                new ColumnFilterDefinition<BitLockerComplianceRow> { ColumnKey = "OperatingSystemVersion", HeaderText = "OS Version", TextSelector = r => r.OperatingSystemVersion }
            };

        private async Task LoadSelectorsAsync()
        {
            try
            {
                var ous = await _adClient.GetOrganizationalUnitsAsync();
                OuDropdown.SetItems(ous.Select(o => new SelectableItem { Key = o.DistinguishedName, DisplayText = o.CanonicalPath }));
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "Active Directory (OUs)", Message = ex.Message });
            }

            if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
            {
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
        }

        private void SearchMode_Changed(object sender, RoutedEventArgs e)
        {
            if (OuDropdown == null || CollectionDropdown == null) return;
            bool byOu = SearchByOuRadio.IsChecked == true;
            OuDropdown.IsEnabled = byOu;
            CollectionDropdown.IsEnabled = !byOu;
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            ScanButton.IsEnabled = false;
            ScanButton.Content = "Scanning...";
            _errors.Clear();
            _selectedKeyBucket = null;
            _selectedCompliance = null;
            KeyStorageChart.SelectedSliceKey = null;
            ComplianceChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();

            bool byCollection = SearchByCollectionRadio.IsChecked == true;
            var selectedOus = byCollection ? Array.Empty<string>() : OuDropdown.GetSelectedKeys();
            var selectedCols = byCollection ? CollectionDropdown.GetSelectedKeys() : Array.Empty<string>();

            IReadOnlyList<AdComputerRecord> adComputers = Array.Empty<AdComputerRecord>();
            HashSet<string> adKeyHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<ConfigMgrBitLockerRecord> cmRecords = Array.Empty<ConfigMgrBitLockerRecord>();

            try
            {
                adComputers = await _adClient.GetComputersInOusAsync(selectedOus);
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "Active Directory (Computers)", Message = ex.Message });
            }

            try
            {
                adKeyHosts = await _adClient.GetComputersWithBitLockerKeysAsync(selectedOus);
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "Active Directory (BitLocker Keys)", Message = ex.Message });
            }

            if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
            {
                try
                {
                    cmRecords = await _smsClient.GetBitLockerComplianceRecordsAsync(_smsServer, _siteCode, selectedCols);
                }
                catch (Exception ex)
                {
                    _errors.Add(new DeviceErrorEntry { Source = _smsServer, Message = ex.Message });
                }
            }
            else if (byCollection)
            {
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured." });
            }

            var result = BitLockerComplianceAnalyzer.Analyze(adComputers, adKeyHosts, cmRecords, primarySourceIsCollection: byCollection);
            _allRows = result.Rows;
            ApplyFilter();

            ScanButton.Content = "Scan";
            ScanButton.IsEnabled = true;
        }

        private void KeyStorageChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _selectedKeyBucket = slice?.Key;
            ApplyFilter();
        }

        private void ComplianceChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _selectedCompliance = slice?.Key;
            ApplyFilter();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _selectedKeyBucket = null;
            _selectedCompliance = null;
            KeyStorageChart.SelectedSliceKey = null;
            ComplianceChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();
            ApplyFilter();
        }

        private IEnumerable<BitLockerComplianceRow> FilterByKeyBucket(IEnumerable<BitLockerComplianceRow> rows) =>
            string.IsNullOrWhiteSpace(_selectedKeyBucket)
                ? rows
                : rows.Where(r => string.Equals(r.KeyStorageBucket.ToString(), _selectedKeyBucket, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<BitLockerComplianceRow> FilterByCompliance(IEnumerable<BitLockerComplianceRow> rows) =>
            string.IsNullOrWhiteSpace(_selectedCompliance)
                ? rows
                : rows.Where(r => string.Equals(r.UnifiedComplianceState.ToString(), _selectedCompliance, StringComparison.OrdinalIgnoreCase));

        private IEnumerable<BitLockerComplianceRow> GetChartFilteredRows() =>
            FilterByCompliance(FilterByKeyBucket(_allRows));

        private void ApplyFilter()
        {
            var colFiltered = _columnFilterManager.ApplyFilters(_allRows);
            KeyStorageChart.SelectedSliceKey = _selectedKeyBucket;
            KeyStorageChart.Slices = BitLockerComplianceAnalyzer.BuildKeyStorageSlices(FilterByCompliance(colFiltered));
            ComplianceChart.SelectedSliceKey = _selectedCompliance;
            ComplianceChart.Slices = BitLockerComplianceAnalyzer.BuildUnifiedComplianceSlices(FilterByKeyBucket(colFiltered));

            var list = FilterByCompliance(FilterByKeyBucket(colFiltered)).ToList();
            ResultsGrid.ItemsSource = list;

            var activeFilters = new List<string>();
            if (!string.IsNullOrWhiteSpace(_selectedKeyBucket)) activeFilters.Add($"Storage={_selectedKeyBucket}");
            if (!string.IsNullOrWhiteSpace(_selectedCompliance)) activeFilters.Add($"Compliance={_selectedCompliance}");
            var colSummary = _columnFilterManager.GetActiveSummary();
            if (!string.IsNullOrWhiteSpace(colSummary)) activeFilters.Add(colSummary);

            ClearFiltersButton.Visibility = activeFilters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = activeFilters.Count == 0
                ? $"Showing all {list.Count} device(s)"
                : $"Filtered ({string.Join(" AND ", activeFilters)}): {list.Count} of {_allRows.Count} device(s)";
        }

        private TargetDevice[] GetSelectedDevices() =>
            ResultsGrid.SelectedItems.OfType<BitLockerComplianceRow>()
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

        private void ViewBitLockerKey_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ViewBitLockerRecoveryKey);
        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);
        private void ClientInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.ClientInformation);
        private void MachinePolicy_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.MachinePolicyRetrievalAndEval);
        private void PingSystems_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.PingSystems);

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<BitLockerComplianceRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = $"OpenCMTools_BitLockerCompliance_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
            if (dlg.ShowDialog() == true)
            {
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<BitLockerComplianceRow>("Name", r => r.Name),
                    new CsvColumn<BitLockerComplianceRow>("Key Storage", r => r.KeyStorage),
                    new CsvColumn<BitLockerComplianceRow>("Unified Compliance", r => r.UnifiedCompliance),
                    new CsvColumn<BitLockerComplianceRow>("CM BitLocker Compliance", r => r.CmBitLockerCompliance),
                    new CsvColumn<BitLockerComplianceRow>("Encryption Method", r => r.EncryptionMethod),
                    new CsvColumn<BitLockerComplianceRow>("Protection Status", r => r.ProtectionStatus),
                    new CsvColumn<BitLockerComplianceRow>("Distinguished Name", r => r.DistinguishedName),
                    new CsvColumn<BitLockerComplianceRow>("Password Last Set", r => r.PasswordLastSet),
                    new CsvColumn<BitLockerComplianceRow>("OS", r => r.OperatingSystem),
                    new CsvColumn<BitLockerComplianceRow>("OS Version", r => r.OperatingSystemVersion)
                });
            }
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new BitLockerComplianceDashboardView(_adClient, _smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("BitLocker Compliance", popped, _settings).Show();
        }
    }
}
