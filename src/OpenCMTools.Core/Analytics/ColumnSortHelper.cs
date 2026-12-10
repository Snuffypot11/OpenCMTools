using System;
using System.Reflection;

namespace OpenCMTools.Core.Analytics
{
    public enum ColumnSortKind
    {
        Text,
        Numeric,
        Date,
        Generic
    }

    public sealed class ColumnSortLabels
    {
        public string AscendingLabel { get; set; } = "Sort Ascending";
        public string DescendingLabel { get; set; } = "Sort Descending";
    }

    /// <summary>
    /// Determines column sort types (Text, Numeric, Date, Generic) and produces
    /// human-friendly sort menu labels for DataGrid column headers.
    /// </summary>
    public static class ColumnSortHelper
    {
        public static ColumnSortKind InferSortKindFromFilterKind(ColumnFilterKind kind) => kind switch
        {
            ColumnFilterKind.TextAndValues => ColumnSortKind.Text,
            ColumnFilterKind.NumericRange => ColumnSortKind.Numeric,
            ColumnFilterKind.DateRange => ColumnSortKind.Date,
            _ => ColumnSortKind.Generic
        };

        public static ColumnSortKind InferSortKindFromType(Type? valueType)
        {
            if (valueType == null) return ColumnSortKind.Generic;

            var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;

            if (underlying == typeof(string))
            {
                return ColumnSortKind.Text;
            }

            if (underlying == typeof(DateTime) || underlying == typeof(DateTimeOffset))
            {
                return ColumnSortKind.Date;
            }

            if (underlying == typeof(byte) ||
                underlying == typeof(sbyte) ||
                underlying == typeof(short) ||
                underlying == typeof(ushort) ||
                underlying == typeof(int) ||
                underlying == typeof(uint) ||
                underlying == typeof(long) ||
                underlying == typeof(ulong) ||
                underlying == typeof(float) ||
                underlying == typeof(double) ||
                underlying == typeof(decimal))
            {
                return ColumnSortKind.Numeric;
            }

            return ColumnSortKind.Generic;
        }

        public static ColumnSortKind InferSortKindForProperty(Type? itemType, string? propertyPath)
        {
            if (itemType == null || string.IsNullOrWhiteSpace(propertyPath))
            {
                return ColumnSortKind.Generic;
            }

            Type currentType = itemType;
            var segments = propertyPath!.Split('.');
            foreach (var rawSegment in segments)
            {
                var segment = rawSegment.Trim();
                if (string.IsNullOrEmpty(segment)) return ColumnSortKind.Generic;

                int bracketIdx = segment.IndexOf('[');
                if (bracketIdx >= 0)
                {
                    segment = segment.Substring(0, bracketIdx);
                }

                var prop = currentType.GetProperty(segment, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop == null)
                {
                    return ColumnSortKind.Generic;
                }

                currentType = prop.PropertyType;
            }

            return InferSortKindFromType(currentType);
        }

        public static ColumnSortLabels GetSortLabels(ColumnSortKind kind) => kind switch
        {
            ColumnSortKind.Text => new ColumnSortLabels
            {
                AscendingLabel = "Sort A to Z",
                DescendingLabel = "Sort Z to A"
            },
            ColumnSortKind.Numeric => new ColumnSortLabels
            {
                AscendingLabel = "Sort Lowest to Highest",
                DescendingLabel = "Sort Highest to Lowest"
            },
            ColumnSortKind.Date => new ColumnSortLabels
            {
                AscendingLabel = "Sort Earliest to Latest",
                DescendingLabel = "Sort Latest to Earliest"
            },
            _ => new ColumnSortLabels
            {
                AscendingLabel = "Sort Ascending",
                DescendingLabel = "Sort Descending"
            }
        };
    }
}
