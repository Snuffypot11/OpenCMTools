using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using OpenCMTools.Connectors.Services;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Export;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class RemoteLogViewerWindow : Window
    {
        private static readonly Regex InlineErrorCodeRegex = new Regex(@"(0x[0-9A-Fa-f]{8})", RegexOptions.Compiled);

        private readonly TargetDevice _device;
        private readonly RemoteLogService _logService;
        private readonly OpenCMToolsSettings _settings;
        private readonly string? _initialLogFileName;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();
        private readonly DispatcherTimer _tailTimer;

        private List<RemoteLogFileInfo> _allLogs = new List<RemoteLogFileInfo>();
        private List<RemoteLogFileInfo> _loadedLogs = new List<RemoteLogFileInfo>();
        private List<CmTraceLogEntry> _allEntries = new List<CmTraceLogEntry>();
        private bool _isLoadingEntries;

        public RemoteLogViewerWindow(
            TargetDevice device,
            RemoteLogService logService,
            OpenCMToolsSettings settings,
            string? initialLogFileName = null)
        {
            InitializeComponent();
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _logService = logService ?? new RemoteLogService();
            _settings = settings;
            _initialLogFileName = initialLogFileName;

            ThemeManager.ApplyTheme(this, settings.Theme);
            ErrorDrawer.Errors = _errors;
            Title = $"Remote Log Viewer - {_device.DisplayName}";
            HeaderTitleText.Text = $"Remote Log Viewer — {_device.DisplayName}";

            _tailTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _tailTimer.Tick += async (_, __) => await LoadEntriesAsync(_loadedLogs, scrollToEnd: true, silent: true);

            Closed += (_, __) => _tailTimer.Stop();
            Loaded += async (_, __) => await DiscoverLogsAsync();
        }

        private async Task DiscoverLogsAsync()
        {
            StatusText.Text = $"Discovering ConfigMgr logs on {_device.DisplayName}...";
            _errors.Clear();
            try
            {
                var found = await _logService.DiscoverLogsAsync(_device);
                _allLogs = found.ToList();
                ApplyLogListFilter();
                StatusText.Text = $"Found {_allLogs.Count} log file(s) on {_device.DisplayName}.";

                if (!string.IsNullOrWhiteSpace(_initialLogFileName))
                {
                    var match = _allLogs.FirstOrDefault(l => string.Equals(l.FileName, _initialLogFileName, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        match.IsSelected = true;
                        LogFilesGrid.SelectedItem = match;
                        LogFilesGrid.ScrollIntoView(match);
                        await LoadEntriesAsync(new[] { match }, scrollToEnd: true);
                    }
                }
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                StatusText.Text = "Failed to enumerate remote log shares.";
            }
        }

        private void ApplyLogListFilter()
        {
            var folder = (FolderFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All Log Folders";
            var term = LogSearchBox.Text?.Trim() ?? string.Empty;

            IEnumerable<RemoteLogFileInfo> q = _allLogs;
            if (!string.Equals(folder, "All Log Folders", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(l => string.Equals(l.FolderLabel, folder, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrEmpty(term))
            {
                q = q.Where(l =>
                    l.FileName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    l.Category.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    l.Description.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            LogFilesGrid.ItemsSource = q.ToList();
        }

        private List<RemoteLogFileInfo> GetSelectedLogFiles()
        {
            var checkedLogs = _allLogs.Where(l => l.IsSelected).ToList();
            if (checkedLogs.Count > 0) return checkedLogs;
            if (LogFilesGrid.SelectedItem is RemoteLogFileInfo single) return new List<RemoteLogFileInfo> { single };
            return new List<RemoteLogFileInfo>();
        }

        private async Task LoadEntriesAsync(IReadOnlyList<RemoteLogFileInfo> logs, bool scrollToEnd, bool silent = false)
        {
            if (_isLoadingEntries || logs == null || logs.Count == 0) return;
            _isLoadingEntries = true;
            _loadedLogs = logs.ToList();
            if (!silent)
            {
                StatusText.Text = logs.Count == 1
                    ? $"Loading {logs[0].FileName}..."
                    : $"Loading and merging {logs.Count} logs...";
            }

            try
            {
                _allEntries = await _logService.ReadAndMergeLogsAsync(logs);
                ApplyEntryFilter(scrollToEnd);
            }
            catch (Exception ex)
            {
                if (!silent)
                {
                    _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                    StatusText.Text = "Failed to load selected log(s).";
                }
            }
            finally
            {
                _isLoadingEntries = false;
            }
        }

        private void ApplyEntryFilter(bool scrollToEnd = false)
        {
            var sevFilter = (SeverityCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All Severities";
            var term = EntrySearchBox.Text?.Trim() ?? string.Empty;
            bool useRegex = RegexCheck.IsChecked == true;

            Regex? rx = null;
            if (useRegex && !string.IsNullOrEmpty(term))
            {
                try
                {
                    rx = new Regex(term, RegexOptions.IgnoreCase);
                }
                catch (Exception ex)
                {
                    StatusText.Text = $"Invalid regex: {ex.Message}";
                    return;
                }
            }

            IEnumerable<CmTraceLogEntry> q = _allEntries;
            if (sevFilter == "Errors Only")
            {
                q = q.Where(e => e.Severity == CmTraceSeverity.Error);
            }
            else if (sevFilter == "Warnings & Errors")
            {
                q = q.Where(e => e.Severity == CmTraceSeverity.Warning || e.Severity == CmTraceSeverity.Error);
            }

            if (!string.IsNullOrEmpty(term))
            {
                if (rx != null)
                {
                    q = q.Where(e => rx.IsMatch(e.Message) || rx.IsMatch(e.Component) || rx.IsMatch(e.SourceFile));
                }
                else
                {
                    q = q.Where(e =>
                        e.Message.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        e.Component.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        e.SourceFile.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }

            var filtered = q.ToList();
            EntriesGrid.ItemsSource = filtered;

            int errCount = filtered.Count(e => e.Severity == CmTraceSeverity.Error);
            int warnCount = filtered.Count(e => e.Severity == CmTraceSeverity.Warning);
            var label = _loadedLogs.Count == 1 ? _loadedLogs[0].FileName : $"{_loadedLogs.Count} merged logs";
            StatusText.Text = $"{label}: {filtered.Count} of {_allEntries.Count} entries ({errCount} errors, {warnCount} warnings)";

            if (scrollToEnd && filtered.Count > 0)
            {
                EntriesGrid.ScrollIntoView(filtered[filtered.Count - 1]);
            }
        }

        private void LogFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyLogListFilter();
        }

        private void LogSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) ApplyLogListFilter();
        }

        private void LogFilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LogFilesGrid.SelectedItem is RemoteLogFileInfo info)
            {
                SelectedLogNameText.Text = info.FileName;
                SelectedLogCategoryText.Text = info.Category;
                SelectedLogDescriptionText.Text = info.Description;
            }
        }

        private async void LogFilesGrid_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (LogFilesGrid.SelectedItem is RemoteLogFileInfo info)
            {
                await LoadEntriesAsync(new[] { info }, scrollToEnd: true);
            }
        }

        private async void LoadSelectedLogs_Click(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedLogFiles();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Select or check one or more log files on the left first.", "Remote Log Viewer", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            await LoadEntriesAsync(selected, scrollToEnd: true);
        }

        private async void RefreshLogs_Click(object sender, RoutedEventArgs e)
        {
            await DiscoverLogsAsync();
            if (_loadedLogs.Count > 0)
            {
                await LoadEntriesAsync(_loadedLogs, scrollToEnd: LiveTailCheck.IsChecked == true);
            }
        }

        private void LiveTail_Changed(object sender, RoutedEventArgs e)
        {
            if (LiveTailCheck.IsChecked == true)
            {
                _tailTimer.Start();
            }
            else
            {
                _tailTimer.Stop();
            }
        }

        private void EntryFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) ApplyEntryFilter();
        }

        private void EntrySearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) ApplyEntryFilter();
        }

        private void EntriesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EntriesGrid.SelectedItem is CmTraceLogEntry entry)
            {
                EntryDetailBox.Text = $"[{entry.TimestampDisplay}] [{entry.SeverityLabel}] [{entry.SourceFile}] Component: {entry.Component} | Thread: {entry.Thread}\r\n{entry.Message}";
                var m = InlineErrorCodeRegex.Match(entry.Message);
                if (m.Success)
                {
                    ErrorCodeBox.Text = m.Groups[1].Value;
                    ErrorLookupResultText.Text = CmTraceLogParser.LookupErrorCode(m.Groups[1].Value, RemoteLogService.FormatWin32Error);
                }
            }
        }

        private void LookupError_Click(object sender, RoutedEventArgs e)
        {
            ErrorLookupResultText.Text = CmTraceLogParser.LookupErrorCode(ErrorCodeBox.Text, RemoteLogService.FormatWin32Error);
        }

        private void ErrorCodeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ErrorLookupResultText.Text = CmTraceLogParser.LookupErrorCode(ErrorCodeBox.Text, RemoteLogService.FormatWin32Error);
            }
        }

        private void OpenCmTrace_Click(object sender, RoutedEventArgs e) => LaunchExternal("CMTrace", ExternalToolLocator.ResolveCmTracePath(_settings));

        private void OpenOneTrace_Click(object sender, RoutedEventArgs e) => LaunchExternal("OneTrace", ExternalToolLocator.ResolveOneTracePath(_settings));

        private void LaunchExternal(string toolName, string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                MessageBox.Show(this,
                    $"{toolName}.exe was not auto-detected on this machine.\n\nYou can configure the path to {toolName}.exe under OpenCMTools Settings → External Tools.",
                    $"{toolName} Not Found",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var selected = GetSelectedLogFiles();
            var paths = selected.Count > 0 ? selected.Select(l => l.FullUncPath) : _loadedLogs.Select(l => l.FullUncPath);
            try
            {
                RemoteLogService.LaunchExternalViewer(exePath!, paths);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not launch {toolName}:\n\n{ex.Message}", "Launch Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var rows = EntriesGrid.ItemsSource as IEnumerable<CmTraceLogEntry> ?? _allEntries;
            var dlg = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                FileName = $"OpenCMTools_Logs_{_device.DisplayName}_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog(this) != true) return;

            CsvExporter.WriteToFile(dlg.FileName, rows, new[]
            {
                new CsvColumn<CmTraceLogEntry>("Date/Time", x => x.TimestampDisplay),
                new CsvColumn<CmTraceLogEntry>("Severity", x => x.SeverityLabel),
                new CsvColumn<CmTraceLogEntry>("Log File", x => x.SourceFile),
                new CsvColumn<CmTraceLogEntry>("Component", x => x.Component),
                new CsvColumn<CmTraceLogEntry>("Thread", x => x.Thread),
                new CsvColumn<CmTraceLogEntry>("Message", x => x.Message)
            });
        }
    }
}
