using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCMTools.Connectors.ActiveDirectory;
using OpenCMTools.Connectors.Services;
using OpenCMTools.Connectors.Wmi;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Export;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Controls;
using OpenCMTools.UI.Themes;
using OpenCMTools.UI.Views.Tools;

namespace OpenCMTools.UI.Views.Dashboards
{
    public partial class DefenderDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<DefenderDeviceStatusRow> _allDevices = new List<DefenderDeviceStatusRow>();
        private List<DefenderThreatEventRow> _allThreats = new List<DefenderThreatEventRow>();
        private List<DefenderAuditDimension> _selectedDimensions = new List<DefenderAuditDimension>
        {
            DefenderAuditDimension.ProtectionHealth,
            DefenderAuditDimension.SignatureCurrency,
            DefenderAuditDimension.MdeOnboarding,
            DefenderAuditDimension.ThreatStatus
        };
        private readonly Dictionary<DefenderAuditDimension, string> _activeFilters = new Dictionary<DefenderAuditDimension, string>();
        private readonly Dictionary<DefenderAuditDimension, InteractivePieChart> _chartControls = new Dictionary<DefenderAuditDimension, InteractivePieChart>();
        private readonly DataGridColumnFilterManager<DefenderDeviceStatusRow> _deviceColumnFilterManager;
        private readonly DataGridColumnFilterManager<DefenderThreatEventRow> _threatColumnFilterManager;

        private string _lastDeviceSummary = "Showing 0 device(s)";
        private string _lastThreatSummary = "Showing 0 threat detection(s)";

        public DefenderDashboardView(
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

            _deviceColumnFilterManager = new DataGridColumnFilterManager<DefenderDeviceStatusRow>(
                DevicesGrid,
                BuildDeviceColumnFilterDefinitions(),
                () => DefenderHealthAnalyzer.ApplyFilters(ApplyDeviceSearchFilter(_allDevices), _activeFilters),
                RefreshAll,
                _settings.Theme);

            _threatColumnFilterManager = new DataGridColumnFilterManager<DefenderThreatEventRow>(
                ThreatsGrid,
                BuildThreatColumnFilterDefinitions(),
                () => GetScopedThreatsForColumnFilter(),
                RefreshAll,
                _settings.Theme);

            RebuildChartStrip();

            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<DefenderDeviceStatusRow>> BuildDeviceColumnFilterDefinitions()
        {
            var sigAgePresets = new List<NumericRangePreset>
            {
                new NumericRangePreset { Label = "<= 1 Day", Min = 0, Max = 1 },
                new NumericRangePreset { Label = "> 1-3 Days", Min = 1, MinExclusive = true, Max = 3 },
                new NumericRangePreset { Label = "> 3-7 Days", Min = 3, MinExclusive = true, Max = 7 },
                new NumericRangePreset { Label = "> 7 Days", Min = 7, MinExclusive = true }
            };

            return new[]
            {
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "Name", HeaderText = "Device Name", TextSelector = r => r.Name },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "ProtectionHealth", HeaderText = "Protection Health", TextSelector = r => r.ProtectionHealth },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "MdeOnboardingStatus", HeaderText = "MDE Onboarding", TextSelector = r => r.MdeOnboardingStatus },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "RealTimeProtection", HeaderText = "Real-Time Protection", TextSelector = r => r.RealTimeProtection },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "AntivirusEnabledLabel", HeaderText = "AV Enabled", TextSelector = r => r.AntivirusEnabledLabel },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "SignatureCurrency", HeaderText = "Signature Currency", TextSelector = r => r.SignatureCurrency },
                new ColumnFilterDefinition<DefenderDeviceStatusRow>
                {
                    ColumnKey = "SignatureAgeDays",
                    HeaderText = "Sig Age (Days)",
                    Kind = ColumnFilterKind.NumericRange,
                    TextSelector = r => r.SignatureAgeDisplay,
                    NumericSelector = r => r.SignatureAgeDays,
                    UnitSuffix = "d",
                    HardMin = 0,
                    RangePresets = sigAgePresets
                },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "AntivirusSignatureVersion", HeaderText = "AV Signature Version", TextSelector = r => r.AntivirusSignatureVersion },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "AntivirusSignatureUpdated", HeaderText = "Last Sig Update", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.AntivirusSignatureUpdated, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "ClientVersion", HeaderText = "Platform Version", TextSelector = r => r.ClientVersion },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "EngineVersion", HeaderText = "Engine Version", TextSelector = r => r.EngineVersion },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "InfectionStatus", HeaderText = "Threat Status", TextSelector = r => r.InfectionStatus },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "LastThreatName", HeaderText = "Last Threat", TextSelector = r => r.LastThreatName },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "LastInfectionTime", HeaderText = "Last Threat Time", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastInfectionTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "PendingActionsSummary", HeaderText = "Pending Actions", TextSelector = r => r.PendingActionsSummary },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "LastQuickScanEnd", HeaderText = "Last Quick Scan", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastQuickScanEnd, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "LastFullScanEnd", HeaderText = "Last Full Scan", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastFullScanEnd, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "MdeLastConnected", HeaderText = "MDE Last Connected", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.MdeLastConnected, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "DeploymentState", HeaderText = "EP Deployment", TextSelector = r => r.DeploymentState },
                new ColumnFilterDefinition<DefenderDeviceStatusRow> { ColumnKey = "ProductStatusSummary", HeaderText = "Product Status Flags", TextSelector = r => r.ProductStatusSummary }
            };
        }

        private static IReadOnlyList<ColumnFilterDefinition<DefenderThreatEventRow>> BuildThreatColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "DeviceName", HeaderText = "Device Name", TextSelector = r => r.DeviceName },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "ThreatName", HeaderText = "Threat Name", TextSelector = r => r.ThreatName },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "Severity", HeaderText = "Severity", TextSelector = r => r.Severity },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "Category", HeaderText = "Category", TextSelector = r => r.Category },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "DetectionTime", HeaderText = "Detection Time", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.DetectionTime, DatePresets = ColumnFilterPresets.OlderThanAgeDays() },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "CleaningAction", HeaderText = "Cleaning Action", TextSelector = r => r.CleaningAction },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "ActionOutcome", HeaderText = "Action Outcome", TextSelector = r => r.ActionOutcome },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "DetectionSource", HeaderText = "Detection Source", TextSelector = r => r.DetectionSource },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "UserName", HeaderText = "User", TextSelector = r => r.UserName },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "ProcessName", HeaderText = "Process", TextSelector = r => r.ProcessName },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "ResourcePath", HeaderText = "Path", TextSelector = r => r.ResourcePath },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "PendingActions", HeaderText = "Pending Actions", TextSelector = r => r.PendingActions },
                new ColumnFilterDefinition<DefenderThreatEventRow> { ColumnKey = "ErrorCodeHex", HeaderText = "Error Code", TextSelector = r => r.ErrorCodeHex }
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
            _deviceColumnFilterManager.ClearAll();
            _threatColumnFilterManager.ClearAll();

            try
            {
                var selectedCols = CollectionDropdown.GetSelectedKeys();
                var snap = await _smsClient.GetDefenderSnapshotAsync(_smsServer, _siteCode, selectedCols);
                _allDevices = snap.Devices;
                _allThreats = snap.Threats;
                DataSourcesBadge.Text = snap.DataSourcesSummary;

                foreach (var err in snap.Errors) _errors.Add(err);
                RefreshAll();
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
                _selectedDimensions = dlg.SelectedDefenderDimensions;
                foreach (var key in _activeFilters.Keys.Where(k => !_selectedDimensions.Contains(k)).ToList())
                {
                    _activeFilters.Remove(key);
                }
                RebuildChartStrip();
                RefreshAll();
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshAll();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _activeFilters.Clear();
            SearchBox.Text = string.Empty;
            _deviceColumnFilterManager.ClearAll();
            _threatColumnFilterManager.ClearAll();
            RefreshAll();
        }

        private void DefenderTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            UpdateFooterStatusText();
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
                    ChartTitle = DefenderHealthAnalyzer.GetDimensionDisplayName(dim),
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

        private void OnChartSliceClicked(DefenderAuditDimension dim, PieSliceData? slice)
        {
            if (slice == null)
            {
                _activeFilters.Remove(dim);
            }
            else
            {
                _activeFilters[dim] = slice.Key;
            }

            RefreshAll();
        }

        private List<DefenderDeviceStatusRow> ApplyDeviceSearchFilter(IEnumerable<DefenderDeviceStatusRow> rows)
        {
            var search = SearchBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(search)) return rows.ToList();

            return rows.Where(r =>
                r.Name.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ProtectionHealth.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.MdeOnboardingStatus.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.SignatureCurrency.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.AntivirusSignatureVersion.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ClientVersion.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.EngineVersion.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.LastThreatName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.ProductStatusSummary.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        private List<DefenderThreatEventRow> GetScopedThreatsForColumnFilter()
        {
            IEnumerable<DefenderThreatEventRow> rows = _allThreats;

            if (_activeFilters.Count > 0 || _deviceColumnFilterManager.HasActiveFilters)
            {
                var devFiltered = DefenderHealthAnalyzer.ApplyFilters(
                    _deviceColumnFilterManager.ApplyFilters(_allDevices),
                    _activeFilters);
                var allowedIds = new HashSet<string>(devFiltered.Select(d => d.ResourceId), StringComparer.OrdinalIgnoreCase);
                rows = rows.Where(t => allowedIds.Contains(t.ResourceId));
            }

            var search = SearchBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(search))
            {
                rows = rows.Where(t =>
                    t.DeviceName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.ThreatName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Severity.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Category.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.CleaningAction.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.UserName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.ProcessName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.ResourcePath.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.ErrorCodeHex.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return rows.ToList();
        }

        private void RefreshAll()
        {
            var searchDevices = ApplyDeviceSearchFilter(_allDevices);
            var colFilteredDevices = _deviceColumnFilterManager.ApplyFilters(searchDevices);
            var filteredDevices = DefenderHealthAnalyzer.ApplyFilters(colFilteredDevices, _activeFilters);

            foreach (var kv in _chartControls)
            {
                var dim = kv.Key;
                var chart = kv.Value;

                List<DefenderDeviceStatusRow> sourceForChart;
                if (_activeFilters.Count > 0)
                {
                    var otherFilters = _activeFilters
                        .Where(f => f.Key != dim)
                        .ToDictionary(f => f.Key, f => f.Value);
                    sourceForChart = DefenderHealthAnalyzer.ApplyFilters(colFilteredDevices, otherFilters);
                }
                else
                {
                    sourceForChart = colFilteredDevices;
                }

                chart.SelectedSliceKey = _activeFilters.TryGetValue(dim, out var sel) ? sel : null;
                chart.Slices = DefenderHealthAnalyzer.BuildSlices(sourceForChart, dim);
            }

            DevicesGrid.ItemsSource = filteredDevices;

            var filteredThreats = _threatColumnFilterManager.ApplyFilters(GetScopedThreatsForColumnFilter());
            ThreatsGrid.ItemsSource = filteredThreats;

            DevicesTab.Header = $"Device Protection Status ({filteredDevices.Count})";
            ThreatsTab.Header = $"Threat Detections & History ({filteredThreats.Count})";

            var search = SearchBox.Text?.Trim();
            bool hasFilter = _activeFilters.Count > 0 ||
                             !string.IsNullOrWhiteSpace(search) ||
                             _deviceColumnFilterManager.HasActiveFilters ||
                             _threatColumnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFilter)
            {
                _lastDeviceSummary = $"Showing all {filteredDevices.Count} device(s)";
                _lastThreatSummary = $"Showing all {filteredThreats.Count} threat detection(s)";
            }
            else
            {
                var sharedParts = new List<string>();
                if (_activeFilters.Count > 0)
                {
                    sharedParts.Add(string.Join(" AND ", _activeFilters.Select(kv => $"{DefenderHealthAnalyzer.GetDimensionDisplayName(kv.Key)}={kv.Value}")));
                }
                if (!string.IsNullOrWhiteSpace(search))
                {
                    sharedParts.Add($"Search=\"{search}\"");
                }

                var devParts = new List<string>(sharedParts);
                var devColSummary = _deviceColumnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(devColSummary)) devParts.Add(devColSummary);
                _lastDeviceSummary = devParts.Count > 0
                    ? $"Filtered ({string.Join(" AND ", devParts)}): {filteredDevices.Count} of {_allDevices.Count} device(s)"
                    : $"Showing all {filteredDevices.Count} device(s)";

                var threatParts = new List<string>(sharedParts);
                var threatColSummary = _threatColumnFilterManager.GetActiveSummary();
                if (!string.IsNullOrWhiteSpace(threatColSummary)) threatParts.Add(threatColSummary);
                _lastThreatSummary = threatParts.Count > 0
                    ? $"Filtered ({string.Join(" AND ", threatParts)}): {filteredThreats.Count} of {_allThreats.Count} threat(s)"
                    : $"Showing all {filteredThreats.Count} threat detection(s)";
            }

            UpdateFooterStatusText();
        }

        private void UpdateFooterStatusText()
        {
            FilterStatusText.Text = DefenderTabs.SelectedIndex == 1
                ? _lastThreatSummary
                : _lastDeviceSummary;
        }

        private TargetDevice[] ToTargetsFromDevices(IEnumerable<DefenderDeviceStatusRow> rows) =>
            rows.Select(r => new TargetDevice
            {
                Name = r.Name,
                ResourceId = r.ResourceId,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            }).ToArray();

        private TargetDevice[] ToTargetsFromThreats(IEnumerable<DefenderThreatEventRow> rows) =>
            rows.GroupBy(t => !string.IsNullOrWhiteSpace(t.ResourceId) ? t.ResourceId : t.DeviceName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Select(r => new TargetDevice
                {
                    Name = r.DeviceName,
                    ResourceId = r.ResourceId,
                    SmsProviderServer = _smsServer,
                    SiteCode = _siteCode
                }).ToArray();

        private void DispatchTargets(string actionKey, TargetDevice[] targets)
        {
            if (targets.Length == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = actionKey,
                Devices = targets,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode
            });
        }

        private void OpenRemoteSecurity(TargetDevice[] targets, string initialTab)
        {
            if (targets.Length == 0) return;
            var endpointWmi = new WmiClient
            {
                DefaultTimeout = TimeSpan.FromSeconds(_settings.ConnectionTimeoutSeconds),
                EnableFastReachabilityCheck = _settings.EnableFastOfflineCheck,
                ReachabilityTimeoutMs = _settings.OfflineCheckTimeoutMs
            };
            var secService = new RemoteWindowsSecurityService(endpointWmi);
            var endpointService = new EndpointActionService(endpointWmi);
            var adClient = new ActiveDirectoryClient();
            new RemoteWindowsSecurityWindow(
                targets,
                secService,
                endpointService,
                adClient,
                _smsClient,
                _smsServer,
                _siteCode,
                _settings,
                initialTab).Show();
        }

        // Device tab context menu handlers
        private void UpdateDefinitions_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderUpdateDefinitions, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void QuickScan_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderQuickScan, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void FullScan_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderFullScan, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void OpenLiveThreatDetections_Click(object sender, RoutedEventArgs e) =>
            OpenRemoteSecurity(ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()), "ThreatDetections");
        private void OpenRemoteSecurityDefender_Click(object sender, RoutedEventArgs e) =>
            OpenRemoteSecurity(ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()), "Defender");
        private void AddToCollection_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.AddDevicesToCollection, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void HardwareInventory_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ClientActionRegistry.HardwareInventory, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void SystemInfo_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.SystemInformation, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));
        private void RemoteLogViewer_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.RemoteLogViewer, ToTargetsFromDevices(DevicesGrid.SelectedItems.OfType<DefenderDeviceStatusRow>()));

        // Threat tab context menu handlers
        private void OpenThreatRowLiveDetections_Click(object sender, RoutedEventArgs e) =>
            OpenRemoteSecurity(ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()), "ThreatDetections");
        private void OpenThreatRowRemoteSecurity_Click(object sender, RoutedEventArgs e) =>
            OpenRemoteSecurity(ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()), "Defender");
        private void ThreatUpdateDefinitions_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderUpdateDefinitions, ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()));
        private void ThreatQuickScan_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderQuickScan, ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()));
        private void ThreatFullScan_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.DefenderFullScan, ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()));
        private void ThreatAddToCollection_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.AddDevicesToCollection, ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()));
        private void ThreatSystemInfo_Click(object sender, RoutedEventArgs e) =>
            DispatchTargets(ToolActionKeys.SystemInformation, ToTargetsFromThreats(ThreatsGrid.SelectedItems.OfType<DefenderThreatEventRow>()));

        private void AddFilteredToCollection_Click(object sender, RoutedEventArgs e)
        {
            TargetDevice[] targets;
            if (DefenderTabs.SelectedIndex == 1)
            {
                var rows = (ThreatsGrid.ItemsSource as IEnumerable<DefenderThreatEventRow>)?.ToList() ?? _allThreats;
                targets = ToTargetsFromThreats(rows);
            }
            else
            {
                var rows = (DevicesGrid.ItemsSource as IEnumerable<DefenderDeviceStatusRow>)?.ToList() ?? _allDevices;
                targets = ToTargetsFromDevices(rows);
            }
            DispatchTargets(ToolActionKeys.AddDevicesToCollection, targets);
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new DefenderDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Microsoft Defender and Endpoint Protection", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (DefenderTabs.SelectedIndex == 1)
            {
                var rows = (ThreatsGrid.ItemsSource as IEnumerable<DefenderThreatEventRow>)?.ToList() ?? _allThreats;
                var dlg = new SaveFileDialog
                {
                    Filter = "CSV Files (*.csv)|*.csv",
                    FileName = $"OpenCMTools_DefenderThreats_{DateTime.Now:yyyyMMdd_HHmm}.csv"
                };
                if (dlg.ShowDialog() != true) return;

                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<DefenderThreatEventRow>("Device Name", r => r.DeviceName),
                    new CsvColumn<DefenderThreatEventRow>("Threat Name", r => r.ThreatName),
                    new CsvColumn<DefenderThreatEventRow>("Threat ID", r => r.ThreatId),
                    new CsvColumn<DefenderThreatEventRow>("Detection ID", r => r.DetectionId),
                    new CsvColumn<DefenderThreatEventRow>("Severity", r => r.Severity),
                    new CsvColumn<DefenderThreatEventRow>("Category", r => r.Category),
                    new CsvColumn<DefenderThreatEventRow>("Detection Time", r => r.DetectionTime),
                    new CsvColumn<DefenderThreatEventRow>("Action Time", r => r.ActionTime),
                    new CsvColumn<DefenderThreatEventRow>("Cleaning Action", r => r.CleaningAction),
                    new CsvColumn<DefenderThreatEventRow>("Action Outcome", r => r.ActionOutcome),
                    new CsvColumn<DefenderThreatEventRow>("Detection Source", r => r.DetectionSource),
                    new CsvColumn<DefenderThreatEventRow>("User", r => r.UserName),
                    new CsvColumn<DefenderThreatEventRow>("Process", r => r.ProcessName),
                    new CsvColumn<DefenderThreatEventRow>("Path", r => r.ResourcePath),
                    new CsvColumn<DefenderThreatEventRow>("Pending Actions", r => r.PendingActions),
                    new CsvColumn<DefenderThreatEventRow>("Error Code", r => r.ErrorCodeHex),
                    new CsvColumn<DefenderThreatEventRow>("Product Version", r => r.ProductVersion)
                });
            }
            else
            {
                var rows = (DevicesGrid.ItemsSource as IEnumerable<DefenderDeviceStatusRow>)?.ToList() ?? _allDevices;
                var dlg = new SaveFileDialog
                {
                    Filter = "CSV Files (*.csv)|*.csv",
                    FileName = $"OpenCMTools_DefenderStatus_{DateTime.Now:yyyyMMdd_HHmm}.csv"
                };
                if (dlg.ShowDialog() != true) return;

                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<DefenderDeviceStatusRow>("Device Name", r => r.Name),
                    new CsvColumn<DefenderDeviceStatusRow>("Domain", r => r.Domain),
                    new CsvColumn<DefenderDeviceStatusRow>("Operating System", r => r.OperatingSystem),
                    new CsvColumn<DefenderDeviceStatusRow>("Protection Health", r => r.ProtectionHealth),
                    new CsvColumn<DefenderDeviceStatusRow>("MDE Onboarding", r => r.MdeOnboardingStatus),
                    new CsvColumn<DefenderDeviceStatusRow>("MDE Last Connected", r => r.MdeLastConnected),
                    new CsvColumn<DefenderDeviceStatusRow>("MDE Org ID", r => r.MdeOrgId),
                    new CsvColumn<DefenderDeviceStatusRow>("Real-Time Protection", r => r.RealTimeProtection),
                    new CsvColumn<DefenderDeviceStatusRow>("AV Enabled", r => r.AntivirusEnabledLabel),
                    new CsvColumn<DefenderDeviceStatusRow>("Signature Currency", r => r.SignatureCurrency),
                    new CsvColumn<DefenderDeviceStatusRow>("Signature Age (Days)", r => r.SignatureAgeDays?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty),
                    new CsvColumn<DefenderDeviceStatusRow>("AV Signature Version", r => r.AntivirusSignatureVersion),
                    new CsvColumn<DefenderDeviceStatusRow>("Last Signature Update", r => r.AntivirusSignatureUpdated),
                    new CsvColumn<DefenderDeviceStatusRow>("Platform Version", r => r.ClientVersion),
                    new CsvColumn<DefenderDeviceStatusRow>("Engine Version", r => r.EngineVersion),
                    new CsvColumn<DefenderDeviceStatusRow>("Threat Status", r => r.InfectionStatus),
                    new CsvColumn<DefenderDeviceStatusRow>("Last Threat", r => r.LastThreatName),
                    new CsvColumn<DefenderDeviceStatusRow>("Last Threat Time", r => r.LastInfectionTime),
                    new CsvColumn<DefenderDeviceStatusRow>("Pending Actions", r => r.PendingActionsSummary),
                    new CsvColumn<DefenderDeviceStatusRow>("Last Quick Scan", r => r.LastQuickScanEnd),
                    new CsvColumn<DefenderDeviceStatusRow>("Last Full Scan", r => r.LastFullScanEnd),
                    new CsvColumn<DefenderDeviceStatusRow>("EP Deployment", r => r.DeploymentState),
                    new CsvColumn<DefenderDeviceStatusRow>("Policy State", r => r.PolicyApplicationState),
                    new CsvColumn<DefenderDeviceStatusRow>("Product Status Flags", r => r.ProductStatusSummary)
                });
            }
        }
    }
}
