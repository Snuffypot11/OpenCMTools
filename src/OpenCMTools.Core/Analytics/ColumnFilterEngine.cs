using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenCMTools.Core.Analytics
{
    public enum ColumnFilterKind
    {
        TextAndValues,
        NumericRange
    }

    public sealed class NumericRangePreset
    {
        public string Label { get; set; } = string.Empty;
        public double? Min { get; set; }
        public double? Max { get; set; }
    }

    public sealed class ColumnFilterDefinition<T>
    {
        public string ColumnKey { get; set; } = string.Empty;
        public string HeaderText { get; set; } = string.Empty;
        public ColumnFilterKind Kind { get; set; } = ColumnFilterKind.TextAndValues;
        public Func<T, string?> TextSelector { get; set; } = _ => string.Empty;
        public Func<T, double?>? NumericSelector { get; set; }
        public bool AllowTextFilterOnNumeric { get; set; }
        public string? TextFilterLabel { get; set; }
        public string UnitSuffix { get; set; } = string.Empty;
        public double? HardMin { get; set; }
        public double? HardMax { get; set; }
        public List<NumericRangePreset> RangePresets { get; set; } = new List<NumericRangePreset>();
    }

    public sealed class ColumnFilterCriterion
    {
        public string ColumnKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public ColumnFilterKind Kind { get; set; } = ColumnFilterKind.TextAndValues;
        public string UnitSuffix { get; set; } = string.Empty;
        public string ContainsText { get; set; } = string.Empty;
        public HashSet<string> SelectedValues { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public double? MinValue { get; set; }
        public double? MaxValue { get; set; }
        public bool IncludeBlanksInRange { get; set; }

        public bool IsActive =>
            !string.IsNullOrWhiteSpace(ContainsText) ||
            SelectedValues.Count > 0 ||
            MinValue.HasValue ||
            MaxValue.HasValue;

        public string FormatSummary()
        {
            var parts = new List<string>();
            if (Kind == ColumnFilterKind.NumericRange && (MinValue.HasValue || MaxValue.HasValue))
            {
                var minStr = MinValue.HasValue ? $"{MinValue.Value.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix}" : string.Empty;
                var maxStr = MaxValue.HasValue ? $"{MaxValue.Value.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix}" : string.Empty;
                if (MinValue.HasValue && MaxValue.HasValue)
                {
                    parts.Add($"{DisplayName}: {minStr}-{maxStr}");
                }
                else if (MinValue.HasValue)
                {
                    parts.Add($"{DisplayName} >= {minStr}");
                }
                else
                {
                    parts.Add($"{DisplayName} <= {maxStr}");
                }
            }

            if (SelectedValues.Count > 0)
            {
                var ordered = SelectedValues.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).Take(2).ToList();
                var preview = SelectedValues.Count <= 2
                    ? string.Join(", ", ordered)
                    : $"{string.Join(", ", ordered)} (+{SelectedValues.Count - 2})";
                parts.Add($"{DisplayName}={preview}");
            }

            if (!string.IsNullOrWhiteSpace(ContainsText))
            {
                parts.Add($"{DisplayName} contains \"{ContainsText.Trim()}\"");
            }

            return string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Reusable Excel-style per-column filtering engine supporting text contains, multi-select distinct values,
    /// and numeric range filtering (min/max + presets) across any dashboard table model.
    /// </summary>
    public static class ColumnFilterEngine
    {
        public const string BlankDisplayValue = "(Blank)";

        public static string NormalizeValueText(string? raw) =>
            string.IsNullOrWhiteSpace(raw) ? BlankDisplayValue : raw!.Trim();

        public static List<T> Apply<T>(
            IEnumerable<T> rows,
            IReadOnlyDictionary<string, ColumnFilterDefinition<T>> definitions,
            IReadOnlyDictionary<string, ColumnFilterCriterion> criteria,
            string? excludeColumnKey = null)
        {
            var input = rows ?? Enumerable.Empty<T>();
            if (definitions == null || criteria == null || criteria.Count == 0)
            {
                return input.ToList();
            }

            var active = new List<(ColumnFilterDefinition<T> Def, ColumnFilterCriterion Crit)>();
            foreach (var kv in criteria)
            {
                if (!string.IsNullOrEmpty(excludeColumnKey) &&
                    string.Equals(kv.Key, excludeColumnKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (kv.Value == null || !kv.Value.IsActive) continue;
                if (definitions.TryGetValue(kv.Key, out var def))
                {
                    active.Add((def, kv.Value));
                }
            }

            if (active.Count == 0)
            {
                return input.ToList();
            }

            var result = new List<T>();
            foreach (var row in input)
            {
                bool matchesAll = true;
                for (int i = 0; i < active.Count; i++)
                {
                    if (!MatchesSingleCriterion(row, active[i].Def, active[i].Crit))
                    {
                        matchesAll = false;
                        break;
                    }
                }

                if (matchesAll)
                {
                    result.Add(row);
                }
            }

            return result;
        }

        private static bool MatchesSingleCriterion<T>(T row, ColumnFilterDefinition<T> def, ColumnFilterCriterion crit)
        {
            if (crit.Kind == ColumnFilterKind.NumericRange)
            {
                if (crit.MinValue.HasValue || crit.MaxValue.HasValue)
                {
                    var val = def.NumericSelector?.Invoke(row);
                    if (!val.HasValue)
                    {
                        if (!crit.IncludeBlanksInRange) return false;
                    }
                    else
                    {
                        if (crit.MinValue.HasValue && val.Value < crit.MinValue.Value) return false;
                        if (crit.MaxValue.HasValue && val.Value > crit.MaxValue.Value) return false;
                    }
                }

                if (!string.IsNullOrWhiteSpace(crit.ContainsText))
                {
                    var txt = def.TextSelector?.Invoke(row) ?? string.Empty;
                    if (txt.IndexOf(crit.ContainsText.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return false;
                    }
                }

                return true;
            }

            // TextAndValues
            var textVal = def.TextSelector?.Invoke(row);
            if (crit.SelectedValues.Count > 0)
            {
                var normalized = NormalizeValueText(textVal);
                if (!crit.SelectedValues.Contains(normalized))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(crit.ContainsText))
            {
                var raw = textVal ?? string.Empty;
                if (raw.IndexOf(crit.ContainsText.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }

            return true;
        }

        public static List<(string Value, int Count)> GetDistinctValueCounts<T>(
            IEnumerable<T> rows,
            ColumnFilterDefinition<T> def)
        {
            if (rows == null || def == null) return new List<(string Value, int Count)>();

            var counts = new Dictionary<string, (string Display, int Count)>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var norm = NormalizeValueText(def.TextSelector?.Invoke(row));
                if (counts.TryGetValue(norm, out var existing))
                {
                    counts[norm] = (existing.Display, existing.Count + 1);
                }
                else
                {
                    counts[norm] = (norm, 1);
                }
            }

            return counts.Values
                .OrderBy(v => string.Equals(v.Display, BlankDisplayValue, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(v => v.Display, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string BuildFilterSummary(IEnumerable<ColumnFilterCriterion>? criteria)
        {
            if (criteria == null) return string.Empty;
            var parts = criteria
                .Where(c => c != null && c.IsActive)
                .Select(c => c.FormatSummary())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            return string.Join(" AND ", parts);
        }
    }
}
