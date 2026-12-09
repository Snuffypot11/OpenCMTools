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
        private int _openChildPopupCount;

        public event Action<ColumnFilterCriterion?>? FilterApplied;
        public event Action? FilterCancelled;
        public event Action<bool>? KeepPopupOpenChanged;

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
            ResetChildPopupState();

            TitleText.Text = definition.HeaderText;
            ValidationText.Visibility = Visibility.Collapsed;
            ValidationText.Text = string.Empty;

            bool isNumeric = definition.Kind == ColumnFilterKind.NumericRange;
            bool isDate = definition.Kind == ColumnFilterKind.DateRange;
            RangeSection.Visibility = isNumeric ? Visibility.Visible : Visibility.Collapsed;
            DateSection.Visibility = isDate ? Visibility.Visible : Visibility.Collapsed;
            TextSection.Visibility = ((!isNumeric && !isDate) || (isNumeric && definition.AllowTextFilterOnNumeric)) ? Visibility.Visible : Visibility.Collapsed;
            ValuesSection.Visibility = (!isNumeric && !isDate) ? Visibility.Visible : Visibility.Collapsed;
            ModeHintText.Text = isNumeric ? "Range Filter" : (isDate ? "Date Filter" : "Column Filter");

            _suppressTextChanged = true;
            ContainsTextBox.Text = existingCriterion?.ContainsText ?? string.Empty;
            _suppressTextChanged = false;

            if (isNumeric)
            {
                var unit = string.IsNullOrWhiteSpace(_unitSuffix) ? string.Empty : $" ({_unitSuffix.Trim()})";
                MinLabelText.Text = $"Min{unit}";
                MaxLabelText.Text = $"Max{unit}";
                ContainsLabelText.Text = string.IsNullOrWhiteSpace(definition.TextFilterLabel) ? "Contains text" : definition.TextFilterLabel!;

                MinOpCombo.SelectedIndex = existingCriterion?.MinExclusive == true ? 1 : 0;
                MaxOpCombo.SelectedIndex = existingCriterion?.MaxExclusive == true ? 1 : 0;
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
                            MinOpCombo.SelectedIndex = preset.MinExclusive ? 1 : 0;
                            MaxOpCombo.SelectedIndex = preset.MaxExclusive ? 1 : 0;
                            ApplyCurrent();
                        };
                        PresetsPanel.Children.Add(btn);
                    }
                }

                _allValueItems.Clear();
                _visibleValueItems.Clear();
                ValuesList.ItemsSource = null;
            }
            else if (isDate)
            {
                FromDateOpCombo.SelectedIndex = existingCriterion?.FromDateExclusive == true ? 1 : 0;
                ToDateOpCombo.SelectedIndex = existingCriterion?.ToDateExclusive == true ? 1 : 0;
                FromDatePicker.SelectedDate = existingCriterion?.FromDate;
                if (!existingCriterion?.FromDate.HasValue ?? true) FromDatePicker.Text = string.Empty;
                ToDatePicker.SelectedDate = existingCriterion?.ToDate;
                if (!existingCriterion?.ToDate.HasValue ?? true) ToDatePicker.Text = string.Empty;
                IncludeBlankDatesCheck.IsChecked = existingCriterion?.IncludeBlanksInRange ?? false;

                bool hasDatePresets = definition.DatePresets != null && definition.DatePresets.Count > 0;
                DatePresetsHeaderText.Visibility = hasDatePresets ? Visibility.Visible : Visibility.Collapsed;
                DatePresetsPanel.Visibility = hasDatePresets ? Visibility.Visible : Visibility.Collapsed;

                DatePresetsPanel.Children.Clear();
                if (hasDatePresets)
                {
                    foreach (var preset in definition.DatePresets!)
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
                            var today = DateTime.Today;
                            FromDatePicker.SelectedDate = preset.FromOffsetDays.HasValue
                                ? today.AddDays(preset.FromOffsetDays.Value)
                                : (DateTime?)null;
                            if (!preset.FromOffsetDays.HasValue) FromDatePicker.Text = string.Empty;

                            ToDatePicker.SelectedDate = preset.ToOffsetDays.HasValue
                                ? today.AddDays(preset.ToOffsetDays.Value)
                                : (DateTime?)null;
                            if (!preset.ToOffsetDays.HasValue) ToDatePicker.Text = string.Empty;

                            FromDateOpCombo.SelectedIndex = preset.FromExclusive ? 1 : 0;
                            ToDateOpCombo.SelectedIndex = preset.ToExclusive ? 1 : 0;
                            ApplyCurrent();
                        };
                        DatePresetsPanel.Children.Add(btn);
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
                else if (_kind == ColumnFilterKind.DateRange)
                {
                    ToDatePicker.Focus();
                }
                else
                {
                    ContainsTextBox.Focus();
                    ContainsTextBox.SelectAll();
                }
            }));
        }

        private void ResetChildPopupState()
        {
            _openChildPopupCount = 0;
            KeepPopupOpenChanged?.Invoke(false);
        }

        private void OnChildPopupToggled(bool opened)
        {
            _openChildPopupCount = Math.Max(0, _openChildPopupCount + (opened ? 1 : -1));
            KeepPopupOpenChanged?.Invoke(_openChildPopupCount > 0);
        }

        private void ComboPopup_Opened(object? sender, EventArgs e) => OnChildPopupToggled(true);
        private void ComboPopup_Closed(object? sender, EventArgs e) => OnChildPopupToggled(false);
        private void CalendarPopup_Opened(object sender, RoutedEventArgs e) => OnChildPopupToggled(true);
        private void CalendarPopup_Closed(object sender, RoutedEventArgs e) => OnChildPopupToggled(false);

        private void ClearFromDate_Click(object sender, RoutedEventArgs e)
        {
            FromDatePicker.SelectedDate = null;
            FromDatePicker.Text = string.Empty;
        }

        private void ClearToDate_Click(object sender, RoutedEventArgs e)
        {
            ToDatePicker.SelectedDate = null;
            ToDatePicker.Text = string.Empty;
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

                bool minExclusive = MinOpCombo.SelectedIndex == 1;
                bool maxExclusive = MaxOpCombo.SelectedIndex == 1;

                if (minVal.HasValue && maxVal.HasValue)
                {
                    if (minVal.Value > maxVal.Value ||
                        (Math.Abs(minVal.Value - maxVal.Value) < 1e-9 && (minExclusive || maxExclusive)))
                    {
                        ShowValidation("Min bound cannot exceed or conflict with Max bound.");
                        return;
                    }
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
                    MinExclusive = minExclusive,
                    MaxExclusive = maxExclusive,
                    IncludeBlanksInRange = IncludeBlanksCheck.IsChecked == true,
                    ContainsText = TextSection.Visibility == Visibility.Visible ? containsText : string.Empty
                };

                FilterApplied?.Invoke(crit.IsActive ? crit : null);
                return;
            }

            if (_kind == ColumnFilterKind.DateRange)
            {
                if (!TryParseOptionalDate(FromDatePicker, out var fromDate, out var fromErr))
                {
                    ShowValidation($"From: {fromErr}");
                    return;
                }
                if (!TryParseOptionalDate(ToDatePicker, out var toDate, out var toErr))
                {
                    ShowValidation($"To: {toErr}");
                    return;
                }

                bool fromExclusive = FromDateOpCombo.SelectedIndex == 1;
                bool toExclusive = ToDateOpCombo.SelectedIndex == 1;

                if (fromDate.HasValue && toDate.HasValue)
                {
                    if (fromDate.Value.Date > toDate.Value.Date ||
                        (fromDate.Value.Date == toDate.Value.Date && (fromExclusive || toExclusive)))
                    {
                        ShowValidation("From date cannot be later than or conflict with To date.");
                        return;
                    }
                }

                var dateCrit = new ColumnFilterCriterion
                {
                    ColumnKey = _columnKey,
                    DisplayName = _headerText,
                    Kind = ColumnFilterKind.DateRange,
                    FromDate = fromDate?.Date,
                    ToDate = toDate?.Date,
                    FromDateExclusive = fromExclusive,
                    ToDateExclusive = toExclusive,
                    IncludeBlanksInRange = IncludeBlankDatesCheck.IsChecked == true
                };

                FilterApplied?.Invoke(dateCrit.IsActive ? dateCrit : null);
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

        private static bool TryParseOptionalDate(DatePicker picker, out DateTime? value, out string error)
        {
            error = string.Empty;
            var raw = picker.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                value = null;
                return true;
            }

            if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed) ||
                DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
            {
                value = parsed.Date;
                return true;
            }

            if (picker.SelectedDate.HasValue &&
                string.Equals(raw, picker.SelectedDate.Value.ToShortDateString(), StringComparison.OrdinalIgnoreCase))
            {
                value = picker.SelectedDate.Value.Date;
                return true;
            }

            value = null;
            error = $"'{raw}' is not a valid date.";
            return false;
        }
    }
}
