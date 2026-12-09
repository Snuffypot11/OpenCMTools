using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenCMTools.Core.Analytics;

namespace OpenCMTools.UI.Controls
{
    public partial class ColumnFilterPopup : UserControl
    {
        private const int MaxDisplayedDistinctItems = 200;

        public sealed class DistinctValueCheckItem : INotifyPropertyChanged
        {
            private bool _isChecked;
            public event PropertyChangedEventHandler? PropertyChanged;

            public string Value { get; set; } = string.Empty;
            public int Count { get; set; }
            public string DisplayText => $"{Value} ({Count})";

            public bool IsChecked
            {
                get => _isChecked;
                set
                {
                    if (_isChecked == value) return;
                    _isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                }
            }
        }

        private string _columnKey = string.Empty;
        private string _headerText = string.Empty;
        private ColumnFilterKind _kind = ColumnFilterKind.TextAndValues;
        private string _unitSuffix = string.Empty;
        private double? _hardMin;
        private double? _hardMax;
        private List<DistinctValueCheckItem> _allValueItems = new List<DistinctValueCheckItem>();
        private List<DistinctValueCheckItem> _visibleValueItems = new List<DistinctValueCheckItem>();
        private bool _suppressTextChanged;

        public event Action<ColumnFilterCriterion?>? FilterApplied;
        public event Action? FilterCancelled;

        public ColumnFilterPopup()
        {
            InitializeComponent();
        }

        public void Load<T>(
            ColumnFilterDefinition<T> definition,
            IEnumerable<T> contextRows,
            ColumnFilterCriterion? existingCriterion)
        {
            _columnKey = definition.ColumnKey;
            _headerText = definition.HeaderText;
            _kind = definition.Kind;
            _unitSuffix = definition.UnitSuffix ?? string.Empty;
            _hardMin = definition.HardMin;
            _hardMax = definition.HardMax;

            TitleText.Text = definition.HeaderText;
            ValidationText.Visibility = Visibility.Collapsed;
            ValidationText.Text = string.Empty;

            bool isRange = definition.Kind == ColumnFilterKind.NumericRange;
            RangeSection.Visibility = isRange ? Visibility.Visible : Visibility.Collapsed;
            TextSection.Visibility = (!isRange || definition.AllowTextFilterOnNumeric) ? Visibility.Visible : Visibility.Collapsed;
            ValuesSection.Visibility = isRange ? Visibility.Collapsed : Visibility.Visible;
            ModeHintText.Text = isRange ? "Range Filter" : "Column Filter";

            _suppressTextChanged = true;
            ContainsTextBox.Text = existingCriterion?.ContainsText ?? string.Empty;
            _suppressTextChanged = false;

            if (isRange)
            {
                var unit = string.IsNullOrWhiteSpace(_unitSuffix) ? string.Empty : $" ({_unitSuffix.Trim()})";
                MinLabelText.Text = $"Min{unit}";
                MaxLabelText.Text = $"Max{unit}";
                ContainsLabelText.Text = string.IsNullOrWhiteSpace(definition.TextFilterLabel) ? "Contains text" : definition.TextFilterLabel!;

                MinTextBox.Text = existingCriterion?.MinValue.HasValue == true
                    ? existingCriterion!.MinValue!.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    : string.Empty;
                MaxTextBox.Text = existingCriterion?.MaxValue.HasValue == true
                    ? existingCriterion!.MaxValue!.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    : string.Empty;
                IncludeBlanksCheck.IsChecked = existingCriterion?.IncludeBlanksInRange ?? false;

                bool hasPresets = definition.RangePresets != null && definition.RangePresets.Count > 0;
                PresetsHeaderText.Visibility = hasPresets ? Visibility.Visible : Visibility.Collapsed;
                PresetsPanel.Visibility = hasPresets ? Visibility.Visible : Visibility.Collapsed;

                PresetsPanel.Children.Clear();
                if (hasPresets)
                {
                    foreach (var preset in definition.RangePresets!)
                    {
                        var btn = new Button
                        {
                            Content = preset.Label,
                            Margin = new Thickness(0, 0, 5, 5),
                            Padding = new Thickness(7, 2, 7, 2),
                            MinHeight = 22,
                            FontSize = 11
                        };
                        btn.SetResourceReference(StyleProperty, "StandardButton");
                        btn.Click += (_, __) =>
                        {
                            MinTextBox.Text = preset.Min.HasValue ? preset.Min.Value.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
                            MaxTextBox.Text = preset.Max.HasValue ? preset.Max.Value.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
                            ApplyCurrent();
                        };
                        PresetsPanel.Children.Add(btn);
                    }
                }

                _allValueItems.Clear();
                _visibleValueItems.Clear();
                ValuesList.ItemsSource = null;
            }
            else
            {
                ContainsLabelText.Text = "Search / contains text";
                var distinct = ColumnFilterEngine.GetDistinctValueCounts(contextRows, definition);
                var selectedSet = existingCriterion?.SelectedValues;
                bool hasSubset = selectedSet != null && selectedSet.Count > 0;

                _allValueItems = distinct.Select(d => new DistinctValueCheckItem
                {
                    Value = d.Value,
                    Count = d.Count,
                    IsChecked = !hasSubset || selectedSet!.Contains(d.Value)
                }).ToList();

                RefreshVisibleValueItems();
            }
        }

        public void FocusInitialInput()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_kind == ColumnFilterKind.NumericRange)
                {
                    MinTextBox.Focus();
                    MinTextBox.SelectAll();
                }
                else
                {
                    ContainsTextBox.Focus();
                    ContainsTextBox.SelectAll();
                }
            }));
        }

        private void RefreshVisibleValueItems()
        {
            var term = ContainsTextBox.Text?.Trim() ?? string.Empty;
            var filtered = string.IsNullOrEmpty(term)
                ? _allValueItems
                : _allValueItems.Where(i => i.Value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (filtered.Count > MaxDisplayedDistinctItems)
            {
                _visibleValueItems = filtered.Take(MaxDisplayedDistinctItems).ToList();
                OverflowHintText.Text = $"Showing first {MaxDisplayedDistinctItems} of {filtered.Count} matching values.";
                OverflowHintText.Visibility = Visibility.Visible;
            }
            else
            {
                _visibleValueItems = filtered;
                OverflowHintText.Visibility = Visibility.Collapsed;
            }

            ValuesList.ItemsSource = _visibleValueItems;
        }

        private void ContainsTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextChanged || _kind != ColumnFilterKind.TextAndValues) return;
            RefreshVisibleValueItems();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _visibleValueItems) item.IsChecked = true;
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _visibleValueItems) item.IsChecked = false;
        }

        private void Apply_Click(object sender, RoutedEventArgs e) => ApplyCurrent();

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            ValidationText.Visibility = Visibility.Collapsed;
            FilterApplied?.Invoke(null);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => FilterCancelled?.Invoke();

        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ApplyCurrent();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                FilterCancelled?.Invoke();
            }
        }

        private void ApplyCurrent()
        {
            ValidationText.Visibility = Visibility.Collapsed;
            ValidationText.Text = string.Empty;

            var containsText = ContainsTextBox.Text?.Trim() ?? string.Empty;

            if (_kind == ColumnFilterKind.NumericRange)
            {
                if (!TryParseOptionalDouble(MinTextBox.Text, out var minVal, out var minErr))
                {
                    ShowValidation($"Min: {minErr}");
                    return;
                }
                if (!TryParseOptionalDouble(MaxTextBox.Text, out var maxVal, out var maxErr))
                {
                    ShowValidation($"Max: {maxErr}");
                    return;
                }
                if (minVal.HasValue && maxVal.HasValue && minVal.Value > maxVal.Value)
                {
                    ShowValidation("Min value cannot be greater than Max value.");
                    return;
                }

                if (_hardMin.HasValue && ((minVal.HasValue && minVal.Value < _hardMin.Value) || (maxVal.HasValue && maxVal.Value < _hardMin.Value)))
                {
                    ShowValidation($"Values cannot be less than {_hardMin.Value.ToString("0.##", CultureInfo.InvariantCulture)}{_unitSuffix}.");
                    return;
                }
                if (_hardMax.HasValue && ((minVal.HasValue && minVal.Value > _hardMax.Value) || (maxVal.HasValue && maxVal.Value > _hardMax.Value)))
                {
                    ShowValidation($"Values cannot be greater than {_hardMax.Value.ToString("0.##", CultureInfo.InvariantCulture)}{_unitSuffix}.");
                    return;
                }

                var crit = new ColumnFilterCriterion
                {
                    ColumnKey = _columnKey,
                    DisplayName = _headerText,
                    Kind = ColumnFilterKind.NumericRange,
                    UnitSuffix = _unitSuffix,
                    MinValue = minVal,
                    MaxValue = maxVal,
                    IncludeBlanksInRange = IncludeBlanksCheck.IsChecked == true,
                    ContainsText = TextSection.Visibility == Visibility.Visible ? containsText : string.Empty
                };

                FilterApplied?.Invoke(crit.IsActive ? crit : null);
                return;
            }

            // TextAndValues
            int checkedCount = _allValueItems.Count(i => i.IsChecked);
            if (_allValueItems.Count > 0 && checkedCount == 0 && string.IsNullOrEmpty(containsText))
            {
                ShowValidation("Select at least one value, enter filter text, or click Clear.");
                return;
            }

            var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_allValueItems.Count > 0 && checkedCount > 0 && checkedCount < _allValueItems.Count)
            {
                foreach (var item in _allValueItems.Where(i => i.IsChecked))
                {
                    selected.Add(item.Value);
                }
            }

            var textCrit = new ColumnFilterCriterion
            {
                ColumnKey = _columnKey,
                DisplayName = _headerText,
                Kind = ColumnFilterKind.TextAndValues,
                ContainsText = containsText,
                SelectedValues = selected
            };

            FilterApplied?.Invoke(textCrit.IsActive ? textCrit : null);
        }

        private void ShowValidation(string message)
        {
            ValidationText.Text = message;
            ValidationText.Visibility = Visibility.Visible;
        }

        private static bool TryParseOptionalDouble(string? raw, out double? value, out string error)
        {
            error = string.Empty;
            value = null;
            if (string.IsNullOrWhiteSpace(raw)) return true;

            var trimmed = raw!.Trim();
            if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
            {
                value = parsed;
                return true;
            }

            error = $"'{trimmed}' is not a valid number.";
            return false;
        }
    }
}
