using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OpenCMTools.UI.Controls
{
    public partial class ColumnFilterHeaderControl : UserControl
    {
        public string ColumnKey { get; }
        public string HeaderText { get; }

        public event Action<FrameworkElement, string>? FilterButtonClicked;

        public ColumnFilterHeaderControl(string columnKey, string headerText)
        {
            InitializeComponent();
            ColumnKey = columnKey;
            HeaderText = headerText;
            TitleText.Text = headerText;
            SetFilterState(false, null);
        }

        public void SetFilterState(bool isActive, string? summary)
        {
            if (isActive)
            {
                FilterButton.SetResourceReference(Control.BackgroundProperty, "SelectionFillBrush");
                FilterButton.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                FilterIconPath.SetResourceReference(Shape.FillProperty, "AccentBrush");
                FilterButton.ToolTip = string.IsNullOrWhiteSpace(summary)
                    ? $"Filtered: {HeaderText}"
                    : $"Filtered: {summary}";
            }
            else
            {
                FilterButton.ClearValue(Control.BackgroundProperty);
                FilterButton.ClearValue(Border.BorderBrushProperty);
                FilterButton.Background = Brushes.Transparent;
                FilterButton.BorderBrush = Brushes.Transparent;
                FilterIconPath.SetResourceReference(Shape.FillProperty, "SecondaryTextBrush");
                FilterButton.ToolTip = $"Filter {HeaderText}";
            }
        }

        private void FilterButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            FilterButtonClicked?.Invoke(FilterButton, ColumnKey);
        }

        public override string ToString() => HeaderText;
    }
}
