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
            RefreshButton.Content = "Loading...";
            _errors.Clear();

            try
            {
                _snapshot = await _smsClient.GetSiteHealthSnapshotAsync(_smsServer, _siteCode);
                ComponentChart.SelectedSliceKey = _componentStatusFilter;
                DiskChart.SelectedSliceKey = _diskHealthFilter;
                ComponentChart.Slices = _snapshot.ComponentStatusSlices;
                DiskChart.Slices = _snapshot.DiskHealthSlices;

                ComponentsTab.Header = $"Site Components ({_snapshot.Components.Count})";
                SiteSystemsTab.Header = $"Site System Storage ({_snapshot.SiteSystems.Count})";
                SupSyncTab.Header = $"WSUS / SUP Sync ({_snapshot.SupSyncStatuses.Count})";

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
            ApplyFilters();
        }

        private void ApplyFilters()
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
            ComponentsGrid.ItemsSource = comps.ToList();

            var sys = _snapshot.SiteSystems.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_diskHealthFilter))
                sys = sys.Where(s => string.Equals(s.DiskHealth, _diskHealthFilter, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(q))
                sys = sys.Where(s =>
                    s.SiteSystem.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.Role.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.StorageObject.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            SiteSystemsGrid.ItemsSource = sys.ToList();

            var sup = _snapshot.SupSyncStatuses.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(q))
                sup = sup.Where(s =>
                    s.SyncServer.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.SyncState.IndexOf(q!, StringComparison.OrdinalIgnoreCase) >= 0);
            SupSyncGrid.ItemsSource = sup.ToList();

            bool hasFilter = !string.IsNullOrWhiteSpace(_componentStatusFilter) || !string.IsNullOrWhiteSpace(_diskHealthFilter) || !string.IsNullOrWhiteSpace(q);
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            int crit = _snapshot.Components.Count(c => c.Status == "Critical");
            int warn = _snapshot.Components.Count(c => c.Status == "Warning");
            FilterStatusText.Text = $"Components: {_snapshot.Components.Count} (Critical: {crit}, Warning: {warn})  |  Storage Objects: {_snapshot.SiteSystems.Count}";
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
