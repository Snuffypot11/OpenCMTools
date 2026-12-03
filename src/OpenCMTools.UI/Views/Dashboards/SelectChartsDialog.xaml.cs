using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Dashboards
{
    public partial class SelectChartsDialog : Window
    {
        private readonly Dictionary<HardwareAuditDimension, CheckBox> _boxes = new Dictionary<HardwareAuditDimension, CheckBox>();
        private readonly Dictionary<Office365AuditDimension, CheckBox> _o365Boxes = new Dictionary<Office365AuditDimension, CheckBox>();
        private readonly bool _isOffice365Mode;

        public List<HardwareAuditDimension> SelectedDimensions { get; private set; } = new List<HardwareAuditDimension>();
        public List<Office365AuditDimension> SelectedOffice365Dimensions { get; private set; } = new List<Office365AuditDimension>();

        public SelectChartsDialog(IEnumerable<HardwareAuditDimension> currentlySelected, OpenCMToolsSettings settings)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();
            _isOffice365Mode = false;

            var selectedSet = new HashSet<HardwareAuditDimension>(currentlySelected ?? Enumerable.Empty<HardwareAuditDimension>());
            SelectedDimensions = selectedSet.ToList();

            foreach (HardwareAuditDimension dim in Enum.GetValues(typeof(HardwareAuditDimension)))
            {
                var cb = new CheckBox
                {
                    Content = HardwareFirmwareAnalyzer.GetDimensionDisplayName(dim),
                    IsChecked = selectedSet.Contains(dim),
                    Margin = new Thickness(0, 4, 0, 4)
                };
                _boxes[dim] = cb;
                CheckboxesPanel.Children.Add(cb);
            }
        }

        public SelectChartsDialog(IEnumerable<Office365AuditDimension> currentlySelected, OpenCMToolsSettings settings)
        {
            ThemeManager.ApplyTheme(this, settings.Theme);
            InitializeComponent();
            _isOffice365Mode = true;
            SubtitleText.Text = "Choose which Microsoft 365 Apps breakdown charts appear above the results table.";

            var selectedSet = new HashSet<Office365AuditDimension>(currentlySelected ?? Enumerable.Empty<Office365AuditDimension>());
            SelectedOffice365Dimensions = selectedSet.ToList();

            foreach (Office365AuditDimension dim in Enum.GetValues(typeof(Office365AuditDimension)))
            {
                var cb = new CheckBox
                {
                    Content = Office365AppsAnalyzer.GetDimensionDisplayName(dim),
                    IsChecked = selectedSet.Contains(dim),
                    Margin = new Thickness(0, 4, 0, 4)
                };
                _o365Boxes[dim] = cb;
                CheckboxesPanel.Children.Add(cb);
            }
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (_isOffice365Mode)
            {
                var chosen = _o365Boxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
                if (chosen.Count == 0)
                {
                    MessageBox.Show(this, "Select at least one chart to display.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                SelectedOffice365Dimensions = chosen;
            }
            else
            {
                var chosen = _boxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
                if (chosen.Count == 0)
                {
                    MessageBox.Show(this, "Select at least one chart to display.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                SelectedDimensions = chosen;
            }
            DialogResult = true;
            Close();
        }
    }
}
