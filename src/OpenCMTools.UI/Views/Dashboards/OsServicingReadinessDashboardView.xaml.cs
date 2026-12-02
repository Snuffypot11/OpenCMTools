using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCMTools.Core.Export;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Controls;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Dashboards
{
    public partial class OsServicingReadinessDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<OsServicingReadinessRow> _allRows = new List<OsServicingReadinessRow>();
        private string? _readinessFilter;
        private string? _servicingFilter;
        private string? _versionFilter;

        public OsServicingReadinessDashboardView(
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
            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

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
            _readinessFilter = null;
            _servicingFilter = null;
            _versionFilter = null;

            try
            {
                var selectedCols = CollectionDropdown.GetSelectedKeys();
                var result = await _smsClient.GetOsServicingReadinessAsync(_smsServer, _siteCode, selectedCols);
                _allRows = result.Rows;

                ReadinessChart.SelectedSliceKey = null;
                ServicingChart.SelectedSliceKey = null;
                VersionChart.SelectedSliceKey = null;
                ReadinessChart.Slices = result.ReadinessSlices;
                ServicingChart.Slices = result.ServicingSlices;
                VersionChart.Slices = result.VersionSlices;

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

        private void ReadinessChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _readinessFilter = slice?.Key;
            ReadinessChart.SelectedSliceKey = _readinessFilter;
            ApplyFilters();
        }

        private void ServicingChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _servicingFilter = slice?.Key;
            ServicingChart.SelectedSliceKey = _servicingFilter;
            ApplyFilters();
        }

        private void VersionChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _versionFilter = slice?.Key;
            VersionChart.SelectedSliceKey = _versionFilter;
            ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _readinessFilter = null;
            _servicingFilter = null;
            _versionFilter = null;
            SearchBox.Text = string.Empty;
            ReadinessChart.SelectedSliceKey = null;
            ServicingChart.SelectedSliceKey = null;
            VersionChart.SelectedSliceKey = null;
            ApplyFilters();
        }

        private void ApplyFilters()
        {
            IEnumerable<OsServicingReadinessRow> q = _allRows;

            if (!string.IsNullOrWhiteSpace(_readinessFilter))
                q = q.Where(r => string.Equals(r.UpgradeReadinessLabel, _readinessFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(_servicingFilter))
                q = q.Where(r => string.Equals(r.ServicingStatusLabel, _servicingFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(_versionFilter))
                q = q.Where(r => string.Equals(r.DisplayVersion, _versionFilter, StringComparison.OrdinalIgnoreCase));

            var search = SearchBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(search))
            {
                q = q.Where(r =>
                    r.Name.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.DisplayVersion.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.OsBuild.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.BlockerReasons.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var filtered = q.ToList();
            ResultsGrid.ItemsSource = filtered;

            bool hasFilter = !string.IsNullOrWhiteSpace(_readinessFilter) || !string.IsNullOrWhiteSpace(_servicingFilter) ||
                             !string.IsNullOrWhiteSpace(_versionFilter) || !string.IsNullOrWhiteSpace(search);
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = hasFilter
                ? $"Showing {filtered.Count} of {_allRows.Count} device(s)"
                : $"Showing all {filtered.Count} device(s)";
        }

        private TargetDevice[] ToTargets(IEnumerable<OsServicingReadinessRow> rows) =>
            rows.Select(r => new TargetDevice
            {
                Name = r.Name,
                ResourceId = r.ResourceId,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            }).ToArray();

        private void DispatchSelected(string actionKey)
        {
            var targets = ToTargets(ResultsGrid.SelectedItems.OfType<OsServicingReadinessRow>());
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
            var rows = (ResultsGrid.ItemsSource as IEnumerable<OsServicingReadinessRow>)?.ToList() ?? _allRows;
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
        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.SystemInformation);
        private void RemoteSecurity_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RemoteWindowsSecurity);
        private void HardwareInventory_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.HardwareInventory);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new OsServicingReadinessDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Windows 11 Readiness and OS Servicing", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ResultsGrid.ItemsSource as IEnumerable<OsServicingReadinessRow>)?.ToList() ?? _allRows;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "Windows11ReadinessAndServicing.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<OsServicingReadinessRow>("Device Name", r => r.Name),
                new CsvColumn<OsServicingReadinessRow>("Operating System", r => r.OperatingSystem),
                new CsvColumn<OsServicingReadinessRow>("Feature Version", r => r.DisplayVersion),
                new CsvColumn<OsServicingReadinessRow>("OS Build", r => r.OsBuild),
                new CsvColumn<OsServicingReadinessRow>("Servicing Status", r => r.ServicingStatusLabel),
                new CsvColumn<OsServicingReadinessRow>("End of Servicing Date", r => r.EndOfServicingDate),
                new CsvColumn<OsServicingReadinessRow>("Lifecycle Source", r => r.LifecycleSource),
                new CsvColumn<OsServicingReadinessRow>("Win11 Readiness", r => r.UpgradeReadinessLabel),
                new CsvColumn<OsServicingReadinessRow>("TPM", r => r.TpmStatus),
                new CsvColumn<OsServicingReadinessRow>("Secure Boot", r => r.SecureBootStatus),
                new CsvColumn<OsServicingReadinessRow>("RAM (GB)", r => r.TotalRamGb),
                new CsvColumn<OsServicingReadinessRow>("Free C: (GB)", r => r.FreeDiskGb),
                new CsvColumn<OsServicingReadinessRow>("UpgExU", r => r.UpgExU),
                new CsvColumn<OsServicingReadinessRow>("RedReason", r => r.RedReason),
                new CsvColumn<OsServicingReadinessRow>("Blockers", r => r.BlockerReasons)
            });
        }
    }
}
