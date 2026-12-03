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

            Loaded += async (_, __) => await LoadAsync();
        }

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

                GroupsTab.Header = $"Boundary Groups ({_snapshot.BoundaryGroups.Count})";
                BoundariesTab.Header = $"Boundaries & Overlaps ({_snapshot.Boundaries.Count})";
                OrphanedTab.Header = $"Uncovered Clients ({_snapshot.OrphanedDevices.Count})";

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
            ApplyFilters();
        }

        private void ApplyFilters()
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
            GroupsGrid.ItemsSource = groups.ToList();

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
            BoundariesGrid.ItemsSource = bounds.ToList();

            var orphaned = _snapshot.OrphanedDevices.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                orphaned = orphaned.Where(o =>
                    o.DeviceName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.IpSubnets.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.IpAddresses.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    o.AdSiteName.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            OrphanedGrid.ItemsSource = orphaned.ToList();

            bool hasFilter = !string.IsNullOrWhiteSpace(_boundaryOverlapFilter) || !string.IsNullOrWhiteSpace(q);
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;
            FilterStatusText.Text = $"Groups: {_snapshot.BoundaryGroups.Count}  |  Boundaries: {_snapshot.Boundaries.Count}  |  Covered Clients: {_snapshot.CoveredClients}/{_snapshot.TotalEvaluatedClients}";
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
