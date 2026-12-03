using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class LapsPasswordWindow : Window
    {
        private sealed class LapsRowView
        {
            public string DeviceName { get; set; } = string.Empty;
            public string LapsType { get; set; } = string.Empty;
            public string AccountName { get; set; } = string.Empty;
            public string RawPassword { get; set; } = string.Empty;
            public bool IsEncrypted { get; set; }
            public string DisplayPassword { get; set; } = string.Empty;
            public DateTime? ExpirationTime { get; set; }
            public string ErrorMessage { get; set; } = string.Empty;
        }

        private readonly IReadOnlyList<TargetDevice> _devices;
        private readonly IActiveDirectoryClient _adClient;
        private readonly OpenCMToolsSettings _settings;
        private readonly ObservableCollection<DeviceErrorEntry> _errors = new ObservableCollection<DeviceErrorEntry>();
        private List<LapsRowView> _rows = new List<LapsRowView>();

        public LapsPasswordWindow(IReadOnlyList<TargetDevice> devices, IActiveDirectoryClient adClient, OpenCMToolsSettings settings)
        {
            InitializeComponent();
            _devices = devices;
            _adClient = adClient;
            _settings = settings;
            ThemeManager.ApplyTheme(this, settings.Theme);
            ErrorDrawer.Errors = _errors;
            Loaded += async (_, __) => await LoadAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

        private async Task LoadAsync()
        {
            _rows.Clear();
            foreach (var dev in _devices)
            {
                try
                {
                    var res = await _adClient.GetLapsPasswordAsync(dev.DisplayName);
                    _rows.Add(new LapsRowView
                    {
                        DeviceName = res.DeviceName,
                        LapsType = res.LapsType,
                        AccountName = res.AccountName,
                        RawPassword = res.Password,
                        IsEncrypted = res.IsEncrypted,
                        ExpirationTime = res.ExpirationTime,
                        ErrorMessage = res.ErrorMessage ?? string.Empty
                    });
                }
                catch (Exception ex)
                {
                    _errors.Add(new DeviceErrorEntry { Source = dev.DisplayName, Message = ex.Message, Details = ex.ToString() });
                }
            }
            RefreshMasking();
        }

        private void Reveal_Changed(object sender, RoutedEventArgs e) => RefreshMasking();

        private void RefreshMasking()
        {
            var selectedDevice = (LapsGrid.SelectedItem as LapsRowView)?.DeviceName;
            bool reveal = RevealCheck.IsChecked == true;
            foreach (var r in _rows)
            {
                if (r.IsEncrypted && string.IsNullOrEmpty(r.RawPassword))
                {
                    r.DisplayPassword = "Encrypted (Access Denied)";
                }
                else
                {
                    r.DisplayPassword = string.IsNullOrEmpty(r.RawPassword)
                        ? string.Empty
                        : (reveal ? r.RawPassword : "••••••••••••••••");
                }
            }
            LapsGrid.ItemsSource = null;
            LapsGrid.ItemsSource = _rows;
            if (_rows.Count > 0)
            {
                var match = !string.IsNullOrEmpty(selectedDevice)
                    ? _rows.Find(x => string.Equals(x.DeviceName, selectedDevice, StringComparison.OrdinalIgnoreCase))
                    : null;
                LapsGrid.SelectedItem = match ?? _rows[0];
            }
        }

        private async void CopyPassword_Click(object sender, RoutedEventArgs e)
        {
            if (!(LapsGrid.SelectedItem is LapsRowView row) || string.IsNullOrEmpty(row.RawPassword)) return;
            var copied = row.RawPassword;
            Clipboard.SetText(copied);

            CopyPasswordButton.Content = _settings.AutoClearClipboardSecrets
                ? $"Copied (clears in {_settings.ClipboardClearSeconds}s)"
                : "Copied!";
            _ = ResetCopyButtonLabelAsync();

            if (_settings.AutoClearClipboardSecrets)
            {
                await Task.Delay(TimeSpan.FromSeconds(_settings.ClipboardClearSeconds));
                try
                {
                    if (Clipboard.ContainsText() && Clipboard.GetText() == copied)
                    {
                        Clipboard.Clear();
                    }
                }
                catch { }
            }
        }

        private async Task ResetCopyButtonLabelAsync()
        {
            await Task.Delay(2500);
            CopyPasswordButton.Content = "Copy Selected Password";
        }
    }
}
