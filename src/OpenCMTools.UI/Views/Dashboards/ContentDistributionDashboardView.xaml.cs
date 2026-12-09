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
    public partial class ContentDistributionDashboardView : UserControl
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private ContentDistributionSnapshot _snapshot = new ContentDistributionSnapshot();
        private DistributionPointSummary? _selectedDp;
        private readonly DataGridColumnFilterManager<ContentDistributionItem> _columnFilterManager;

        public ContentDistributionDashboardView(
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

            _columnFilterManager = new DataGridColumnFilterManager<ContentDistributionItem>(
                ContentGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredItems,
                ApplyFilters,
                _settings.Theme);

            Loaded += async (_, __) => await LoadSnapshotAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<ContentDistributionItem>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "ContentName", HeaderText = "Content Name", TextSelector = r => r.ContentName },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "ContentType", HeaderText = "Type", TextSelector = r => r.ContentType },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "DistributionPoint", HeaderText = "Distribution Point", TextSelector = r => r.DistributionPoint },
                new ColumnFilterDefinition<ContentDistributionItem>
                {
                    ColumnKey = "SourceVersion",
                    HeaderText = "Source Version",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    TextSelector = r => r.SourceVersion.ToString(),
                    NumericSelector = r => r.SourceVersion
                },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "PackageId", HeaderText = "Package ID", TextSelector = r => r.PackageId },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "ObjectId", HeaderText = "Object ID", TextSelector = r => r.ObjectId },
                new ColumnFilterDefinition<ContentDistributionItem>
                {
                    ColumnKey = "SourceSizeMb",
                    HeaderText = "Source Size (MB)",
                    Kind = ColumnFilterKind.NumericRange,
                    HardMin = 0,
                    UnitSuffix = " MB",
                    TextSelector = r => r.SourceSizeMb.ToString("0.00"),
                    NumericSelector = r => r.SourceSizeMb,
                    RangePresets = new List<NumericRangePreset>
                    {
                        new NumericRangePreset { Label = "< 100 MB", Min = 0, Max = 100, MaxExclusive = true },
                        new NumericRangePreset { Label = "100-1024 MB", Min = 100, Max = 1024 },
                        new NumericRangePreset { Label = ">= 1024 MB", Min = 1024, Max = null }
                    }
                },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "DistributionStatus", HeaderText = "Distribution Status", TextSelector = r => r.DistributionStatus },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "LastUpdateDate", HeaderText = "Last Update Date", Kind = ColumnFilterKind.DateRange, DateSelector = r => r.LastUpdateDate },
                new ColumnFilterDefinition<ContentDistributionItem> { ColumnKey = "Description", HeaderText = "Description", TextSelector = r => r.Description }
            };

        private async Task LoadSnapshotAsync()
        {
            if (string.IsNullOrWhiteSpace(_smsServer) || string.IsNullOrWhiteSpace(_siteCode))
            {
                _errors.Clear();
                _errors.Add(new DeviceErrorEntry { Source = "SMS Provider", Message = "SMS Provider server / site code not configured. Set defaults in OpenCMTools Settings or open from the MECM Console." });
                FilterStatusText.Text = "Not connected to SMS Provider";
                return;
            }

            RefreshButton.IsEnabled = false;
            RedistributeFailedButton.IsEnabled = false;
            RefreshButton.Content = "Loading...";
            _errors.Clear();

            try
            {
                _snapshot = await _smsClient.GetContentDistributionSnapshotAsync(_smsServer, _siteCode);
                foreach (var err in _snapshot.Errors) _errors.Add(err);

                if (_selectedDp != null)
                {
                    _selectedDp = _snapshot.DistributionPoints.FirstOrDefault(d =>
                        string.Equals(d.ServerName, _selectedDp.ServerName, StringComparison.OrdinalIgnoreCase));
                }
                if (_selectedDp == null && _snapshot.DistributionPoints.Count > 0)
                {
                    UpdateDpDetailsPanel(_snapshot.DistributionPoints[0], isSelected: false);
                }
                else
                {
                    UpdateDpDetailsPanel(_selectedDp, isSelected: _selectedDp != null);
                }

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
                RedistributeFailedButton.IsEnabled = true;
            }
        }

        private void UpdateDpDetailsPanel(DistributionPointSummary? dp, bool isSelected)
        {
            if (dp == null)
            {
                DpHeaderText.Text = "Select a Distribution Point";
                DpDescText.Text = string.Empty;
                DpHttpsText.Text = string.Empty;
                DpLedbatText.Text = string.Empty;
                DpInternetText.Text = string.Empty;
                DpMulticastText.Text = string.Empty;
                DpPeerText.Text = string.Empty;
                DpPullText.Text = string.Empty;
                DpMaintText.Text = string.Empty;
                DpPxeText.Text = string.Empty;
                DpFreeSpaceText.Text = string.Empty;
                return;
            }

            DpHeaderText.Text = isSelected ? dp.ServerName : $"{dp.ServerName} (click bar to filter)";
            DpDescText.Text = dp.Description;
            DpHttpsText.Text = dp.HttpsEnabled.ToString();
            DpLedbatText.Text = dp.LedbatEnabled.ToString();
            DpInternetText.Text = dp.InternetFacing.ToString();
            DpMulticastText.Text = dp.MulticastEnabled.ToString();
            DpPeerText.Text = dp.PeerDp.ToString();
            DpPullText.Text = dp.PullDp.ToString();
            DpMaintText.Text = dp.MaintenanceModeEnabled.ToString();
            DpPxeText.Text = dp.PxeEnabled.ToString();
            DpFreeSpaceText.Text = string.IsNullOrWhiteSpace(dp.PercentFreeSpace) ? "N/A" : dp.PercentFreeSpace;
        }

        private void DpChart_DistributionPointSelected(object? sender, DistributionPointSummary? dp)
        {
            _selectedDp = dp;
            UpdateDpDetailsPanel(dp ?? _snapshot.DistributionPoints.FirstOrDefault(), isSelected: dp != null);
            ApplyFilters();
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilters();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _selectedDp = null;
            DpChart.SelectedServerName = null;
            UpdateDpDetailsPanel(_snapshot.DistributionPoints.FirstOrDefault(), isSelected: false);
            StatusFilterCombo.SelectedIndex = 0;
            SearchBox.Text = string.Empty;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<ContentDistributionItem> GetPreColumnFilteredItems()
        {
            var statusFilter = (StatusFilterCombo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
            return ContentDistributionAnalyzer.FilterItems(
                _snapshot.Items,
                _selectedDp?.ServerName,
                statusFilter,
                SearchBox?.Text);
        }

        private void ApplyFilters()
        {
            var statusFilter = (StatusFilterCombo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All";
            var noDpBase = ContentDistributionAnalyzer.FilterItems(_snapshot.Items, null, statusFilter, SearchBox?.Text);
            var noDpColFiltered = _columnFilterManager.ApplyFilters(noDpBase);

            var updatedDps = ContentDistributionAnalyzer.Aggregate(_snapshot.DistributionPoints, noDpColFiltered).DistributionPoints;
            DpChart.SelectedServerName = _selectedDp?.ServerName;
            DpChart.SetDistributionPoints(updatedDps);

            var filtered = string.IsNullOrWhiteSpace(_selectedDp?.ServerName)
                ? noDpColFiltered
                : noDpColFiltered.Where(i => string.Equals(i.DistributionPoint, _selectedDp!.ServerName, StringComparison.OrdinalIgnoreCase)).ToList();

            ContentGrid.ItemsSource = filtered;

            bool hasFilter = _selectedDp != null ||
                             !string.Equals(statusFilter, "All", StringComparison.OrdinalIgnoreCase) ||
                             !string.IsNullOrWhiteSpace(SearchBox?.Text) ||
                             _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            int errCount = filtered.Count(i => i.State == ContentDistributionState.Error);
            var dpLabel = _selectedDp != null ? $"DP: {_selectedDp.ServerName} | " : "All DPs | ";
            var colSummary = _columnFilterManager.GetActiveSummary();
            var colSuffix = string.IsNullOrWhiteSpace(colSummary) ? string.Empty : $" | Column Filters: {colSummary}";
            FilterStatusText.Text = $"{dpLabel}Showing {filtered.Count} of {_snapshot.Items.Count} content item(s) ({errCount} error){colSuffix}";
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadSnapshotAsync();

        private void ContentStatus_Click(object sender, RoutedEventArgs e)
        {
            var item = ContentGrid.SelectedItem as ContentDistributionItem;
            if (item == null)
            {
                MessageBox.Show("Select a content item to inspect its Distribution Point status.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            new ContentStatusDetailWindow(_smsClient, _smsServer, _siteCode, item.PackageId, item.ContentName, _settings).Show();
        }

        private async void RedistributeSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = ContentGrid.SelectedItems.OfType<ContentDistributionItem>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select one or more content rows to redistribute.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ExecuteDpBatchAsync(
                "Redistribute Content",
                selected,
                item => _smsClient.RedistributeContentAsync(_smsServer, _siteCode, item.PackageId, item.ServerNalPath, item.DistributionPoint));
        }

        private async void ValidateSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = ContentGrid.SelectedItems.OfType<ContentDistributionItem>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select one or more content rows to validate.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await ExecuteDpBatchAsync(
                "Validate Content",
                selected,
                item => _smsClient.ValidateContentAsync(_smsServer, _siteCode, item.PackageId, item.ServerNalPath, item.DistributionPoint));
        }

        private async void RemoveSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = ContentGrid.SelectedItems.OfType<ContentDistributionItem>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select one or more content rows to remove from their Distribution Point.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_settings.ConfirmDestructiveActions)
            {
                var confirm = MessageBox.Show(
                    $"Remove {selected.Count} selected content assignment(s) from their Distribution Point(s)?",
                    "OpenCMTools — Confirm Content Removal",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;
            }

            await ExecuteDpBatchAsync(
                "Remove Content from DP",
                selected,
                item => _smsClient.RemoveContentFromDpAsync(_smsServer, _siteCode, item.PackageId, item.ServerNalPath, item.DistributionPoint));

            await LoadSnapshotAsync();
        }

        private async void RedistributeFailed_Click(object sender, RoutedEventArgs e)
        {
            var scopeItems = _selectedDp != null
                ? _snapshot.Items.Where(i => string.Equals(i.DistributionPoint, _selectedDp.ServerName, StringComparison.OrdinalIgnoreCase))
                : _snapshot.Items;

            var failed = scopeItems.Where(i => i.State == ContentDistributionState.Error).ToList();
            if (failed.Count == 0)
            {
                MessageBox.Show("No failed content transfers were found in the current scope.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var scopeDesc = _selectedDp != null ? $"on {_selectedDp.ServerName}" : "across all Distribution Points";
            if (_settings.ConfirmDestructiveActions)
            {
                var confirm = MessageBox.Show(
                    $"Trigger redistribution for {failed.Count} failed content transfer(s) {scopeDesc}?",
                    "OpenCMTools — Redistribute Failed Content",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
            }

            await ExecuteDpBatchAsync(
                "Redistribute Failed Content",
                failed,
                item => _smsClient.RedistributeContentAsync(_smsServer, _siteCode, item.PackageId, item.ServerNalPath, item.DistributionPoint));
        }

        private async Task ExecuteDpBatchAsync(
            string actionTitle,
            List<ContentDistributionItem> items,
            Func<ContentDistributionItem, Task<ActionExecutionResult>> operation)
        {
            RefreshButton.IsEnabled = false;
            RedistributeFailedButton.IsEnabled = false;
            int succeeded = 0;
            int failed = 0;

            foreach (var item in items)
            {
                FilterStatusText.Text = $"{actionTitle}: {item.ContentName} ({item.PackageId}) on {item.DistributionPoint}...";
                var res = await operation(item);
                if (res.IsSuccess)
                {
                    succeeded++;
                }
                else
                {
                    failed++;
                    _errors.Add(new DeviceErrorEntry
                    {
                        Source = $"{item.PackageId} @ {item.DistributionPoint}",
                        Message = res.Message,
                        Details = res.ErrorDetails
                    });
                }
            }

            RefreshButton.IsEnabled = true;
            RedistributeFailedButton.IsEnabled = true;
            FilterStatusText.Text = $"{actionTitle} completed: {succeeded} succeeded, {failed} failed.";
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (ContentGrid.ItemsSource as IEnumerable<ContentDistributionItem>)?.ToList() ?? _snapshot.Items;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = $"OpenCMTools_ContentDistribution_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
            if (dlg.ShowDialog() == true)
            {
                CsvExporter.WriteToFile(dlg.FileName, rows, new[]
                {
                    new CsvColumn<ContentDistributionItem>("Content Name", r => r.ContentName),
                    new CsvColumn<ContentDistributionItem>("Content Type", r => r.ContentType),
                    new CsvColumn<ContentDistributionItem>("Distribution Point", r => r.DistributionPoint),
                    new CsvColumn<ContentDistributionItem>("Source Version", r => r.SourceVersion),
                    new CsvColumn<ContentDistributionItem>("Package ID", r => r.PackageId),
                    new CsvColumn<ContentDistributionItem>("Object ID", r => r.ObjectId),
                    new CsvColumn<ContentDistributionItem>("Source Size (MB)", r => r.SourceSizeMb),
                    new CsvColumn<ContentDistributionItem>("Distribution Status", r => r.DistributionStatus),
                    new CsvColumn<ContentDistributionItem>("Last Update Date", r => r.LastUpdateDate),
                    new CsvColumn<ContentDistributionItem>("Description", r => r.Description)
                });
            }
        }

        private void PopOut_Click(object sender, RoutedEventArgs e)
        {
            var popped = new ContentDistributionDashboardView(_smsClient, _smsServer, _siteCode, _settings, isPoppedOut: true);
            new DashboardHostWindow("Content Distribution Monitor", popped, _settings).Show();
        }
    }
}
