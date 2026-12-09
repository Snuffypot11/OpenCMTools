using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Controls;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Dashboards
{
    public partial class ContentStatusDetailWindow : Window
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly string _packageId;
        private readonly string _contentName;
        private List<ContentDpStatusDetail> _allDetails = new List<ContentDpStatusDetail>();
        private readonly DataGridColumnFilterManager<ContentDpStatusDetail> _columnFilterManager;

        public ContentStatusDetailWindow(
            ISmsProviderClient smsClient,
            string smsServer,
            string siteCode,
            string packageId,
            string contentName,
            OpenCMToolsSettings settings)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();

            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _packageId = packageId;
            _contentName = contentName;

            Title = $"Content Status — {contentName} ({packageId})";
            HeaderTitleText.Text = string.IsNullOrWhiteSpace(contentName) ? packageId : contentName;
            HeaderSubtitleText.Text = $"Package ID: {packageId}  |  Site: {siteCode} ({smsServer})";

            _columnFilterManager = new DataGridColumnFilterManager<ContentDpStatusDetail>(
                StatusGrid,
                BuildColumnFilterDefinitions(),
                () => _allDetails,
                ApplyFilters,
                settings.Theme);

            Loaded += async (_, __) => await LoadAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<ContentDpStatusDetail>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "DistributionPoint", HeaderText = "Distribution Point", TextSelector = r => r.DistributionPoint },
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "SiteCode", HeaderText = "Site", TextSelector = r => r.SiteCode },
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "StatusLabel", HeaderText = "Status", TextSelector = r => r.StatusLabel },
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "MessageId", HeaderText = "Msg ID", TextSelector = r => r.MessageId.ToString() },
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "LastUpdateDate", HeaderText = "Last Update", TextSelector = r => r.LastUpdateDate.HasValue ? r.LastUpdateDate.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty },
                new ColumnFilterDefinition<ContentDpStatusDetail> { ColumnKey = "MessageSummary", HeaderText = "Message Summary", TextSelector = r => r.MessageSummary }
            };

        private async Task LoadAsync()
        {
            RefreshButton.IsEnabled = false;
            ActionStatusText.Text = "Loading distribution point status...";
            try
            {
                var details = await _smsClient.GetContentStatusDetailsAsync(_smsServer, _siteCode, _packageId);
                _allDetails = details.ToList();
                ApplyFilters();
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = $"Failed to query content status: {ex.Message}";
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private void ApplyFilters()
        {
            var filtered = _columnFilterManager.ApplyFilters(_allDetails);
            StatusGrid.ItemsSource = filtered;

            int ok = _allDetails.Count(d => d.State == ContentDistributionState.Success);
            int prog = _allDetails.Count(d => d.State == ContentDistributionState.InProgress);
            int err = _allDetails.Count(d => d.State == ContentDistributionState.Error);

            ClearFiltersButton.Visibility = _columnFilterManager.HasActiveFilters ? Visibility.Visible : Visibility.Collapsed;
            var baseStatus = $"Targeted DPs: {_allDetails.Count}  |  Success: {ok}  |  In Progress: {prog}  |  Error: {err}";
            if (_columnFilterManager.HasActiveFilters)
            {
                var summary = _columnFilterManager.GetActiveSummary();
                ActionStatusText.Text = $"Showing {filtered.Count} of {_allDetails.Count} DP(s) ({summary})  |  {baseStatus}";
            }
            else
            {
                ActionStatusText.Text = baseStatus;
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

        private async void RedistributeSelected_Click(object sender, RoutedEventArgs e)
        {
            await RunSelectedActionAsync("Redistribute", (d) =>
                _smsClient.RedistributeContentAsync(_smsServer, _siteCode, d.PackageId, d.ServerNalPath, d.DistributionPoint));
        }

        private async void ValidateSelected_Click(object sender, RoutedEventArgs e)
        {
            await RunSelectedActionAsync("Validate", (d) =>
                _smsClient.ValidateContentAsync(_smsServer, _siteCode, d.PackageId, d.ServerNalPath, d.DistributionPoint));
        }

        private async Task RunSelectedActionAsync(string label, Func<ContentDpStatusDetail, Task<ActionExecutionResult>> op)
        {
            var selected = StatusGrid.SelectedItems.OfType<ContentDpStatusDetail>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Select one or more Distribution Point rows first.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            RedistributeButton.IsEnabled = false;
            ValidateButton.IsEnabled = false;
            int succeeded = 0;
            var failures = new List<string>();

            foreach (var dp in selected)
            {
                ActionStatusText.Text = $"{label}: {dp.DistributionPoint}...";
                var res = await op(dp);
                if (res.IsSuccess) succeeded++;
                else failures.Add($"{dp.DistributionPoint}: {res.Message}");
            }

            ActionStatusText.Text = failures.Count == 0
                ? $"{label} triggered on {succeeded} distribution point(s)."
                : $"{label}: {succeeded} succeeded, {failures.Count} failed ({failures[0]}).";

            RedistributeButton.IsEnabled = true;
            ValidateButton.IsEnabled = true;
        }
    }
}
