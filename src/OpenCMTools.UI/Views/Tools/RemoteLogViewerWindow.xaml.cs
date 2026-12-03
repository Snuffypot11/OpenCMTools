using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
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
        private readonly DispatcherTimer _watcherDebounceTimer;
        private readonly List<FileSystemWatcher> _fileWatchers = new List<FileSystemWatcher>();

        private List<RemoteLogFileInfo> _allLogs = new List<RemoteLogFileInfo>();
        private List<RemoteLogFileInfo> _loadedLogs = new List<RemoteLogFileInfo>();
        private List<CmTraceLogEntry> _allEntries = new List<CmTraceLogEntry>();
        private bool _isLoadingEntries;
        private bool _isLogPaneCollapsed;
        private GridLength _savedLogPaneWidth = new GridLength(340);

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

            _tailTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tailTimer.Tick += async (_, __) => await PollLiveTailAsync();

            _watcherDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            _watcherDebounceTimer.Tick += async (_, __) =>
            {
                _watcherDebounceTimer.Stop();
                await PollLiveTailAsync();
            };

            Closed += (_, __) => StopLiveTail();
            Loaded += async (_, __) =>
            {
                await DiscoverLogsAsync();
                ConfigureLiveTail();
            };
        }

        private async Task DiscoverLogsAsync(bool preserveSelection = false)
        {
            var previouslyChecked = preserveSelection
                ? new HashSet<string>(_allLogs.Where(l => l.IsSelected).Select(l => l.FullUncPath), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var previouslyLoadedPaths = preserveSelection
                ? new HashSet<string>(_loadedLogs.Select(l => l.FullUncPath), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            StatusText.Text = $"Discovering ConfigMgr logs on {_device.DisplayName}...";
            _errors.Clear();
            try
            {
                var found = await _logService.DiscoverLogsAsync(_device);
                _allLogs = found.ToList();

                if (preserveSelection && previouslyChecked.Count > 0)
                {
                    foreach (var log in _allLogs)
                    {
                        if (previouslyChecked.Contains(log.FullUncPath))
                        {
                            log.IsSelected = true;
                        }
                    }
                }

                if (preserveSelection && previouslyLoadedPaths.Count > 0)
                {
                    _loadedLogs = _allLogs.Where(l => previouslyLoadedPaths.Contains(l.FullUncPath)).ToList();
                }

                ApplyLogListFilter();
                StatusText.Text = $"Found {_allLogs.Count} log file(s) on {_device.DisplayName}.";

                if (!preserveSelection && !string.IsNullOrWhiteSpace(_initialLogFileName))
                {
                    var match = _allLogs.FirstOrDefault(l => string.Equals(l.FileName, _initialLogFileName, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        match.IsSelected = true;
                        LogFilesGrid.SelectedItem = match;
                        LogFilesGrid.ScrollIntoView(match);
                        UpdateSelectedLogDescription(match);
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

        private void UpdateSelectedLogDescription(RemoteLogFileInfo? info)
        {
            if (info == null) return;
            SelectedLogNameText.Text = info.FileName;
            SelectedLogCategoryText.Text = info.Category;
            SelectedLogDescriptionText.Text = info.Description;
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
                // Refresh metadata so Modified timestamp and Size always stay current
                var metaUpdates = await _logService.CheckLogFileChangesAsync(_loadedLogs);
                foreach (var u in metaUpdates)
                {
                    u.Log.SizeBytes = u.SizeBytes;
                    u.Log.LastWriteTime = u.LastWriteTime;
                }

                _allEntries = await _logService.ReadAndMergeLogsAsync(_loadedLogs);
                ApplyEntryFilter(scrollToEnd);
                ConfigureLiveTail();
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

        private async Task PollLiveTailAsync()
        {
            if (_isLoadingEntries || _loadedLogs.Count == 0 || LiveTailCheck.IsChecked != true) return;

            try
            {
                var updates = await _logService.CheckLogFileChangesAsync(_loadedLogs);
                bool anyChanged = false;
                foreach (var u in updates)
                {
                    if (u.Changed)
                    {
                        anyChanged = true;
                        u.Log.SizeBytes = u.SizeBytes;
                        u.Log.LastWriteTime = u.LastWriteTime;
                    }
                }

                if (anyChanged)
                {
                    await LoadEntriesAsync(_loadedLogs, scrollToEnd: true, silent: true);
                }
            }
            catch
            {
                // Silent live-tail tick
            }
        }

        private int GetSelectedTailIntervalSeconds()
        {
            if (LiveTailIntervalCombo?.SelectedItem is ComboBoxItem item &&
                int.TryParse(item.Tag?.ToString(), out var seconds))
            {
                return seconds;
            }
            return 0; // Live
        }

        private void ConfigureLiveTail()
        {
            if (!IsLoaded) return;
            StopLiveTail();

            if (LiveTailCheck.IsChecked != true || _loadedLogs.Count == 0)
            {
                return;
            }

            int intervalSeconds = GetSelectedTailIntervalSeconds();
            if (intervalSeconds <= 0)
            {
                // Live mode: attach FileSystemWatcher(s) for instant SMB change notifications + 1s lightweight metadata fallback
                AttachFileWatchers();
                _tailTimer.Interval = TimeSpan.FromSeconds(1);
                _tailTimer.Start();
            }
            else
            {
                _tailTimer.Interval = TimeSpan.FromSeconds(intervalSeconds);
                _tailTimer.Start();
            }
        }

        private void AttachFileWatchers()
        {
            DisposeFileWatchers();
            var watchedDirs = _loadedLogs
                .Select(l => Path.GetDirectoryName(l.FullUncPath))
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var watchedFileNames = new HashSet<string>(_loadedLogs.Select(l => l.FileName), StringComparer.OrdinalIgnoreCase);

            foreach (var dir in watchedDirs)
            {
                try
                {
                    var fsw = new FileSystemWatcher(dir!)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                        Filter = "*.lo*",
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };
                    FileSystemEventHandler onChanged = (_, args) =>
                    {
                        if (!string.IsNullOrWhiteSpace(args.Name) && watchedFileNames.Contains(args.Name))
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                _watcherDebounceTimer.Stop();
                                _watcherDebounceTimer.Start();
                            }));
                        }
                    };
                    fsw.Changed += onChanged;
                    fsw.Created += onChanged;
                    _fileWatchers.Add(fsw);
                }
                catch
                {
                    // SMB share may not support change notifications; 1s metadata poll fallback handles it seamlessly
                }
            }
        }

        private void DisposeFileWatchers()
        {
            foreach (var fsw in _fileWatchers)
            {
                try
                {
                    fsw.EnableRaisingEvents = false;
                    fsw.Dispose();
                }
                catch
                {
                }
            }
            _fileWatchers.Clear();
        }

        private void StopLiveTail()
        {
            _tailTimer.Stop();
            _watcherDebounceTimer.Stop();
            DisposeFileWatchers();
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

        private void ToggleLogPane_Click(object sender, RoutedEventArgs e)
        {
            if (!_isLogPaneCollapsed)
            {
                _savedLogPaneWidth = LogPaneColumn.Width.Value > 0 ? LogPaneColumn.Width : new GridLength(340);
                LogPaneColumn.MinWidth = 0;
                LogPaneColumn.Width = new GridLength(0);
                LogSplitterColumn.Width = new GridLength(0);
                LogPaneBorder.Visibility = Visibility.Collapsed;
                LogPaneSplitter.Visibility = Visibility.Collapsed;
                ToggleLogPaneButton.Content = "Show Logs";
                _isLogPaneCollapsed = true;
            }
            else
            {
                LogPaneBorder.Visibility = Visibility.Visible;
                LogPaneSplitter.Visibility = Visibility.Visible;
                LogPaneColumn.MinWidth = 250;
                LogPaneColumn.Width = _savedLogPaneWidth;
                LogSplitterColumn.Width = new GridLength(6);
                ToggleLogPaneButton.Content = "Hide Logs";
                _isLogPaneCollapsed = false;
            }
        }

        private async void Preset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string raw) return;
            var targets = new HashSet<string>(
                raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);

            var matched = new List<RemoteLogFileInfo>();
            foreach (var log in _allLogs)
            {
                bool match = targets.Contains(log.FileName);
                log.IsSelected = match;
                if (match) matched.Add(log);
            }

            if (matched.Count == 0)
            {
                StatusText.Text = $"No logs from preset '{btn.Content}' were found on {_device.DisplayName}.";
                return;
            }

            UpdateSelectedLogDescription(matched[0]);
            await LoadEntriesAsync(matched, scrollToEnd: true);
        }

        private void ClearChecks_Click(object sender, RoutedEventArgs e)
        {
            foreach (var log in _allLogs)
            {
                log.IsSelected = false;
            }
        }

        private void LogCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is RemoteLogFileInfo info)
            {
                LogFilesGrid.SelectedItem = info;
                UpdateSelectedLogDescription(info);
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
                UpdateSelectedLogDescription(info);
            }
        }

        private async void LogFilesGrid_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Ignore double-clicks on the checkbox itself
            if (e.OriginalSource is DependencyObject src)
            {
                var current = src;
                while (current != null && current != LogFilesGrid)
                {
                    if (current is CheckBox) return;
                    current = System.Windows.Media.VisualTreeHelper.GetParent(current);
                }
            }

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
            await DiscoverLogsAsync(preserveSelection: true);
            if (_loadedLogs.Count > 0)
            {
                await LoadEntriesAsync(_loadedLogs, scrollToEnd: LiveTailCheck.IsChecked == true);
            }
        }

        private void LiveTail_Changed(object sender, RoutedEventArgs e)
        {
            ConfigureLiveTail();
        }

        private void LiveTailInterval_Changed(object sender, SelectionChangedEventArgs e)
        {
            ConfigureLiveTail();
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
            var paths = (selected.Count > 0 ? selected : _loadedLogs)
                .Select(l => l.FullUncPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (paths.Count > 5)
            {
                var confirm = MessageBox.Show(this,
                    $"Open all {paths.Count} checked log files in {toolName}?\n\nEach file will be opened in its own tab/window in {toolName}.",
                    $"Open {paths.Count} Logs in {toolName}",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
            }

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
