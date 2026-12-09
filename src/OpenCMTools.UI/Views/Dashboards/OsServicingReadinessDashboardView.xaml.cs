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
        private readonly DataGridColumnFilterManager<OsServicingReadinessRow> _columnFilterManager;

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
            _columnFilterManager = new DataGridColumnFilterManager<OsServicingReadinessRow>(
                ResultsGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredRows,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<OsServicingReadinessRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "Name", HeaderText = "Device Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "DisplayVersion", HeaderText = "Feature Version", TextSelector = r => r.DisplayVersion },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "OsBuild", HeaderText = "OS Build", TextSelector = r => r.OsBuild },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "ServicingStatusLabel", HeaderText = "Servicing Status", TextSelector = r => r.ServicingStatusLabel },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "EndOfServicingDate", HeaderText = "EOS Date", TextSelector = r => r.EndOfServicingDate.HasValue ? r.EndOfServicingDate.Value.ToString("yyyy-MM-dd") : string.Empty },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "LifecycleSource", HeaderText = "Lifecycle Source", TextSelector = r => r.LifecycleSource },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "UpgradeReadinessLabel", HeaderText = "Win11 Readiness", TextSelector = r => r.UpgradeReadinessLabel },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "TpmStatus", HeaderText = "TPM", TextSelector = r => r.TpmStatus },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "SecureBootStatus", HeaderText = "Secure Boot", TextSelector = r => r.SecureBootStatus },
                new ColumnFilterDefinition<OsServicingReadinessRow>
                {
                    ColumnKey = "TotalRamGb",
                    HeaderText = "RAM (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    UnitSuffix = " GB",
                    TextSelector = r => r.TotalRamGb.HasValue ? r.TotalRamGb.Value.ToString("0.0") : string.Empty,
                    NumericSelector = r => r.TotalRamGb,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 4 GB", Min = 0, Max = 4 },
                        new NumericRangePreset { Label = "4-8 GB", Min = 4, Max = 8 },
                        new NumericRangePreset { Label = "8-16 GB", Min = 8, Max = 16 },
                        new NumericRangePreset { Label = ">= 16 GB", Min = 16, Max = null }
                    }
                },
                new ColumnFilterDefinition<OsServicingReadinessRow>
                {
                    ColumnKey = "FreeDiskGb",
                    HeaderText = "Free C: (GB)",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    UnitSuffix = " GB",
                    TextSelector = r => r.FreeDiskGb.HasValue ? r.FreeDiskGb.Value.ToString("0.0") : string.Empty,
                    NumericSelector = r => r.FreeDiskGb,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 20 GB", Min = 0, Max = 20 },
                        new NumericRangePreset { Label = "< 64 GB", Min = 0, Max = 64 },
                        new NumericRangePreset { Label = ">= 64 GB", Min = 64, Max = null }
                    }
                },
                new ColumnFilterDefinition<OsServicingReadinessRow> { ColumnKey = "BlockerReasons", HeaderText = "Blockers / Notes", TextSelector = r => r.BlockerReasons }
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
            _readinessFilter = null;
            _servicingFilter = null;
            _versionFilter = null;
            _columnFilterManager.ClearAll();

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
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<OsServicingReadinessRow> GetPreColumnFilteredRows()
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

            return q;
        }

        private void ApplyFilters()
        {
            var filtered = _columnFilterManager.ApplyFilters(GetPreColumnFilteredRows());
            ResultsGrid.ItemsSource = filtered;

            var search = SearchBox.Text?.Trim();
            var colSummary = _columnFilterManager.GetActiveSummary();
            bool hasFilter = !string.IsNullOrWhiteSpace(_readinessFilter) || !string.IsNullOrWhiteSpace(_servicingFilter) ||
                             !string.IsNullOrWhiteSpace(_versionFilter) || !string.IsNullOrWhiteSpace(search) ||
                             _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = hasFilter
                ? (string.IsNullOrWhiteSpace(colSummary)
                    ? $"Showing {filtered.Count} of {_allRows.Count} device(s)"
                    : $"Filtered ({colSummary}): {filtered.Count} of {_allRows.Count} device(s)")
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
