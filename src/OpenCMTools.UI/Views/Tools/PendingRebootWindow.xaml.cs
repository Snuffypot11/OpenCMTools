using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCMTools.Connectors.Services;
using OpenCMTools.Core.Export;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class PendingRebootWindow : Window
    {
        private readonly IReadOnlyList<TargetDevice> _devices;
        private readonly Dictionary<string, TargetDevice> _deviceMap;
        private readonly PendingRebootService _service;
        private readonly IEndpointActionService _endpointService;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<PendingRebootInspectionRow> _allRows = new List<PendingRebootInspectionRow>();

        public PendingRebootWindow(
            IReadOnlyList<TargetDevice> devices,
            PendingRebootService service,
            IEndpointActionService endpointService,
            string smsServer,
            string siteCode,
            OpenCMToolsSettings settings)
        {
            InitializeComponent();
            _devices = devices ?? Array.Empty<TargetDevice>();
            _deviceMap = new Dictionary<string, TargetDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in _devices)
            {
                if (!_deviceMap.ContainsKey(d.DisplayName)) _deviceMap[d.DisplayName] = d;
            }
            _service = service;
            _endpointService = endpointService;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _settings = settings;

            ThemeManager.ApplyTheme(this, settings.Theme);
            ErrorDrawer.Errors = _errors;
            Title = _devices.Count == 1
                ? $"Pending Reboot & Maintenance Windows - {_devices[0].DisplayName}"
                : $"Pending Reboot & Maintenance Windows - {_devices.Count} Devices";

            Loaded += async (_, __) => await ScanAsync();
        }

        private async Task ScanAsync()
        {
            _errors.Clear();
            SummaryKpiText.Text = $"Scanning 0 / {_devices.Count} device(s)...";
            var results = new ConcurrentBag<PendingRebootInspectionRow>();
            int completed = 0;

            using (var gate = new SemaphoreSlim(Math.Max(1, _settings.MaxConcurrentDevices)))
            {
                var tasks = _devices.Select(async dev =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        var row = await _service.InspectDeviceAsync(dev);
                        results.Add(row);
                        if (!string.IsNullOrWhiteSpace(row.ErrorMessage))
                        {
                            await Dispatcher.InvokeAsync(() =>
                                _errors.Add(new DeviceErrorEntry { Source = dev.DisplayName, Message = row.ErrorMessage }));
                        }
                    }
                    catch (Exception ex)
                    {
                        results.Add(new PendingRebootInspectionRow
                        {
                            DeviceName = dev.DisplayName,
                            IsReachable = false,
                            StatusLabel = "Unreachable",
                            ReasonsSummary = ex.Message,
                            ErrorMessage = ex.Message
                        });
                        await Dispatcher.InvokeAsync(() =>
                            _errors.Add(new DeviceErrorEntry { Source = dev.DisplayName, Message = ex.Message, Details = ex.ToString() }));
                    }
                    finally
                    {
                        gate.Release();
                        var done = Interlocked.Increment(ref completed);
                        await Dispatcher.InvokeAsync(() =>
                            SummaryKpiText.Text = $"Scanning {done} / {_devices.Count} device(s)...");
                    }
                }).ToList();

                await Task.WhenAll(tasks);
            }

            _allRows = results
                .OrderByDescending(r => r.IsRebootPending)
                .ThenBy(r => r.IsReachable ? 0 : 1)
                .ThenBy(r => r.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int pendingCount = _allRows.Count(r => r.IsRebootPending);
            int cleanCount = _allRows.Count(r => r.IsReachable && !r.IsRebootPending);
            int offlineCount = _allRows.Count(r => !r.IsReachable);
            SummaryKpiText.Text = $"Total: {_allRows.Count}  |  Reboot Pending: {pendingCount}  |  Clean: {cleanCount}  |  Unreachable: {offlineCount}";

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var filter = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All Devices";
            var term = SearchBox.Text?.Trim() ?? string.Empty;

            IEnumerable<PendingRebootInspectionRow> q = _allRows;
            if (filter == "Reboot Pending Only") q = q.Where(r => r.IsRebootPending);
            else if (filter == "No Reboot Pending") q = q.Where(r => r.IsReachable && !r.IsRebootPending);
            else if (filter == "Unreachable") q = q.Where(r => !r.IsReachable);

            if (!string.IsNullOrEmpty(term))
            {
                q = q.Where(r =>
                    r.DeviceName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.ReasonsSummary.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.NextMaintenanceWindow.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.StatusLabel.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var list = q.ToList();
            ResultsGrid.ItemsSource = list;
            StatusText.Text = $"Showing {list.Count} of {_allRows.Count} device(s)";
        }

        private IReadOnlyList<TargetDevice> GetTargetDevicesForAction()
        {
            var selected = ResultsGrid.SelectedItems.OfType<PendingRebootInspectionRow>()
                .Select(r => _deviceMap.TryGetValue(r.DeviceName, out var d) ? d : new TargetDevice { Name = r.DeviceName, SiteCode = _siteCode, SmsProviderServer = _smsServer })
                .ToList();
            if (selected.Count > 0) return selected;

            var pending = _allRows.Where(r => r.IsRebootPending)
                .Select(r => _deviceMap.TryGetValue(r.DeviceName, out var d) ? d : new TargetDevice { Name = r.DeviceName, SiteCode = _siteCode, SmsProviderServer = _smsServer })
                .ToList();
            return pending.Count > 0 ? pending : _devices;
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await ScanAsync();

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilter();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilter();
        }

        private void ScheduleRestart_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetTargetDevicesForAction();
            if (targets.Count == 0) return;

            var schedWin = new ScheduleRestartWindow(targets.Count, _settings, defaultShutdown: false) { Owner = this };
            if (schedWin.ShowDialog() == true)
            {
                var opts = schedWin.Options;
                var verb = opts.IsShutdown ? "shut down" : "restart";
                var timing = opts.DelaySeconds <= 0 ? "immediately" : $"in {opts.DelaySeconds} second(s)";
                if (_settings.ConfirmDestructiveActions &&
                    MessageBox.Show(this, $"Confirm {verb} {targets.Count} device(s) {timing}?", "OpenCMTools — Confirm Action", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }
                new BulkActionResultWindow(opts.IsShutdown ? "Shutdown System(s)" : "Restart System(s)", targets, (d, ct) => _endpointService.SchedulePowerActionAsync(d, opts, ct), _settings).Show();
            }
        }

        private void CancelRestart_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetTargetDevicesForAction();
            if (targets.Count == 0) return;
            new BulkActionResultWindow("Cancel Pending Restart or Shutdown", targets, _endpointService.CancelPendingRestartAsync, _settings).Show();
        }

        private void ShowCollections_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetTargetDevicesForAction();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.ShowCollectionsAdvanced,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void SystemInfo_Click(object sender, RoutedEventArgs e)
        {
            var targets = GetTargetDevicesForAction();
            if (targets.Count == 0) return;
            ToolDispatcher.Dispatch(new ToolInvocationContext
            {
                ActionKey = ToolActionKeys.SystemInformation,
                SmsProviderServer = _smsServer,
                SiteCode = _siteCode,
                Devices = targets.ToArray()
            });
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = ResultsGrid.ItemsSource as IEnumerable<PendingRebootInspectionRow> ?? _allRows;
            var dlg = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                FileName = $"OpenCMTools_PendingReboot_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog(this) != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<PendingRebootInspectionRow>("Device", x => x.DeviceName),
                new CsvColumn<PendingRebootInspectionRow>("Status", x => x.StatusLabel),
                new CsvColumn<PendingRebootInspectionRow>("Pending Reasons", x => x.ReasonsSummary),
                new CsvColumn<PendingRebootInspectionRow>("CCM Client", x => x.CcmLabel),
                new CsvColumn<PendingRebootInspectionRow>("CBS", x => x.CbsLabel),
                new CsvColumn<PendingRebootInspectionRow>("Windows Update", x => x.WuLabel),
                new CsvColumn<PendingRebootInspectionRow>("Pending File Rename", x => x.FileRenameLabel),
                new CsvColumn<PendingRebootInspectionRow>("Computer Rename", x => x.RenameLabel),
                new CsvColumn<PendingRebootInspectionRow>("Last Boot", x => x.LastBootTime),
                new CsvColumn<PendingRebootInspectionRow>("Uptime", x => x.UptimeDisplay),
                new CsvColumn<PendingRebootInspectionRow>("Next Maintenance Window", x => x.NextMaintenanceWindow),
                new CsvColumn<PendingRebootInspectionRow>("Enabled MW Count", x => x.MaintenanceWindowCount),
                new CsvColumn<PendingRebootInspectionRow>("Maintenance Window Details", x => x.MaintenanceWindowDetails)
            });
        }
    }
}
