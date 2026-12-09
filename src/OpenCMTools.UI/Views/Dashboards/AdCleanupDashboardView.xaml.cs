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
    public partial class AdCleanupDashboardView : UserControl
    {
        private readonly IActiveDirectoryClient _adClient;
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<AdCleanupRow> _allRows = new List<AdCleanupRow>();
        private string? _activeBucketFilter;
        private readonly DataGridColumnFilterManager<AdCleanupRow> _columnFilterManager;

        public AdCleanupDashboardView(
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

            _columnFilterManager = new DataGridColumnFilterManager<AdCleanupRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetBucketFilteredRows,
                ApplyBucketFilter,
                _settings.Theme);

            Loaded += async (_, __) => await LoadSelectorsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<AdCleanupRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "Name", HeaderText = "Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdDistinguishedName", HeaderText = "AD Distinguished Name", TextSelector = r => r.AdDistinguishedName },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdPasswordLastSet", HeaderText = "AD Password Last Set", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.AdPasswordLastSet, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdOs", HeaderText = "AD OS", TextSelector = r => r.AdOs },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdOsVersion", HeaderText = "AD OS Version", TextSelector = r => r.AdOsVersion },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdCreated", HeaderText = "AD Created", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.AdCreated },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "AdLastLogonTimestamp", HeaderText = "AD Last Logon Timestamp", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.AdLastLogonTimestamp, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmOperatingSystem", HeaderText = "SCCM Operating System", TextSelector = r => r.SccmOperatingSystem },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmLastLogonUser", HeaderText = "SCCM Last Logon User", TextSelector = r => r.SccmLastLogonUser },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmLastLogonDomain", HeaderText = "SCCM Last Logon Domain", TextSelector = r => r.SccmLastLogonDomain },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmLastLogonTime", HeaderText = "SCCM Last Logon Time", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.SccmLastLogonTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmDomain", HeaderText = "SCCM Domain", TextSelector = r => r.SccmDomain },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmDistinguishedName", HeaderText = "SCCM Distinguished Name", TextSelector = r => r.SccmDistinguishedName },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmLastCheckInTime", HeaderText = "SCCM Last Check in Time", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.SccmLastCheckInTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<AdCleanupRow> { ColumnKey = "SccmClientInstalled", HeaderText = "SCCM Client Installed", TextSelector = r => r.SccmClientInstalled.HasValue ? r.SccmClientInstalled.Value.ToString() : string.Empty }
            };

        private async Task LoadSelectorsAsync()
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

            try
            {
                if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
                {
                    var cols = await _smsClient.GetDeviceCollectionsAsync(_smsServer, _siteCode);
                    CollectionDropdown.SetItems(cols.Select(c => new SelectableItem { Key = c.CollectionId, DisplayText = $"{c.Name} ({c.CollectionId})", Tag = c }));
                }
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = "ConfigMgr", Message = $"Failed to load Collections: {ex.Message}", Details = ex.ToString() });
            }
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            ScanButton.IsEnabled = false;
            FilterStatusText.Text = "Scanning AD & ConfigMgr...";
            _errors.Clear();
            _activeBucketFilter = null;
            PresencePieChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();

            try
            {
                IReadOnlyList<AdComputerRecord> adDevices = Array.Empty<AdComputerRecord>();
                IReadOnlyList<ConfigMgrDeviceRecord> cmDevices = Array.Empty<ConfigMgrDeviceRecord>();

                try
                {
                    adDevices = await _adClient.GetComputersInOusAsync(OuDropdown.GetSelectedKeys());
                }
                catch (Exception ex)
                {
                    _errors.Add(new DeviceErrorEntry { Source = "Active Directory", Message = ex.Message, Details = ex.ToString() });
                }

                try
                {
                    if (!string.IsNullOrWhiteSpace(_smsServer) && !string.IsNullOrWhiteSpace(_siteCode))
                    {
                        cmDevices = await _smsClient.GetCollectionDeviceRecordsAsync(_smsServer, _siteCode, CollectionDropdown.GetSelectedKeys());
                    }
                    else
                    {
                        _errors.Add(new DeviceErrorEntry { Source = "ConfigMgr", Message = "SMS Provider Server/Site Code not configured." });
                    }
                }
                catch (Exception ex)
                {
                    _errors.Add(new DeviceErrorEntry { Source = "ConfigMgr", Message = ex.Message, Details = ex.ToString() });
                }

                var result = AdCleanupReconciler.Reconcile(adDevices, cmDevices, _errors);
                _allRows = result.Rows;
                ApplyBucketFilter();
            }
            finally
            {
                ScanButton.IsEnabled = true;
            }
        }

        private void PresencePieChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _activeBucketFilter = slice?.Key;
            ApplyBucketFilter();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _activeBucketFilter = null;
            PresencePieChart.SelectedSliceKey = null;
            _columnFilterManager.ClearAll();
            ApplyBucketFilter();
        }

        private IEnumerable<AdCleanupRow> GetBucketFilteredRows() =>
            string.IsNullOrEmpty(_activeBucketFilter)
                ? _allRows
                : _allRows.Where(r => string.Equals(r.Bucket.ToString(), _activeBucketFilter, StringComparison.OrdinalIgnoreCase));

        private void ApplyBucketFilter()
        {
            var colFiltered = _columnFilterManager.ApplyFilters(_allRows);
            PresencePieChart.SelectedSliceKey = _activeBucketFilter;
            PresencePieChart.Slices = AdCleanupReconciler.BuildChartSlices(colFiltered);

            var filtered = string.IsNullOrEmpty(_activeBucketFilter)
                ? colFiltered
                : colFiltered.Where(r => string.Equals(r.Bucket.ToString(), _activeBucketFilter, StringComparison.OrdinalIgnoreCase)).ToList();

            ResultsGrid.ItemsSource = filtered;
            bool hasFilter = !string.IsNullOrEmpty(_activeBucketFilter) || _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFilter)
            {
                FilterStatusText.Text = $"Showing all {filtered.Count} device(s)";
            }
            else
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(_activeBucketFilter)) parts.Add(_activeBucketFilter!);
                var colSummary = _columnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(colSummary)) parts.Add(colSummary);
                FilterStatusText.Text = $"Filtered ({string.Join(" AND ", parts)}): {filtered.Count} of {_allRows.Count} device(s)";
            }
        }

        private IReadOnlyList<TargetDevice> GetSelectedTargets() =>
            ResultsGrid.SelectedItems.OfType<AdCleanupRow>().Select(r => new TargetDevice
            {
                Name = r.Name,
                ResourceId = r.SccmResourceId,
                SiteCode = _siteCode,
                SmsProviderServer = _smsServer
            }).ToList();

        private void DeleteFromAd_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetSelectedTargets();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.DeleteFromActiveDirectory,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void DeleteFromConfigMgr_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetSelectedTargets();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.DeleteFromConfigMgr,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void PingSelected_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetSelectedTargets();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.PingSystems,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void SystemInfoSelected_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetSelectedTargets();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.SystemInformation,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var host = new DashboardHostWindow("Active Directory Cleanup Tool",
                new AdCleanupDashboardView(_adClient, _smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true),
                _settings);
            host.Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = ResultsGrid.ItemsSource as IEnumerable<AdCleanupRow> ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = $"OpenCMTools_ADCleanup_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<AdCleanupRow>("Bucket", r => r.BucketLabel),
                new CsvColumn<AdCleanupRow>("Name", r => r.Name),
                new CsvColumn<AdCleanupRow>("AD Distinguished Name", r => r.AdDistinguishedName),
                new CsvColumn<AdCleanupRow>("AD Password Last Set", r => r.AdPasswordLastSet),
                new CsvColumn<AdCleanupRow>("AD OS", r => r.AdOs),
                new CsvColumn<AdCleanupRow>("AD OS Version", r => r.AdOsVersion),
                new CsvColumn<AdCleanupRow>("AD Created", r => r.AdCreated),
                new CsvColumn<AdCleanupRow>("AD Last Logon Timestamp", r => r.AdLastLogonTimestamp),
                new CsvColumn<AdCleanupRow>("SCCM Operating System", r => r.SccmOperatingSystem),
                new CsvColumn<AdCleanupRow>("SCCM Last Logon User", r => r.SccmLastLogonUser),
                new CsvColumn<AdCleanupRow>("SCCM Last Logon Domain", r => r.SccmLastLogonDomain),
                new CsvColumn<AdCleanupRow>("SCCM Last Logon Time", r => r.SccmLastLogonTime),
                new CsvColumn<AdCleanupRow>("SCCM Domain", r => r.SccmDomain),
                new CsvColumn<AdCleanupRow>("SCCM Distinguished Name", r => r.SccmDistinguishedName),
                new CsvColumn<AdCleanupRow>("SCCM Last Check in Time", r => r.SccmLastCheckInTime),
                new CsvColumn<AdCleanupRow>("SCCM Client Installed", r => r.SccmClientInstalled)
            });
        }
    }
}
