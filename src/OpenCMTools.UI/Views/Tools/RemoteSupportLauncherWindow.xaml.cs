using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using OpenCMTools.Connectors.Services;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class RemoteSupportLauncherWindow : Window
    {
        private readonly TargetDevice _device;
        private readonly RemoteSupportService _supportService;
        private readonly SettingsService _settingsService;
        private OpenCMToolsSettings _settings;
        private readonly string? _smsServer;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();

        private string? _cmRcViewerPath;
        private List<RemoteUserSessionInfo> _sessions = new List<RemoteUserSessionInfo>();

        public RemoteSupportLauncherWindow(
            TargetDevice device,
            RemoteSupportService supportService,
            SettingsService settingsService,
            OpenCMToolsSettings settings,
            string? smsServer = null)
        {
            InitializeComponent();
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _supportService = supportService ?? new RemoteSupportService();
            _settingsService = settingsService ?? new SettingsService();
            _settings = settings;
            _smsServer = smsServer;

            ThemeManager.ApplyTheme(this, settings.Theme);
            ErrorDrawer.Errors = _errors;
            Title = $"Remote Support Launcher - {_device.DisplayName}";
            HeaderTitleText.Text = $"Remote Support Launcher — {_device.DisplayName}";

            RefreshLauncherAvailability();
            Loaded += async (_, __) => await LoadSessionsAsync();
        }

        private void RefreshLauncherAvailability()
        {
            _cmRcViewerPath = ExternalToolLocator.ResolveCmRcViewerPath(_settings);
            if (!string.IsNullOrWhiteSpace(_cmRcViewerPath))
            {
                MecmRcStatusText.Text = $"MECM Remote Control detected: {_cmRcViewerPath}";
            }
            else
            {
                MecmRcStatusText.Text = "MECM Remote Control (CmRcViewer.exe) was not auto-detected. Install the MECM Console or configure its path in OpenCMTools Settings → External Tools.";
            }
        }

        private async Task LoadSessionsAsync()
        {
            StatusText.Text = $"Querying interactive sessions on {_device.DisplayName}...";
            _errors.Clear();
            try
            {
                var found = await _supportService.GetSessionsAsync(_device);
                _sessions = found.ToList();
                SessionsGrid.ItemsSource = _sessions;
                if (_sessions.Count > 0)
                {
                    SessionsGrid.SelectedIndex = 0;
                }
                int active = _sessions.Count(s => string.Equals(s.State, "Active", StringComparison.OrdinalIgnoreCase));
                int disc = _sessions.Count(s => string.Equals(s.State, "Disconnected", StringComparison.OrdinalIgnoreCase));
                StatusText.Text = _sessions.Count == 0
                    ? "No active or disconnected user sessions found."
                    : $"{_sessions.Count} session(s) ({active} Active, {disc} Disconnected)";
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                StatusText.Text = "Failed to enumerate user sessions.";
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadSessionsAsync();

        private void ShadowConsent_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            NoConsentWarningBanner.Visibility = ShadowConsentCheck.IsChecked == true
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void LaunchMecmRc_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_cmRcViewerPath))
            {
                var res = MessageBox.Show(this,
                    "CmRcViewer.exe was not auto-detected on this machine.\n\nWould you like to open OpenCMTools Settings → External Tools to locate CmRcViewer.exe?",
                    "MECM Remote Control Not Found",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (res == MessageBoxResult.Yes && new SettingsWindow(_settingsService) { Owner = this }.ShowDialog() == true)
                {
                    _settings = _settingsService.Load();
                    RefreshLauncherAvailability();
                }
                if (string.IsNullOrWhiteSpace(_cmRcViewerPath)) return;
            }

            try
            {
                RemoteSupportService.LaunchMecmRemoteControl(_cmRcViewerPath!, _device, _smsServer);
                StatusText.Text = $"Launched MECM Remote Control for {_device.DisplayName}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not launch MECM Remote Control:\n\n{ex.Message}", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LaunchRdp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RemoteSupportService.LaunchRdp(_device);
                StatusText.Text = $"Launched Remote Desktop (RDP) for {_device.DisplayName}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not launch Remote Desktop:\n\n{ex.Message}", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LaunchShadow_Click(object sender, RoutedEventArgs e)
        {
            if (!(SessionsGrid.SelectedItem is RemoteUserSessionInfo session))
            {
                MessageBox.Show(this, "Select a user session in the table below before launching RDP Shadow.", "No Session Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool allowControl = ShadowControlCheck.IsChecked == true;
            bool requireConsent = ShadowConsentCheck.IsChecked == true;

            if (!requireConsent)
            {
                var confirm = MessageBox.Show(this,
                    $"You are about to shadow session {session.SessionId} ({session.FullUserName}) on {_device.DisplayName} WITHOUT a user consent prompt (/noConsentPrompt).\n\n" +
                    "Please make sure you have informed the signed-in user before connecting.\n\nContinue?",
                    "Confirm Shadow Without User Consent",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;
            }

            try
            {
                RemoteSupportService.LaunchRdpShadow(_device, session.SessionId, allowControl, requireConsent);
                StatusText.Text = $"Launched RDP Shadow for session {session.SessionId} ({session.FullUserName}).";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not launch RDP Shadow:\n\n{ex.Message}", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SendMessage_Click(object sender, RoutedEventArgs e)
        {
            var session = SessionsGrid.SelectedItem as RemoteUserSessionInfo;
            if (session == null)
            {
                MessageBox.Show(this, "Select a user session to send a message to.", "No Session Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new SendNotificationWindow(1, _settings) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            try
            {
                await _supportService.SendSessionMessageAsync(_device, session.SessionId, "IT Support Notification", dlg.NotificationMessage, dlg.DisplaySeconds);
                StatusText.Text = $"Sent message to {session.FullUserName} (Session {session.SessionId}).";
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                MessageBox.Show(this, $"Failed to send message:\n\n{ex.Message}", "Send Message Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DisconnectSession_Click(object sender, RoutedEventArgs e)
        {
            if (!(SessionsGrid.SelectedItem is RemoteUserSessionInfo session))
            {
                MessageBox.Show(this, "Select a session to disconnect.", "No Session Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                $"Disconnect session {session.SessionId} ({session.FullUserName}) on {_device.DisplayName}?\n\nThe user's running applications will remain open in a disconnected state.",
                "Confirm Disconnect Session",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                await _supportService.DisconnectSessionAsync(_device, session.SessionId);
                StatusText.Text = $"Disconnected session {session.SessionId} ({session.FullUserName}).";
                await LoadSessionsAsync();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                MessageBox.Show(this, $"Failed to disconnect session:\n\n{ex.Message}", "Disconnect Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void LogoffSession_Click(object sender, RoutedEventArgs e)
        {
            if (!(SessionsGrid.SelectedItem is RemoteUserSessionInfo session))
            {
                MessageBox.Show(this, "Select a session to log off.", "No Session Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                $"Force LOG OFF session {session.SessionId} ({session.FullUserName}) on {_device.DisplayName}?\n\nAny unsaved work in that user session will be lost.",
                "Confirm Log Off Session",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                await _supportService.LogoffSessionAsync(_device, session.SessionId);
                StatusText.Text = $"Logged off session {session.SessionId} ({session.FullUserName}).";
                await LoadSessionsAsync();
            }
            catch (Exception ex)
            {
                _errors.Add(new DeviceErrorEntry { Source = _device.DisplayName, Message = ex.Message, Details = ex.ToString() });
                MessageBox.Show(this, $"Failed to log off session:\n\n{ex.Message}", "Log Off Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
