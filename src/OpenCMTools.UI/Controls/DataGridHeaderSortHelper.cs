using System;
using System.Collections;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Controls
{
    public interface IDataGridColumnFilterBridge
    {
        AppThemePreference Theme { get; }
        bool TryGetColumnInfo(DataGridColumn column, out string columnKey, out string headerText, out ColumnFilterKind filterKind, out bool hasActiveFilter);
        void OpenFilterPopup(FrameworkElement anchor, string columnKey);
        void ClearColumnFilter(string columnKey);
    }

    /// <summary>
    /// Replaces DataGrid row context menus when right-clicking column headers with type-aware
    /// Sort options (A-Z/Z-A, Lowest-Highest, Earliest-Latest), Clear Sort, and optional
    /// per-column Filter actions when integrated with DataGridColumnFilterManager.
    /// Also preserves active column sorting when dashboards rebind ItemsSource after filtering.
    /// </summary>
    public static class DataGridHeaderSortHelper
    {
        private sealed class ActiveSortState
        {
            public string SortMemberPath { get; set; } = string.Empty;
            public ListSortDirection Direction { get; set; }
        }

        public static readonly DependencyProperty EnableHeaderContextMenuProperty =
            DependencyProperty.RegisterAttached(
                "EnableHeaderContextMenu",
                typeof(bool),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(false, OnEnableHeaderContextMenuChanged));

        public static readonly DependencyProperty FilterBridgeProperty =
            DependencyProperty.RegisterAttached(
                "FilterBridge",
                typeof(IDataGridColumnFilterBridge),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(null));

        private static readonly DependencyProperty ActiveSortStateProperty =
            DependencyProperty.RegisterAttached(
                "ActiveSortState",
                typeof(ActiveSortState),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(null));

        private static readonly DependencyProperty IsGridHookedProperty =
            DependencyProperty.RegisterAttached(
                "IsGridHooked",
                typeof(bool),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(false));

        private static readonly DependencyProperty IsApplyingSortProperty =
            DependencyProperty.RegisterAttached(
                "IsApplyingSort",
                typeof(bool),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(false));

        private static readonly DependencyProperty ObservedItemsSourceProperty =
            DependencyProperty.RegisterAttached(
                "ObservedItemsSource",
                typeof(object),
                typeof(DataGridHeaderSortHelper),
                new PropertyMetadata(null, OnObservedItemsSourceChanged));

        public static bool GetEnableHeaderContextMenu(DependencyObject obj) =>
            (bool)obj.GetValue(EnableHeaderContextMenuProperty);

        public static void SetEnableHeaderContextMenu(DependencyObject obj, bool value) =>
            obj.SetValue(EnableHeaderContextMenuProperty, value);

        public static IDataGridColumnFilterBridge? GetFilterBridge(DependencyObject obj) =>
            (IDataGridColumnFilterBridge?)obj.GetValue(FilterBridgeProperty);

        public static void SetFilterBridge(DependencyObject obj, IDataGridColumnFilterBridge? value) =>
            obj.SetValue(FilterBridgeProperty, value);

        private static void OnEnableHeaderContextMenuChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not DataGridColumnHeader header) return;

            header.ContextMenuOpening -= OnHeaderContextMenuOpening;
            header.Loaded -= OnHeaderLoaded;

            if ((bool)e.NewValue)
            {
                // Assigning a ContextMenu directly on DataGridColumnHeader stops WPF ContextMenuService
                // from walking up to DataGrid.ContextMenu (which holds device/row actions).
                if (header.ContextMenu == null)
                {
                    header.ContextMenu = new ContextMenu();
                }

                header.ContextMenuOpening += OnHeaderContextMenuOpening;
                header.Loaded += OnHeaderLoaded;

                if (header.IsLoaded)
                {
                    EnsureParentGridHooked(header);
                }
            }
        }

        private static void OnHeaderLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is DataGridColumnHeader header)
            {
                EnsureParentGridHooked(header);
            }
        }

        private static void EnsureParentGridHooked(DependencyObject child)
        {
            var grid = FindVisualParent<DataGrid>(child);
            if (grid != null)
            {
                EnsureGridHooks(grid);
            }
        }

        private static void EnsureGridHooks(DataGrid grid)
        {
            if ((bool)grid.GetValue(IsGridHookedProperty)) return;
            grid.SetValue(IsGridHookedProperty, true);

            grid.Sorting += OnGridSorting;
            grid.ContextMenuOpening += OnGridContextMenuOpening;

            BindingOperations.SetBinding(grid, ObservedItemsSourceProperty, new Binding
            {
                Source = grid,
                Path = new PropertyPath(ItemsControl.ItemsSourceProperty),
                Mode = BindingMode.OneWay
            });
        }

        private static void OnObservedItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is DataGrid grid && e.NewValue != null)
            {
                ReapplyActiveSortIfNeeded(grid);
            }
        }

        private static void OnGridContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            if (FindVisualParent<DataGridColumnHeader>(dep) != null ||
                FindVisualParent<DataGridColumnHeadersPresenter>(dep) != null)
            {
                // Never allow a DataGrid's row context menu to open on the header strip
                e.Handled = true;
            }
        }

        private static void OnGridSorting(object sender, DataGridSortingEventArgs e)
        {
            if (sender is not DataGrid grid) return;
            grid.Dispatcher.BeginInvoke(
                new Action(() => SyncActiveSortFromGrid(grid)),
                DispatcherPriority.Loaded);
        }

        private static void SyncActiveSortFromGrid(DataGrid grid)
        {
            if ((bool)grid.GetValue(IsApplyingSortProperty)) return;

            var sortedCol = grid.Columns.FirstOrDefault(c => c.SortDirection.HasValue);
            if (sortedCol != null && sortedCol.SortDirection.HasValue)
            {
                var path = ResolveSortMemberPath(sortedCol);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    grid.SetValue(ActiveSortStateProperty, new ActiveSortState
                    {
                        SortMemberPath = path!,
                        Direction = sortedCol.SortDirection.Value
                    });
                    return;
                }
            }

            if (grid.Items.SortDescriptions.Count > 0)
            {
                var sd = grid.Items.SortDescriptions[0];
                grid.SetValue(ActiveSortStateProperty, new ActiveSortState
                {
                    SortMemberPath = sd.PropertyName,
                    Direction = sd.Direction
                });
            }
            else
            {
                grid.SetValue(ActiveSortStateProperty, null);
            }
        }

        private static void ReapplyActiveSortIfNeeded(DataGrid grid)
        {
            if ((bool)grid.GetValue(IsApplyingSortProperty)) return;
            if (grid.ItemsSource == null) return;
            if (grid.Items.SortDescriptions.Count > 0) return;

            if (grid.GetValue(ActiveSortStateProperty) is not ActiveSortState state ||
                string.IsNullOrWhiteSpace(state.SortMemberPath))
            {
                return;
            }

            var col = grid.Columns.FirstOrDefault(c =>
                c.Visibility == Visibility.Visible &&
                c.CanUserSort &&
                string.Equals(ResolveSortMemberPath(c), state.SortMemberPath, StringComparison.OrdinalIgnoreCase));

            if (col != null)
            {
                ApplySort(grid, col, state.SortMemberPath, state.Direction);
            }
        }

        private static void OnHeaderContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            // Stop bubbling to DataGrid.ContextMenuOpening immediately so row menus never appear on headers.
            e.Handled = true;

            if (sender is not DataGridColumnHeader header) return;

            var column = header.Column;
            var grid = FindVisualParent<DataGrid>(header);
            if (column == null || grid == null) return;

            EnsureGridHooks(grid);

            var sortMemberPath = ResolveSortMemberPath(column);
            bool canSort = grid.CanUserSortColumns &&
                           column.CanUserSort &&
                           !string.IsNullOrWhiteSpace(sortMemberPath);

            var bridge = GetFilterBridge(grid);
            string columnKey = string.Empty;
            string headerText = column.Header?.ToString()?.Trim() ?? string.Empty;
            var filterKind = ColumnFilterKind.TextAndValues;
            bool hasActiveFilter = false;
            bool hasFilterDef = bridge != null &&
                                bridge.TryGetColumnInfo(column, out columnKey, out headerText, out filterKind, out hasActiveFilter);

            if (!canSort && !hasFilterDef)
            {
                return;
            }

            var menu = header.ContextMenu ??= new ContextMenu();
            menu.Items.Clear();

            var theme = bridge?.Theme ?? (ThemeManager.CurrentIsDark ? AppThemePreference.Dark : AppThemePreference.Light);
            ThemeManager.ApplyTheme(menu, theme);

            if (canSort)
            {
                ColumnSortKind sortKind;
                if (hasFilterDef)
                {
                    sortKind = ColumnSortHelper.InferSortKindFromFilterKind(filterKind);
                }
                else
                {
                    var itemType = InferCollectionItemType(grid.ItemsSource);
                    sortKind = ColumnSortHelper.InferSortKindForProperty(itemType, sortMemberPath);
                }

                var labels = ColumnSortHelper.GetSortLabels(sortKind);
                var currentDir = ResolveCurrentColumnSortDirection(grid, column, sortMemberPath!);

                var ascItem = new MenuItem
                {
                    Header = labels.AscendingLabel,
                    IsCheckable = false,
                    IsChecked = currentDir == ListSortDirection.Ascending
                };
                ascItem.Click += (_, __) => ApplySort(grid, column, sortMemberPath!, ListSortDirection.Ascending);
                menu.Items.Add(ascItem);

                var descItem = new MenuItem
                {
                    Header = labels.DescendingLabel,
                    IsCheckable = false,
                    IsChecked = currentDir == ListSortDirection.Descending
                };
                descItem.Click += (_, __) => ApplySort(grid, column, sortMemberPath!, ListSortDirection.Descending);
                menu.Items.Add(descItem);

                bool hasAnySort = grid.Items.SortDescriptions.Count > 0 ||
                                  grid.Columns.Any(c => c.SortDirection.HasValue);
                var clearSortItem = new MenuItem
                {
                    Header = "Clear Sort",
                    IsEnabled = hasAnySort
                };
                clearSortItem.Click += (_, __) => ClearSort(grid);
                menu.Items.Add(clearSortItem);
            }

            if (hasFilterDef && bridge != null)
            {
                if (canSort)
                {
                    menu.Items.Add(new Separator());
                }

                var displayName = string.IsNullOrWhiteSpace(headerText) ? "Column" : headerText;

                var filterItem = new MenuItem
                {
                    Header = $"Filter \"{displayName}\"..."
                };
                filterItem.Click += (_, __) => bridge.OpenFilterPopup(header, columnKey);
                menu.Items.Add(filterItem);

                var clearFilterItem = new MenuItem
                {
                    Header = $"Clear Filter on \"{displayName}\"",
                    IsEnabled = hasActiveFilter
                };
                clearFilterItem.Click += (_, __) => bridge.ClearColumnFilter(columnKey);
                menu.Items.Add(clearFilterItem);
            }

            menu.PlacementTarget = header;
            menu.Placement = (e.CursorLeft < 0 && e.CursorTop < 0)
                ? PlacementMode.Bottom
                : PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private static void ApplySort(DataGrid grid, DataGridColumn column, string sortMemberPath, ListSortDirection direction)
        {
            grid.SetValue(IsApplyingSortProperty, true);
            try
            {
                grid.SetValue(ActiveSortStateProperty, new ActiveSortState
                {
                    SortMemberPath = sortMemberPath,
                    Direction = direction
                });

                foreach (var col in grid.Columns)
                {
                    col.SortDirection = null;
                }

                grid.Items.SortDescriptions.Clear();
                grid.Items.SortDescriptions.Add(new SortDescription(sortMemberPath, direction));
                column.SortDirection = direction;
                grid.Items.Refresh();
            }
            finally
            {
                grid.SetValue(IsApplyingSortProperty, false);
            }
        }

        private static void ClearSort(DataGrid grid)
        {
            grid.SetValue(IsApplyingSortProperty, true);
            try
            {
                grid.SetValue(ActiveSortStateProperty, null);

                foreach (var col in grid.Columns)
                {
                    col.SortDirection = null;
                }

                grid.Items.SortDescriptions.Clear();
                grid.Items.Refresh();
            }
            finally
            {
                grid.SetValue(IsApplyingSortProperty, false);
            }
        }

        private static ListSortDirection? ResolveCurrentColumnSortDirection(DataGrid grid, DataGridColumn column, string sortMemberPath)
        {
            if (column.SortDirection.HasValue)
            {
                return column.SortDirection.Value;
            }

            foreach (var sd in grid.Items.SortDescriptions)
            {
                if (string.Equals(sd.PropertyName, sortMemberPath, StringComparison.OrdinalIgnoreCase))
                {
                    return sd.Direction;
                }
            }

            return null;
        }

        private static string? ResolveSortMemberPath(DataGridColumn column)
        {
            if (!string.IsNullOrWhiteSpace(column.SortMemberPath))
            {
                return column.SortMemberPath.Trim();
            }

            if (column is DataGridBoundColumn bound && bound.Binding is Binding binding && binding.Path != null)
            {
                var path = binding.Path.Path;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    return path.Trim();
                }
            }

            return null;
        }

        private static Type? InferCollectionItemType(IEnumerable? source)
        {
            if (source == null) return null;

            var srcType = source.GetType();
            if (srcType.IsArray)
            {
                return srcType.GetElementType();
            }

            foreach (var iface in srcType.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IEnumerable<>))
                {
                    var arg = iface.GetGenericArguments()[0];
                    if (arg != typeof(object))
                    {
                        return arg;
                    }
                }
            }

            foreach (var item in source)
            {
                if (item != null)
                {
                    return item.GetType();
                }
            }

            return null;
        }

        private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
        {
            var current = child;
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                current = (current is Visual || current is Visual3D)
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }
    }
}
