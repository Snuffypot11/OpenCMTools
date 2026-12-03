using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class CreateCollectionDialog : Window
    {
        public string CollectionName => NameBox.Text?.Trim() ?? string.Empty;
        public string LimitingCollectionId => (LimitingCollectionCombo.SelectedItem as SmsCollectionSummary)?.CollectionId ?? "SMS00001";
        public string Comment => CommentBox.Text?.Trim() ?? string.Empty;

        public CreateCollectionDialog(
            IEnumerable<SmsCollectionSummary> existingCollections,
            string targetFolderPath,
            OpenCMToolsSettings settings)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();

            var ordered = (existingCollections ?? Enumerable.Empty<SmsCollectionSummary>())
                .OrderBy(c => string.Equals(c.CollectionId, "SMS00001", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            LimitingCollectionCombo.ItemsSource = ordered;
            var allSystems = ordered.FirstOrDefault(c => string.Equals(c.CollectionId, "SMS00001", StringComparison.OrdinalIgnoreCase))
                             ?? ordered.FirstOrDefault();
            if (allSystems != null)
            {
                LimitingCollectionCombo.SelectedItem = allSystems;
            }

            FolderInfoText.Text = $"Target Folder: {targetFolderPath}";
            Loaded += (_, __) => NameBox.Focus();
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(CollectionName))
            {
                MessageBox.Show(this, "Enter a name for the new Device Collection.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                NameBox.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
