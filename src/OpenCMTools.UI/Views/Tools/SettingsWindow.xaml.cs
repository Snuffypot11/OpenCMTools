using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using OpenCMTools.Core.Settings;
using OpenCMTools.Core.Updates;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class SettingsWindow : Window
    {
        private readonly SettingsService _settingsService;
        private readonly OpenCMToolsSettings _settings;
        private readonly AppThemePreference _initialTheme;
        private IconStylePreference _initialIconStyle;

        public SettingsWindow(SettingsService settingsService)
        {
            _settingsService = settingsService ?? new SettingsService();
            _settings = _settingsService.Load();
            _initialTheme = _settings.Theme;
            _initialIconStyle = _settings.IconStyle;

            ThemeManager.ApplyTheme(this, _settings.Theme);
            InitializeComponent();

            TransportCombo.ItemsSource = Enum.GetValues(typeof(RemoteTransportPreference));
            ThemeCombo.ItemsSource = Enum.GetValues(typeof(AppThemePreference));
            IconStyleCombo.ItemsSource = new[]
            {
                new IconStyleOption(IconStylePreference.FluentDuotone, "Fluent Duotone (Default)"),
                new IconStyleOption(IconStylePreference.CrispOutline, "Crisp Monochrome Outline")
            };

            PsExecPathBox.Text = _settings.PsExecPath ?? string.Empty;
            PsExecSystemCheck.IsChecked = _settings.PsExecRunAsSystem;
            PsExecEulaCheck.IsChecked = _settings.PsExecAcceptEula;
            PsExecArgsBox.Text = _settings.PsExecAdditionalArgs;
            CmTracePathBox.Text = _settings.CmTracePath ?? string.Empty;
            OneTracePathBox.Text = _settings.OneTracePath ?? string.Empty;
            CmRcViewerPathBox.Text = _settings.CmRcViewerPath ?? string.Empty;

            TransportCombo.SelectedItem = _settings.TransportPreference;
            TimeoutBox.Text = _settings.ConnectionTimeoutSeconds.ToString();
            ConcurrencyBox.Text = _settings.MaxConcurrentDevices.ToString();
            SmsServerBox.Text = _settings.DefaultSmsProviderServer ?? string.Empty;
            SiteCodeBox.Text = _settings.DefaultSiteCode ?? string.Empty;
            FastOfflineCheckBox.IsChecked = _settings.EnableFastOfflineCheck;
            OfflineTimeoutMsBox.Text = _settings.OfflineCheckTimeoutMs.ToString();

            ThemeCombo.SelectedItem = _settings.Theme;
            IconStyleCombo.SelectedIndex = _settings.IconStyle == IconStylePreference.CrispOutline ? 1 : 0;
            ConfirmDestructiveCheck.IsChecked = _settings.ConfirmDestructiveActions;
            AutoClearClipboardCheck.IsChecked = _settings.AutoClearClipboardSecrets;
            ClipboardSecondsBox.Text = _settings.ClipboardClearSeconds.ToString();

            EnableUpdateChecksCheck.IsChecked = _settings.EnableUpdateChecks;
            UpdateRepoBox.Text = _settings.UpdateRepository ?? string.Empty;
            InstalledVersionText.Text = $"Installed: v{GitHubUpdateChecker.GetCurrentVersionString(typeof(SettingsWindow).Assembly)}";

            try { UpdatePsExecValidation(); } catch { }
            try { UpdateOptionalToolValidations(); } catch { }
            try { UpdateRepoValidation(); } catch { }

            Loaded += (_, __) => UpdateConsoleIconSyncHintAsync();
        }

        private static void LogSettingsDiagnostic(string message)
        {
            try
            {
                var logDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "OpenCMTools");
                System.IO.Directory.CreateDirectory(logDir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(logDir, "opencmtools.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [SettingsWindow] {message}\r\n");
            }
            catch { }
        }

        private void UpdateConsoleIconSyncHintAsync()
        {
            var currentStyle = _settings.IconStyle;
            System.Threading.Tasks.Task.Run(() =>
            {
                bool outOfSync = false;
                try
                {
                    outOfSync = ConsoleIconSyncService.IsConsoleInstalledAndOutOfSync(currentStyle);
                }
                catch { }

                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        if (outOfSync)
                        {
                            IconStyleStatusText.Foreground = (Brush)(TryFindResource("WarningBrush") ?? Brushes.DarkOrange);
                            IconStyleStatusText.Text =
                                "MECM Console icons do not yet match your saved Icon Style. Click 'Apply to MECM Console' and restart the console to update tree and right-click icons.";
                        }
                        else
                        {
                            IconStyleStatusText.Foreground = (Brush)(TryFindResource("SecondaryTextBrush") ?? Brushes.Gray);
                            IconStyleStatusText.Text =
                                "Changes apply immediately to OpenCMTools windows. MECM Console tree and right-click icons update after restarting the console.";
                        }
                    }
                    catch { }
                });
            });
        }

        private void ApplyConsoleIcons_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var selectedStyle = IconStyleCombo.SelectedItem is IconStyleOption iconOpt
                    ? iconOpt.Value
                    : _settings.IconStyle;

                _settings.IconStyle = selectedStyle;
                _settingsService.Save(_settings);
                ThemeManager.SetIconStyle(selectedStyle);

                var sync = ConsoleIconSyncService.ApplyConsoleIconStyle(selectedStyle, this, allowElevationPrompt: true);
                ApplySyncStatusVisual(sync);

                if (sync.Status == ConsoleIconSyncStatus.Updated)
                {
                    _initialIconStyle = selectedStyle;
                    MessageBox.Show(this, sync.Message, "MECM Console Icons Updated", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else if (sync.Status == ConsoleIconSyncStatus.AlreadyUpToDate)
                {
                    _initialIconStyle = selectedStyle;
                    MessageBox.Show(this, sync.Message, "MECM Console Icons", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else if (sync.Status == ConsoleIconSyncStatus.Failed || sync.Status == ConsoleIconSyncStatus.SourceDllNotFound)
                {
                    MessageBox.Show(this, sync.Message, "MECM Console Icons", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    MessageBox.Show(this, sync.Message, "MECM Console Icons", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                LogSettingsDiagnostic($"ApplyConsoleIcons_Click error: {ex}");
                MessageBox.Show(this, $"Could not apply MECM Console icon style:\n\n{ex.Message}", "MECM Console Icons", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ApplySyncStatusVisual(ConsoleIconSyncResult sync)
        {
            IconStyleStatusText.Text = sync.Message;
            switch (sync.Status)
            {
                case ConsoleIconSyncStatus.Updated:
                case ConsoleIconSyncStatus.AlreadyUpToDate:
                    IconStyleStatusText.Foreground = (Brush)(TryFindResource("SuccessBrush") ?? Brushes.ForestGreen);
                    break;
                case ConsoleIconSyncStatus.CancelledByUser:
                case ConsoleIconSyncStatus.SourceDllNotFound:
                    IconStyleStatusText.Foreground = (Brush)(TryFindResource("WarningBrush") ?? Brushes.DarkOrange);
                    break;
                case ConsoleIconSyncStatus.Failed:
                    IconStyleStatusText.Foreground = (Brush)(TryFindResource("DangerBrush") ?? Brushes.Crimson);
                    break;
                default:
                    IconStyleStatusText.Foreground = (Brush)(TryFindResource("SecondaryTextBrush") ?? Brushes.Gray);
                    break;
            }
        }

        private void BrowsePsExec_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Sysinternals PsExec Executable",
                Filter = "PsExec Executable (PsExec*.exe)|PsExec*.exe|All Executables (*.exe)|*.exe"
            };
            if (dlg.ShowDialog(this) == true)
            {
                PsExecPathBox.Text = dlg.FileName;
            }
        }

        private void BrowseCmTrace_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Microsoft CMTrace Executable",
                Filter = "CMTrace (CMTrace.exe)|CMTrace.exe|All Executables (*.exe)|*.exe"
            };
            if (dlg.ShowDialog(this) == true) CmTracePathBox.Text = dlg.FileName;
        }

        private void BrowseOneTrace_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Microsoft OneTrace Executable",
                Filter = "OneTrace (OneTrace.exe)|OneTrace.exe|All Executables (*.exe)|*.exe"
            };
            if (dlg.ShowDialog(this) == true) OneTracePathBox.Text = dlg.FileName;
        }

        private void BrowseCmRcViewer_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select MECM Remote Control Viewer (CmRcViewer.exe)",
                Filter = "CmRcViewer (CmRcViewer.exe)|CmRcViewer.exe|All Executables (*.exe)|*.exe"
            };
            if (dlg.ShowDialog(this) == true) CmRcViewerPathBox.Text = dlg.FileName;
        }

        private void PsExecPathBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (PsExecStatusText != null) UpdatePsExecValidation();
        }

        private void OptionalTools_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (CmTraceStatusText != null && OneTraceStatusText != null && CmRcViewerStatusText != null)
            {
                UpdateOptionalToolValidations();
            }
        }

        private void UpdateRepoBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (UpdateRepoStatusText != null) UpdateRepoValidation();
        }

        private void UpdatePsExecValidation()
        {
            var validation = SettingsService.ValidatePsExecPath(PsExecPathBox.Text);
            ApplyValidationText(PsExecStatusText, validation);
        }

        private void UpdateOptionalToolValidations()
        {
            ApplyValidationText(CmTraceStatusText, ExternalToolLocator.ValidateOptionalTool(CmTracePathBox.Text, ExternalToolLocator.AutoDetectCmTracePath(), "CMTrace.exe", "CMTrace.exe"));
            ApplyValidationText(OneTraceStatusText, ExternalToolLocator.ValidateOptionalTool(OneTracePathBox.Text, ExternalToolLocator.AutoDetectOneTracePath(), "OneTrace.exe", "OneTrace.exe"));
            ApplyValidationText(CmRcViewerStatusText, ExternalToolLocator.ValidateOptionalTool(CmRcViewerPathBox.Text, ExternalToolLocator.AutoDetectCmRcViewerPath(), "CmRcViewer.exe", "CmRcViewer.exe"));
        }

        private void ApplyValidationText(System.Windows.Controls.TextBlock target, PsExecValidationResult validation)
        {
            target.Text = validation.Message;
            if (!validation.IsConfigured && !validation.IsValid)
            {
                target.Foreground = (Brush)(TryFindResource("SecondaryTextBrush") ?? Brushes.Gray);
            }
            else if (!validation.IsValid)
            {
                target.Foreground = (Brush)(TryFindResource("DangerBrush") ?? Brushes.Crimson);
            }
            else if (validation.IsWarning)
            {
                target.Foreground = (Brush)(TryFindResource("WarningBrush") ?? Brushes.DarkOrange);
            }
            else
            {
                target.Foreground = (Brush)(TryFindResource("SuccessBrush") ?? Brushes.ForestGreen);
            }
        }

        private void UpdateRepoValidation()
        {
            var buildDefault = GitHubUpdateChecker.GetBuildDefaultRepository(typeof(SettingsWindow).Assembly);
            var raw = UpdateRepoBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                UpdateRepoStatusText.Foreground = (Brush)(TryFindResource("SecondaryTextBrush") ?? Brushes.Gray);
                UpdateRepoStatusText.Text = string.IsNullOrWhiteSpace(buildDefault)
                    ? "No build-time default repository embedded (local build). Enter owner/repo or a GitHub URL to enable update checks."
                    : $"Using build-time default repository: github.com/{buildDefault}";
                return;
            }

            if (GitHubUpdateChecker.TryNormalizeRepository(raw, out var normalized))
            {
                UpdateRepoStatusText.Foreground = (Brush)(TryFindResource("SuccessBrush") ?? Brushes.ForestGreen);
                UpdateRepoStatusText.Text = $"Will check GitHub Releases at: https://github.com/{normalized}/releases";
            }
            else
            {
                UpdateRepoStatusText.Foreground = (Brush)(TryFindResource("DangerBrush") ?? Brushes.Crimson);
                UpdateRepoStatusText.Text = "Invalid format. Enter 'owner/repo' or a valid 'https://github.com/owner/repo' URL.";
            }
        }

        private void CheckUpdatesNow_Click(object sender, RoutedEventArgs e)
        {
            ApplyPendingUpdateSettings();
            _settingsService.Save(_settings);
            new UpdateCheckWindow(_settingsService, typeof(SettingsWindow).Assembly) { Owner = this }.ShowDialog();
        }

        private void ApplyPendingUpdateSettings()
        {
            _settings.EnableUpdateChecks = EnableUpdateChecksCheck.IsChecked == true;
            var rawRepo = UpdateRepoBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(rawRepo))
            {
                _settings.UpdateRepository = null;
            }
            else if (GitHubUpdateChecker.TryNormalizeRepository(rawRepo, out var normalized))
            {
                _settings.UpdateRepository = normalized;
            }
            else
            {
                _settings.UpdateRepository = rawRepo;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _settings.PsExecPath = PsExecPathBox.Text;
                _settings.PsExecRunAsSystem = PsExecSystemCheck.IsChecked == true;
                _settings.PsExecAcceptEula = PsExecEulaCheck.IsChecked == true;
                _settings.PsExecAdditionalArgs = PsExecArgsBox.Text ?? string.Empty;
                _settings.CmTracePath = CmTracePathBox.Text;
                _settings.OneTracePath = OneTracePathBox.Text;
                _settings.CmRcViewerPath = CmRcViewerPathBox.Text;

                if (TransportCombo.SelectedItem is RemoteTransportPreference tp) _settings.TransportPreference = tp;
                if (int.TryParse(TimeoutBox.Text, out var timeout)) _settings.ConnectionTimeoutSeconds = timeout;
                if (int.TryParse(ConcurrencyBox.Text, out var conc)) _settings.MaxConcurrentDevices = conc;
                _settings.DefaultSmsProviderServer = SmsServerBox.Text;
                _settings.DefaultSiteCode = SiteCodeBox.Text;
                _settings.EnableFastOfflineCheck = FastOfflineCheckBox.IsChecked == true;
                if (int.TryParse(OfflineTimeoutMsBox.Text, out var offlineMs)) _settings.OfflineCheckTimeoutMs = offlineMs;

                if (ThemeCombo.SelectedItem is AppThemePreference theme) _settings.Theme = theme;
                if (IconStyleCombo.SelectedItem is IconStyleOption iconOpt) _settings.IconStyle = iconOpt.Value;
                _settings.ConfirmDestructiveActions = ConfirmDestructiveCheck.IsChecked == true;
                _settings.AutoClearClipboardSecrets = AutoClearClipboardCheck.IsChecked == true;
                if (int.TryParse(ClipboardSecondsBox.Text, out var clipSec)) _settings.ClipboardClearSeconds = clipSec;

                ApplyPendingUpdateSettings();

                _settingsService.Save(_settings);

                var themeChanged = _settings.Theme != _initialTheme;
                var iconStyleChanged = _settings.IconStyle != _initialIconStyle;

                if (iconStyleChanged)
                {
                    var sync = ConsoleIconSyncService.ApplyConsoleIconStyle(_settings.IconStyle, this, allowElevationPrompt: true);
                    if (sync.Status == ConsoleIconSyncStatus.Updated)
                    {
                        MessageBox.Show(this, sync.Message, "MECM Console Icons Updated", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else if (sync.Status == ConsoleIconSyncStatus.Failed || sync.Status == ConsoleIconSyncStatus.SourceDllNotFound)
                    {
                        MessageBox.Show(this, sync.Message, "MECM Console Icons", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                // Defer live theme/icon updates onto Background priority AFTER SettingsWindow closes
                // so we never mutate ResourceDictionaries on a modal Window mid-Click / mid-Close.
                var savedTheme = _settings.Theme;
                var savedIconStyle = _settings.IconStyle;
                var closingWindow = this;
                if (themeChanged || iconStyleChanged)
                {
                    Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background,
                        new Action(() =>
                        {
                            try
                            {
                                if (themeChanged) ThemeManager.ApplyApplicationTheme(savedTheme, excludeWindow: closingWindow);
                                if (iconStyleChanged) ThemeManager.SetIconStyle(savedIconStyle);
                            }
                            catch (Exception ex)
                            {
                                LogSettingsDiagnostic($"Deferred appearance update error: {ex}");
                            }
                        }));
                }

                try
                {
                    DialogResult = true;
                }
                catch
                {
                    Close();
                }
            }
            catch (Exception ex)
            {
                LogSettingsDiagnostic($"Save_Click error: {ex}");
                MessageBox.Show(this, $"Could not save OpenCMTools Settings:\n\n{ex.Message}", "OpenCMTools Settings Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private sealed class IconStyleOption
        {
            public IconStyleOption(IconStylePreference value, string label)
            {
                Value = value;
                Label = label;
            }

            public IconStylePreference Value { get; }
            public string Label { get; }
            public override string ToString() => Label;
        }
    }
}
