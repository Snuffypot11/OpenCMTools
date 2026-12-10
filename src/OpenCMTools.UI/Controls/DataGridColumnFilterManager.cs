using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Controls
{
    /// <summary>
    /// Attaches interactive Excel-style filter icons to DataGrid column headers and manages
    /// themed Popup editing, cumulative evaluation, and header status highlights.
    /// </summary>
    public sealed class DataGridColumnFilterManager<T> : IDataGridColumnFilterBridge
    {
        private readonly Dictionary<string, ColumnFilterDefinition<T>> _definitions = new Dictionary<string, ColumnFilterDefinition<T>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ColumnFilterCriterion> _criteria = new Dictionary<string, ColumnFilterCriterion>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ColumnFilterHeaderControl> _headers = new Dictionary<string, ColumnFilterHeaderControl>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<DataGridColumn, string> _columnToKey = new Dictionary<DataGridColumn, string>();
        private readonly Func<IEnumerable<T>> _getContextRows;
        private readonly Action _onFiltersChanged;
        private readonly AppThemePreference _theme;
        private readonly Popup _popup;
        private readonly ColumnFilterPopup _popupContent;

        private string? _activePopupColumnKey;

        public DataGridColumnFilterManager(
            DataGrid grid,
            IEnumerable<ColumnFilterDefinition<T>> definitions,
            Func<IEnumerable<T>> getContextRows,
            Action onFiltersChanged,
            AppThemePreference theme)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            _getContextRows = getContextRows ?? throw new ArgumentNullException(nameof(getContextRows));
            _onFiltersChanged = onFiltersChanged ?? throw new ArgumentNullException(nameof(onFiltersChanged));
            _theme = theme;

            _popupContent = new ColumnFilterPopup();
            _popup = new Popup
            {
                Child = _popupContent,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };

            _popupContent.FilterCancelled += () => _popup.IsOpen = false;
            _popupContent.FilterApplied += OnPopupFilterApplied;
            _popupContent.KeepPopupOpenChanged += keepOpen => _popup.StaysOpen = keepOpen;
            _popup.Closed += (_, __) => _popup.StaysOpen = false;

            foreach (var def in definitions ?? Enumerable.Empty<ColumnFilterDefinition<T>>())
            {
                if (string.IsNullOrWhiteSpace(def.ColumnKey) || string.IsNullOrWhiteSpace(def.HeaderText)) continue;
                _definitions[def.ColumnKey] = def;

                var column = grid.Columns.FirstOrDefault(c =>
                    string.Equals(c.Header?.ToString(), def.HeaderText, StringComparison.OrdinalIgnoreCase));
                if (column == null) continue;

                var headerControl = new ColumnFilterHeaderControl(def.ColumnKey, def.HeaderText);
                headerControl.FilterButtonClicked += OpenPopupForColumn;
                _headers[def.ColumnKey] = headerControl;
                _columnToKey[column] = def.ColumnKey;
                column.Header = headerControl;
            }

            DataGridHeaderSortHelper.SetFilterBridge(grid, this);
        }

        public AppThemePreference Theme => _theme;

        public bool HasActiveFilters => _criteria.Values.Any(c => c != null && c.IsActive);

        public List<T> ApplyFilters(IEnumerable<T> rows) =>
            ColumnFilterEngine.Apply(rows, _definitions, _criteria);

        public string GetActiveSummary() =>
            ColumnFilterEngine.BuildFilterSummary(_criteria.Values);

        public void ClearAll()
        {
            _criteria.Clear();
            RefreshHeaderIndicators();
        }

        public void RefreshHeaderIndicators()
        {
            foreach (var kv in _headers)
            {
                bool active = _criteria.TryGetValue(kv.Key, out var crit) && crit != null && crit.IsActive;
                kv.Value.SetFilterState(active, active ? crit!.FormatSummary() : null);
            }
        }

        public bool TryGetColumnInfo(DataGridColumn column, out string columnKey, out string headerText, out ColumnFilterKind filterKind, out bool hasActiveFilter)
        {
            if (column != null &&
                _columnToKey.TryGetValue(column, out var key) &&
                _definitions.TryGetValue(key, out var def))
            {
                columnKey = key;
                headerText = def.HeaderText;
                filterKind = def.Kind;
                hasActiveFilter = _criteria.TryGetValue(key, out var crit) && crit != null && crit.IsActive;
                return true;
            }

            columnKey = string.Empty;
            headerText = string.Empty;
            filterKind = ColumnFilterKind.TextAndValues;
            hasActiveFilter = false;
            return false;
        }

        public void OpenFilterPopup(FrameworkElement anchor, string columnKey) =>
            OpenPopupForColumn(anchor, columnKey);

        public void ClearColumnFilter(string columnKey)
        {
            if (string.IsNullOrWhiteSpace(columnKey)) return;
            if (_criteria.Remove(columnKey))
            {
                RefreshHeaderIndicators();
                _onFiltersChanged();
            }
        }

        private void OpenPopupForColumn(FrameworkElement anchor, string columnKey)
        {
            if (!_definitions.TryGetValue(columnKey, out var def)) return;

            _activePopupColumnKey = columnKey;
            var contextRows = ColumnFilterEngine.Apply(_getContextRows(), _definitions, _criteria, excludeColumnKey: columnKey);
            _criteria.TryGetValue(columnKey, out var existing);

            // Re-apply theme on Popup root so Light/Dark brushes resolve correctly even inside WinForms ElementHost
            ThemeManager.ApplyTheme(_popupContent, _theme);
            _popupContent.Load(def, contextRows, existing);

            _popup.PlacementTarget = anchor;
            _popup.IsOpen = true;
            _popupContent.FocusInitialInput();
        }

        private void OnPopupFilterApplied(ColumnFilterCriterion? criterion)
        {
            if (!string.IsNullOrEmpty(_activePopupColumnKey))
            {
                if (criterion == null || !criterion.IsActive)
                {
                    _criteria.Remove(_activePopupColumnKey!);
                }
                else
                {
                    _criteria[_activePopupColumnKey!] = criterion;
                }
            }

            _popup.IsOpen = false;
            RefreshHeaderIndicators();
            _onFiltersChanged();
        }
    }
}
