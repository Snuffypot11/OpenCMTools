using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using OpenCMTools.Connectors.Services;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class ExternalLogLauncherWindow : Window
    {
        private readonly TargetDevice _device;
        private readonly RemoteLogService _logService;
        private readonly SettingsService _settingsService;
        private OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private List<RemoteLogFileInfo> _allLogs = new List<RemoteLogFileInfo>();
        private string? _cmTracePath;
        private string? _oneTracePath;

        public ExternalLogLauncherWindow(
            TargetDevice device,
            RemoteLogService logService,
            SettingsService settingsService,
            OpenCMToolsSettings settings)
        {
            InitializeComponent();
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _logService = logService ?? new RemoteLogService();
            _settingsService = settingsService ?? new SettingsService();
            _settings = settings;

            ThemeManager.ApplyTheme(this, settings.Theme);
            ErrorDrawer.Errors = _errors;
            Title = $"CMTrace / OneTrace Launcher - {_device.DisplayName}";
            HeaderTitleText.Text = $"CMTrace / OneTrace Direct Launcher — {_device.DisplayName}";

            RefreshToolPaths();
            Loaded += async (_, __) => await LoadLogsAsync();
        }

        private void RefreshToolPaths()
        {
            _cmTracePath = ExternalToolLocator.ResolveCmTracePath(_settings);
            _oneTracePath = ExternalToolLocator.ResolveOneTracePath(_settings);

            var cmLabel = string.IsNullOrWhiteSpace(_cmTracePath) ? "Not found" : "Ready";
            var otLabel = string.IsNullOrWhiteSpace(_oneTracePath) ? "Not found" : "Ready";
            ToolStatusText.Text = $"CMTrace: {cmLabel}  |  OneTrace: {otLabel}";
            LaunchCmTraceButton.ToolTip = _cmTracePath ?? "Configure CMTrace.exe path in OpenCMTools Settings → External Tools";
            LaunchOneTraceButton.ToolTip = _oneTracePath ?? "Configure OneTrace.exe path in OpenCMTools Settings → External Tools";
        }

        private async Task LoadLogsAsync()
        {
            _errors.Clear();
            try
            {
                var found = await _logService.DiscoverLogsAsync(_device);
                _allLogs = found.ToList();
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
            }
        }

        private void ApplyFilter()
        {
            var folder = (FolderFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All Log Folders";
            var term = SearchBox.Text?.Trim() ?? string.Empty;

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

            LogsGrid.ItemsSource = q.ToList();
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilter();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) ApplyFilter();
        }

        private void LogsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LogsGrid.SelectedItem is RemoteLogFileInfo info)
            {
                DescTitleText.Text = $"{info.FileName} ({info.Category})";
                DescBodyText.Text = info.Description;
            }
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn) || !(btn.Tag is string csv)) return;
            var wanted = new HashSet<string>(csv.Split(',').Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);

            foreach (var log in _allLogs)
            {
                log.IsSelected = wanted.Contains(log.FileName);
            }

            ApplyFilter();
            var matchedCount = _allLogs.Count(l => l.IsSelected);
            DescTitleText.Text = $"Preset selected: {btn.Content} ({matchedCount} log file(s) found on {_device.DisplayName})";
            DescBodyText.Text = matchedCount > 0
                ? string.Join(", ", _allLogs.Where(l => l.IsSelected).Select(l => l.FileName))
                : "None of the logs in this preset were found on this device.";
        }

        private void ClearChecks_Click(object sender, RoutedEventArgs e)
        {
            foreach (var log in _allLogs) log.IsSelected = false;
            ApplyFilter();
        }

        private List<RemoteLogFileInfo> GetSelectedLogs()
        {
            var checkedLogs = _allLogs.Where(l => l.IsSelected).ToList();
            if (checkedLogs.Count > 0) return checkedLogs;
            if (LogsGrid.SelectedItem is RemoteLogFileInfo single) return new List<RemoteLogFileInfo> { single };
            return new List<RemoteLogFileInfo>();
        }

        private void LaunchCmTrace_Click(object sender, RoutedEventArgs e) => LaunchViewer("CMTrace", _cmTracePath);

        private void LaunchOneTrace_Click(object sender, RoutedEventArgs e) => LaunchViewer("OneTrace", _oneTracePath);

        private void LaunchViewer(string name, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                var res = MessageBox.Show(this,
                    $"{name}.exe was not auto-detected on this machine.\n\nWould you like to open OpenCMTools Settings → External Tools to browse for {name}.exe?",
                    $"{name} Not Found",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (res == MessageBoxResult.Yes)
                {
                    ConfigurePaths_Click(this, new RoutedEventArgs());
                }
                return;
            }

            var logs = GetSelectedLogs();
            if (logs.Count == 0)
            {
                MessageBox.Show(this, "Check or select at least one log file to open.", "No Log Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                RemoteLogService.LaunchExternalViewer(path!, logs.Select(l => l.FullUncPath));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not launch {name}:\n\n{ex.Message}", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenBuiltIn_Click(object sender, RoutedEventArgs e)
        {
            var first = GetSelectedLogs().FirstOrDefault()?.FileName;
            new RemoteLogViewerWindow(_device, _logService, _settings, first).Show();
        }

        private void ConfigurePaths_Click(object sender, RoutedEventArgs e)
        {
            if (new SettingsWindow(_settingsService) { Owner = this }.ShowDialog() == true)
            {
                _settings = _settingsService.Load();
                RefreshToolPaths();
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
