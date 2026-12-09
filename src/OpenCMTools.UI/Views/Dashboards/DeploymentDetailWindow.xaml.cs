using System;
using System.Collections.Generic;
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
    public partial class DeploymentDetailWindow : Window
    {
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly DeploymentSummaryRow _deployment;
        private List<DeploymentAssetDetailRow> _allAssets = new List<DeploymentAssetDetailRow>();
        private readonly DataGridColumnFilterManager<DeploymentAssetDetailRow> _columnFilterManager;

        public DeploymentDetailWindow(
            ISmsProviderClient smsClient,
            string smsServer,
            string siteCode,
            DeploymentSummaryRow deployment,
            OpenCMToolsSettings settings)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();
            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _deployment = deployment;

            Title = $"Deployment Asset Status — {deployment.SoftwareName}";
            HeaderTitleText.Text = string.IsNullOrWhiteSpace(deployment.SoftwareName) ? deployment.DeploymentId : deployment.SoftwareName;
            HeaderSubtitleText.Text = $"Type: {deployment.DeploymentTypeLabel}  |  Collection: {deployment.CollectionName} ({deployment.CollectionId})  |  Deployment ID: {deployment.DeploymentId}";

            _columnFilterManager = new DataGridColumnFilterManager<DeploymentAssetDetailRow>(
                AssetsGrid,
                BuildColumnFilterDefinitions(),
                GetPreColumnFilteredAssets,
                ApplyFilters,
                settings.Theme);

            Loaded += async (_, __) => await LoadAsync();
        }

        private static IReadOnlyList<ColumnFilterDefinition<DeploymentAssetDetailRow>> BuildColumnFilterDefinitions() =>
            new[]
            {
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "DeviceName", HeaderText = "Device Name", TextSelector = r => r.DeviceName },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "StatusCategory", HeaderText = "Status", TextSelector = r => r.StatusCategory },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "ErrorCodeHex", HeaderText = "Error Hex", TextSelector = r => r.ErrorCodeHex },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "ErrorDescription", HeaderText = "Error Description", TextSelector = r => r.ErrorDescription },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "LastStepName", HeaderText = "Last TS Step", TextSelector = r => r.LastStepName },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "LastMessageTime", HeaderText = "Last Message", TextSelector = r => r.LastMessageTime.HasValue ? r.LastMessageTime.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty },
                new ColumnFilterDefinition<DeploymentAssetDetailRow> { ColumnKey = "StatusDescription", HeaderText = "Status Details", TextSelector = r => r.StatusDescription }
            };

        private async Task LoadAsync()
        {
            RefreshButton.IsEnabled = false;
            ActionStatusText.Text = "Loading device status details...";
            try
            {
                var idToQuery = _deployment.FeatureType == DeploymentFeatureType.Application && !string.IsNullOrWhiteSpace(_deployment.AssignmentId)
                    ? _deployment.AssignmentId
                    : _deployment.DeploymentId;
                var details = await _smsClient.GetDeploymentAssetDetailsAsync(_smsServer, _siteCode, idToQuery, _deployment.FeatureType);
                _allAssets = details.ToList();
                ApplyFilters();
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = $"Failed to load asset details: {ex.Message}";
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
        private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyFilters(); }
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            StatusFilterCombo.SelectedIndex = 0;
            SearchBox.Text = string.Empty;
            _columnFilterManager.ClearAll();
            ApplyFilters();
        }

        private IEnumerable<DeploymentAssetDetailRow> GetPreColumnFilteredAssets()
        {
            IEnumerable<DeploymentAssetDetailRow> q = _allAssets;
            var status = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(a => string.Equals(a.StatusCategory, status, StringComparison.OrdinalIgnoreCase));
            }

            var search = SearchBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(search))
            {
                q = q.Where(a =>
                    a.DeviceName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.ErrorCodeHex.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.ErrorDescription.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.LastStepName.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.StatusDescription.IndexOf(search!, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return q;
        }

        private void ApplyFilters()
        {
            var list = _columnFilterManager.ApplyFilters(GetPreColumnFilteredAssets());
            AssetsGrid.ItemsSource = list;

            var status = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
            bool hasFilter = (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase)) ||
                             !string.IsNullOrWhiteSpace(SearchBox.Text) ||
                             _columnFilterManager.HasActiveFilters;
            ClearFiltersButton.Visibility = hasFilter ? Visibility.Visible : Visibility.Collapsed;

            int err = _allAssets.Count(a => a.StatusCategory == "Error");
            int ok = _allAssets.Count(a => a.StatusCategory == "Success");
            var colSummary = _columnFilterManager.GetActiveSummary();
            var colSuffix = string.IsNullOrWhiteSpace(colSummary) ? string.Empty : $"  |  Column Filters: {colSummary}";
            ActionStatusText.Text = $"Showing {list.Count} of {_allAssets.Count} device(s)  |  Success: {ok}  |  Errors: {err}{colSuffix}";
        }

        private void DispatchSelected(string actionKey)
        {
            var targets = AssetsGrid.SelectedItems.OfType<DeploymentAssetDetailRow>()
                .Select(a => new TargetDevice
                {
                    Name = a.DeviceName,
                    ResourceId = a.ResourceId,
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

        private void RemoteSoftwareCenter_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RemoteSoftwareCenter);
        private void RerunDeployment_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RerunDeployment);
        private void MachinePolicy_Click(object sender, RoutedEventArgs e) => DispatchSelected(ClientActionRegistry.MachinePolicyRetrievalAndEval);
        private void RemoteLogViewer_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.RemoteLogViewer);
        private void OpenClientLogs_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.OpenClientLogs);
        private void StatusMessages_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.DeviceStatusMessages);
        private void AddToCollection_Click(object sender, RoutedEventArgs e) => DispatchSelected(ToolActionKeys.AddDevicesToCollection);

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = (AssetsGrid.ItemsSource as IEnumerable<DeploymentAssetDetailRow>)?.ToList() ?? _allAssets;
            var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = $"Deployment_{_deployment.DeploymentId}.csv" };
            if (dlg.ShowDialog() != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<DeploymentAssetDetailRow>("Device Name", r => r.DeviceName),
                new CsvColumn<DeploymentAssetDetailRow>("Status", r => r.StatusCategory),
                new CsvColumn<DeploymentAssetDetailRow>("Error Hex", r => r.ErrorCodeHex),
                new CsvColumn<DeploymentAssetDetailRow>("Error Description", r => r.ErrorDescription),
                new CsvColumn<DeploymentAssetDetailRow>("Last TS Step", r => r.LastStepName),
                new CsvColumn<DeploymentAssetDetailRow>("Last Message", r => r.LastMessageTime),
                new CsvColumn<DeploymentAssetDetailRow>("Status Details", r => r.StatusDescription)
            });
        }
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
