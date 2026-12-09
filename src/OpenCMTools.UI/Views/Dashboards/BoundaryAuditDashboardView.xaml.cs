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
    public partial class BoundaryAuditDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private BoundaryAuditSnapshot _snapshot = new BoundaryAuditSnapshot();
        private string? _boundaryOverlapFilter;
        private readonly DataGridColumnFilterManager<BoundaryGroupAuditRow> _groupsFilterManager;
        private readonly DataGridColumnFilterManager<BoundaryItemRow> _boundariesFilterManager;
        private readonly DataGridColumnFilterManager<OrphanedBoundaryDeviceRow> _orphanedFilterManager;

        public BoundaryAuditDashboardView(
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

            _groupsFilterManager = new DataGridColumnFilterManager<BoundaryGroupAuditRow>(
                GroupsGrid,
                BuildGroupFilterDefinitions(),
                GetSearchFilteredGroups,
                ApplyFilters,
                _settings.Theme);

            _boundariesFilterManager = new DataGridColumnFilterManager<BoundaryItemRow>(
                BoundariesGrid,
                BuildBoundaryFilterDefinitions(),
                GetSearchAndSliceFilteredBoundaries,
                ApplyFilters,
                _settings.Theme);

            _orphanedFilterManager = new DataGridColumnFilterManager<OrphanedBoundaryDeviceRow>(
                OrphanedGrid,
                BuildOrphanedFilterDefinitions(),
                GetSearchFilteredOrphaned,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<BoundaryGroupAuditRow>> BuildGroupFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<BoundaryGroupAuditRow> { ColumnKey = "GroupName", HeaderText = "Boundary Group", TextSelector = g => g.GroupName },
                new ColumnFilterDefinition<BoundaryGroupAuditRow> { ColumnKey = "HealthStatus", HeaderText = "Health", TextSelector = g => g.HealthStatus },
                new ColumnFilterDefinition<BoundaryGroupAuditRow>
                {
                    ColumnKey = "MemberCount",
                    HeaderText = "Boundaries",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = g => g.MemberCount.ToString(),
                    NumericSelector = g => g.MemberCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0 (Empty)", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = "1-5", Min = 1, Max = 5 },
                        new NumericRangePreset { Label = ">= 10", Min = 10, Max = null }
                    }
                },
                new ColumnFilterDefinition<BoundaryGroupAuditRow>
                {
                    ColumnKey = "SiteSystemCount",
                    HeaderText = "Site Systems",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = g => g.SiteSystemCount.ToString(),
                    NumericSelector = g => g.SiteSystemCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0 (None)", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = "1", Min = 1, Max = 1 },
                        new NumericRangePreset { Label = ">= 2", Min = 2, Max = null }
                    }
                },
                new ColumnFilterDefinition<BoundaryGroupAuditRow> { ColumnKey = "DefaultSiteCode", HeaderText = "Default Site", TextSelector = g => g.DefaultSiteCode },
                new ColumnFilterDefinition<BoundaryGroupAuditRow> { ColumnKey = "AssignedSiteSystems", HeaderText = "Assigned Site Systems (DP / MP / SUP)", TextSelector = g => g.AssignedSiteSystems },
                new ColumnFilterDefinition<BoundaryGroupAuditRow> { ColumnKey = "Description", HeaderText = "Description", TextSelector = g => g.Description }
            };

        private static IReadOnlyList<ColumnFilterDefinition<BoundaryItemRow>> BuildBoundaryFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "DisplayName", HeaderText = "Boundary Name", TextSelector = b => b.DisplayName },
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "BoundaryType", HeaderText = "Type", TextSelector = b => b.BoundaryType },
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "Value", HeaderText = "Value", TextSelector = b => b.Value },
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "OverlapStatus", HeaderText = "Status", TextSelector = b => b.OverlapStatus },
                new ColumnFilterDefinition<BoundaryItemRow>
                {
                    ColumnKey = "GroupCount",
                    HeaderText = "Groups",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = b => b.GroupCount.ToString(),
                    NumericSelector = b => b.GroupCount,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "0 (Unassigned)", Min = 0, Max = 0 },
                        new NumericRangePreset { Label = "1", Min = 1, Max = 1 },
                        new NumericRangePreset { Label = ">= 2 (Overlap)", Min = 2, Max = null }
                    }
                },
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "GroupNames", HeaderText = "Assigned Boundary Group(s)", TextSelector = b => b.GroupNames },
                new ColumnFilterDefinition<BoundaryItemRow> { ColumnKey = "OverlapDetails", HeaderText = "Overlap / Audit Details", TextSelector = b => b.OverlapDetails }
            };

        private static IReadOnlyList<ColumnFilterDefinition<OrphanedBoundaryDeviceRow>> BuildOrphanedFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<OrphanedBoundaryDeviceRow> { ColumnKey = "DeviceName", HeaderText = "Device Name", TextSelector = o => o.DeviceName },
                new ColumnFilterDefinition<OrphanedBoundaryDeviceRow> { ColumnKey = "BoundaryStatus", HeaderText = "Boundary Status", TextSelector = o => o.BoundaryStatus },
                new ColumnFilterDefinition<OrphanedBoundaryDeviceRow> { ColumnKey = "IpSubnets", HeaderText = "IP Subnet(s)", TextSelector = o => o.IpSubnets },
                new ColumnFilterDefinition<OrphanedBoundaryDeviceRow> { ColumnKey = "IpAddresses", HeaderText = "IP Address(es)", TextSelector = o => o.IpAddresses },
                new ColumnFilterDefinition<OrphanedBoundaryDeviceRow> { ColumnKey = "AdSiteName", HeaderText = "AD Site", TextSelector = o => o.AdSiteName }
            };

        private async Task LoadAsync()
        {
            if (string.IsNullOrWhiteSpace(_smsServer) || string.IsNullOrWhiteSpace(_siteCode))
            {
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured." });
                return;
            }

            RefreshButton.IsEnabled = false;
            RefreshButton.Content = "Scanning...";
            _errors.Clear();

            try
            {
                _snapshot = await _smsClient.GetBoundaryAuditSnapshotAsync(_smsServer, _siteCode);
                BoundaryHealthChart.SelectedSliceKey = _boundaryOverlapFilter;
                BoundaryHealthChart.Slices = _snapshot.BoundaryHealthSlices;
                ClientCoverageChart.Slices = _snapshot.ClientCoverageSlices;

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

        private void BoundaryHealthChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            _boundaryOverlapFilter = slice?.Key;
            BoundaryHealthChart.SelectedSliceKey = _boundaryOverlapFilter;
            if (!string.IsNullOrWhiteSpace(_boundaryOverlapFilter))
            {
                AuditTabs.SelectedItem = BoundariesTab;
            }
            ApplyFilters();
        }

        private void ClientCoverageChart_SliceClicked(object? sender, PieSliceData? slice)
        {
            if (slice != null && string.Equals(slice.Key, "Uncovered", StringComparison.OrdinalIgnoreCase))
            {
                AuditTabs.SelectedItem = OrphanedTab;
            }
            ClientCoverageChart.SelectedSliceKey = slice?.Key;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _boundaryOverlapFilter = null;
            BoundaryHealthChart.SelectedSliceKey = null;
            ClientCoverageChart.SelectedSliceKey = null;
            SearchBox.Text = string.Empty;
            _groupsFilterManager.ClearAll();
            _boundariesFilterManager.ClearAll();
            _orphanedFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<BoundaryGroupAuditRow> GetSearchFilteredGroups()
        {
            var q = SearchBox.Text?.Trim();
            var groups = _snapshot.BoundaryGroups.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                groups = groups.Where(g =>
                    g.GroupName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    g.AssignedSiteSystems.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    g.HealthStatus.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            return groups;
        }

        private IEnumerable<BoundaryItemRow> GetSearchAndSliceFilteredBoundaries()
        {
            var q = SearchBox.Text?.Trim();
            var bounds = _snapshot.Boundaries.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_boundaryOverlapFilter))
            {
                bounds = bounds.Where(b => string.Equals(b.OverlapStatus, _boundaryOverlapFilter, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                bounds = bounds.Where(b =>
                    b.DisplayName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    b.Value.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    b.GroupNames.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    b.OverlapDetails.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            return bounds;
        }

        private IEnumerable<OrphanedBoundaryDeviceRow> GetSearchFilteredOrphaned()
        {
            var q = SearchBox.Text?.Trim();
            var orphaned = _snapshot.OrphanedDevices.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                orphaned = orphaned.Where(o =>
                    o.DeviceName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.IpSubnets.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.IpAddresses.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.AdSiteName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            return orphaned;
        }

        private void ApplyFilters()
        {
            var q = SearchBox.Text?.Trim();

            var groupsList = _groupsFilterManager.ApplyFilters(GetSearchFilteredGroups());
            GroupsGrid.ItemsSource = groupsList;

            var boundsList = _boundariesFilterManager.ApplyFilters(GetSearchAndSliceFilteredBoundaries());
            BoundariesGrid.ItemsSource = boundsList;

            var orphanedList = _orphanedFilterManager.ApplyFilters(GetSearchFilteredOrphaned());
            OrphanedGrid.ItemsSource = orphanedList;

            GroupsTab.Header = groupsList.Count == _snapshot.BoundaryGroups.Count
                ? $"Boundary Groups ({_snapshot.BoundaryGroups.Count})"
                : $"Boundary Groups ({groupsList.Count}/{_snapshot.BoundaryGroups.Count})";
            BoundariesTab.Header = boundsList.Count == _snapshot.Boundaries.Count
                ? $"Boundaries & Overlaps ({_snapshot.Boundaries.Count})"
                : $"Boundaries & Overlaps ({boundsList.Count}/{_snapshot.Boundaries.Count})";
            OrphanedTab.Header = orphanedList.Count == _snapshot.OrphanedDevices.Count
                ? $"Uncovered Clients ({_snapshot.OrphanedDevices.Count})"
                : $"Uncovered Clients ({orphanedList.Count}/{_snapshot.OrphanedDevices.Count})";

            bool hasColFilter = _groupsFilterManager.HasActiveFilters || _boundariesFilterManager.HasActiveFilters || _orphanedFilterManager.HasActiveFilters;
            bool hasFilter = !string.IsNullOrWhiteSpace(_boundaryOverlapFilter) || !string.IsNullOrWhiteSpace(q) || hasColFilter;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            var baseStatus = $"Groups: {groupsList.Count}/{_snapshot.BoundaryGroups.Count}  |  Boundaries: {boundsList.Count}/{_snapshot.Boundaries.Count}  |  Covered Clients: {_snapshot.CoveredClients}/{_snapshot.TotalEvaluatedClients}";
            var colSummaries = new[]
            {
                _groupsFilterManager.GetActiveSummary(),
                _boundariesFilterManager.GetActiveSummary(),
                _orphanedFilterManager.GetActiveSummary()
            }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

            FilterStatusText.Text = colSummaries.Count > 0
                ? $"{baseStatus}  |  Column Filters: {string.Join(" ; ", colSummaries)}"
                : baseStatus;
        }

        private void DispatchOrphaned(string actionKey)
        {
            var targets = OrphanedGrid.SelectedItems.OfType<OrphanedBoundaryDeviceRow>()
                .Select(o => new TargetDevice
                {
                    Name = o.DeviceName,
                    ResourceId = o.ResourceId,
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

        private void SystemInfo_Click(object sender, RoutedEventArgs e) => DispatchOrphaned(ToolActionKeys.SystemInformation);
        private void ClientInfo_Click(object sender, RoutedEventArgs e) => DispatchOrphaned(ToolActionKeys.ClientInformation);
        private void DdrCycle_Click(object sender, RoutedEventArgs e) => DispatchOrphaned(ClientActionRegistry.DiscoveryDataCollection);
        private void AddToCollection_Click(object sender, RoutedEventArgs e) => DispatchOrphaned(ToolActionKeys.AddDevicesToCollection);

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new BoundaryAuditDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Boundary Groups and Content Location Audit", popped, _settings).Show();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (AuditTabs.SelectedItem == GroupsTab)
            {
                var rows = (GroupsGrid.ItemsSource as IEnumerable<BoundaryGroupAuditRow>)?.ToList() ?? _snapshot.BoundaryGroups;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "BoundaryGroupsAudit.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<BoundaryGroupAuditRow>("Boundary Group", r => r.GroupName),
                    new CsvColumn<BoundaryGroupAuditRow>("Health", r => r.HealthStatus),
                    new CsvColumn<BoundaryGroupAuditRow>("Boundaries", r => r.MemberCount),
                    new CsvColumn<BoundaryGroupAuditRow>("Site Systems", r => r.SiteSystemCount),
                    new CsvColumn<BoundaryGroupAuditRow>("Default Site", r => r.DefaultSiteCode),
                    new CsvColumn<BoundaryGroupAuditRow>("Assigned Site Systems", r => r.AssignedSiteSystems),
                    new CsvColumn<BoundaryGroupAuditRow>("Description", r => r.Description)
                });
            }
            else if (AuditTabs.SelectedItem == BoundariesTab)
            {
                var rows = (BoundariesGrid.ItemsSource as IEnumerable<BoundaryItemRow>)?.ToList() ?? _snapshot.Boundaries;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "BoundariesAudit.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<BoundaryItemRow>("Boundary Name", r => r.DisplayName),
                    new CsvColumn<BoundaryItemRow>("Type", r => r.BoundaryType),
                    new CsvColumn<BoundaryItemRow>("Value", r => r.Value),
                    new CsvColumn<BoundaryItemRow>("Status", r => r.OverlapStatus),
                    new CsvColumn<BoundaryItemRow>("Group Count", r => r.GroupCount),
                    new CsvColumn<BoundaryItemRow>("Groups", r => r.GroupNames),
                    new CsvColumn<BoundaryItemRow>("Details", r => r.OverlapDetails)
                });
            }
            else
            {
                var rows = (OrphanedGrid.ItemsSource as IEnumerable<OrphanedBoundaryDeviceRow>)?.ToList() ?? _snapshot.OrphanedDevices;
                var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "UncoveredBoundaryClients.csv" };
                if (dlg.ShowDialog() != true) return;
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<OrphanedBoundaryDeviceRow>("Device Name", r => r.DeviceName),
                    new CsvColumn<OrphanedBoundaryDeviceRow>("Boundary Status", r => r.BoundaryStatus),
                    new CsvColumn<OrphanedBoundaryDeviceRow>("IP Subnets", r => r.IpSubnets),
                    new CsvColumn<OrphanedBoundaryDeviceRow>("IP Addresses", r => r.IpAddresses),
                    new CsvColumn<OrphanedBoundaryDeviceRow>("AD Site", r => r.AdSiteName)
                });
            }
        }
    }
}
