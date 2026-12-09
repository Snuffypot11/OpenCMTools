using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenCMTools.Core.Analytics
{
    public enum ColumnFilterKind
    {
        TextAndValues,
        NumericRange,
        DateRange
    }

    public sealed class NumericRangePreset
    {
        public string Label { get; set; } = string.Empty;
        public double? Min { get; set; }
        public double? Max { get; set; }
        public bool MinExclusive { get; set; }
        public bool MaxExclusive { get; set; }
    }

    public sealed class DateRangePreset
    {
        public string Label { get; set; } = string.Empty;
        public int? FromOffsetDays { get; set; }
        public int? ToOffsetDays { get; set; }
        public bool FromExclusive { get; set; }
        public bool ToExclusive { get; set; }
    }

    public sealed class ColumnFilterDefinition<T>
    {
        public string ColumnKey { get; set; } = string.Empty;
        public string HeaderText { get; set; } = string.Empty;
        public ColumnFilterKind Kind { get; set; } = ColumnFilterKind.TextAndValues;
        public Func<T, string?> TextSelector { get; set; } = _ => string.Empty;
        public Func<T, double?>? NumericSelector { get; set; }
        public Func<T, DateTime?>? DateSelector { get; set; }
        public bool AllowTextFilterOnNumeric { get; set; }
        public string? TextFilterLabel { get; set; }
        public string UnitSuffix { get; set; } = string.Empty;
        public double? HardMin { get; set; }
        public double? HardMax { get; set; }
        public List<NumericRangePreset> RangePresets { get; set; } = new List<NumericRangePreset>();
        public List<DateRangePreset> DatePresets { get; set; } = new List<DateRangePreset>();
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
        public bool MinExclusive { get; set; }
        public bool MaxExclusive { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public bool FromDateExclusive { get; set; }
        public bool ToDateExclusive { get; set; }
        public bool IncludeBlanksInRange { get; set; }

        public bool IsActive =>
            !string.IsNullOrWhiteSpace(ContainsText) ||
            SelectedValues.Count > 0 ||
            MinValue.HasValue ||
            MaxValue.HasValue ||
            FromDate.HasValue ||
            ToDate.HasValue;

        public string FormatSummary()
        {
            var parts = new List<string>();
            if (Kind == ColumnFilterKind.NumericRange && (MinValue.HasValue || MaxValue.HasValue))
            {
                var minStr = MinValue.HasValue ? $"{MinValue.Value.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix}" : string.Empty;
                var maxStr = MaxValue.HasValue ? $"{MaxValue.Value.ToString("0.##", CultureInfo.InvariantCulture)}{UnitSuffix}" : string.Empty;
                if (MinValue.HasValue && MaxValue.HasValue)
                {
                    if (!MinExclusive && !MaxExclusive && Math.Abs(MinValue.Value - MaxValue.Value) < 1e-9)
                    {
                        parts.Add($"{DisplayName} = {minStr}");
                    }
                    else if (!MinExclusive && !MaxExclusive)
                    {
                        parts.Add($"{DisplayName}: {minStr}-{maxStr}");
                    }
                    else
                    {
                        var minOp = MinExclusive ? ">" : ">=";
                        var maxOp = MaxExclusive ? "<" : "<=";
                        parts.Add($"{DisplayName}: {minOp}{minStr} & {maxOp}{maxStr}");
                    }
                }
                else if (MinValue.HasValue)
                {
                    parts.Add($"{DisplayName} {(MinExclusive ? ">" : ">=")} {minStr}");
                }
                else
                {
                    parts.Add($"{DisplayName} {(MaxExclusive ? "<" : "<=")} {maxStr}");
                }
            }

            if (Kind == ColumnFilterKind.DateRange && (FromDate.HasValue || ToDate.HasValue))
            {
                var fromStr = FromDate.HasValue ? FromDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
                var toStr = ToDate.HasValue ? ToDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
                if (FromDate.HasValue && ToDate.HasValue)
                {
                    if (!FromDateExclusive && !ToDateExclusive && FromDate.Value.Date == ToDate.Value.Date)
                    {
                        parts.Add($"{DisplayName} = {fromStr}");
                    }
                    else if (!FromDateExclusive && !ToDateExclusive)
                    {
                        parts.Add($"{DisplayName}: {fromStr} to {toStr}");
                    }
                    else
                    {
                        var fromOp = FromDateExclusive ? ">" : ">=";
                        var toOp = ToDateExclusive ? "<" : "<=";
                        parts.Add($"{DisplayName}: {fromOp}{fromStr} & {toOp}{toStr}");
                    }
                }
                else if (FromDate.HasValue)
                {
                    parts.Add($"{DisplayName} {(FromDateExclusive ? ">" : ">=")} {fromStr}");
                }
                else
                {
                    parts.Add($"{DisplayName} {(ToDateExclusive ? "<" : "<=")} {toStr}");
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
    /// numeric range filtering (exact &gt;/&gt;= and &lt;/&lt;= + presets), and date range filtering (Before/After/Between + presets).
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
                        if (crit.MinValue.HasValue)
                        {
                            if (crit.MinExclusive ? val.Value <= crit.MinValue.Value : val.Value < crit.MinValue.Value) return false;
                        }
                        if (crit.MaxValue.HasValue)
                        {
                            if (crit.MaxExclusive ? val.Value >= crit.MaxValue.Value : val.Value > crit.MaxValue.Value) return false;
                        }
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

            if (crit.Kind == ColumnFilterKind.DateRange)
            {
                if (crit.FromDate.HasValue || crit.ToDate.HasValue)
                {
                    var dt = def.DateSelector?.Invoke(row);
                    if (!dt.HasValue)
                    {
                        return crit.IncludeBlanksInRange;
                    }

                    var d = dt.Value.Date;
                    if (crit.FromDate.HasValue)
                    {
                        var f = crit.FromDate.Value.Date;
                        if (crit.FromDateExclusive ? d <= f : d < f) return false;
                    }
                    if (crit.ToDate.HasValue)
                    {
                        var t = crit.ToDate.Value.Date;
                        if (crit.ToDateExclusive ? d >= t : d > t) return false;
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

    public static class ColumnFilterPresets
    {
        public static List<DateRangePreset> OlderThanAgeDays() => new List<DateRangePreset>
        {
            new DateRangePreset { Label = "Older than 7d", ToOffsetDays = -7, ToExclusive = true },
            new DateRangePreset { Label = "Older than 14d", ToOffsetDays = -14, ToExclusive = true },
            new DateRangePreset { Label = "Older than 28d", ToOffsetDays = -28, ToExclusive = true },
            new DateRangePreset { Label = "Older than 90d", ToOffsetDays = -90, ToExclusive = true }
        };

        public static List<DateRangePreset> LapsExpiration() => new List<DateRangePreset>
        {
            new DateRangePreset { Label = "Expired", ToOffsetDays = 0, ToExclusive = true },
            new DateRangePreset { Label = "Next 7d", FromOffsetDays = 0, ToOffsetDays = 7 },
            new DateRangePreset { Label = "Next 14d", FromOffsetDays = 0, ToOffsetDays = 14 },
            new DateRangePreset { Label = "Next 30d", FromOffsetDays = 0, ToOffsetDays = 30 }
        };

        public static List<DateRangePreset> EosServicing() => new List<DateRangePreset>
        {
            new DateRangePreset { Label = "Past EOS", ToOffsetDays = 0, ToExclusive = true },
            new DateRangePreset { Label = "Next 90d", FromOffsetDays = 0, ToOffsetDays = 90 },
            new DateRangePreset { Label = "Next 180d", FromOffsetDays = 0, ToOffsetDays = 180 }
        };

        public static List<NumericRangePreset> MemoryGb() => new List<NumericRangePreset>
        {
            new NumericRangePreset { Label = "< 4 GB", Max = 4, MaxExclusive = true },
            new NumericRangePreset { Label = "4-8 GB", Min = 4, Max = 8 },
            new NumericRangePreset { Label = "8-16 GB", Min = 8, Max = 16 },
            new NumericRangePreset { Label = "16-32 GB", Min = 16, Max = 32 },
            new NumericRangePreset { Label = ">= 32 GB", Min = 32 }
        };

        public static List<NumericRangePreset> FreePercent() => new List<NumericRangePreset>
        {
            new NumericRangePreset { Label = "< 10%", Max = 10, MaxExclusive = true },
            new NumericRangePreset { Label = "< 20%", Max = 20, MaxExclusive = true },
            new NumericRangePreset { Label = "20-50%", Min = 20, Max = 50 },
            new NumericRangePreset { Label = ">= 50%", Min = 50 }
        };

        public static List<NumericRangePreset> DeploymentCompliancePercent() => new List<NumericRangePreset>
        {
            new NumericRangePreset { Label = "< 10%", Max = 10, MaxExclusive = true },
            new NumericRangePreset { Label = "< 20%", Max = 20, MaxExclusive = true },
            new NumericRangePreset { Label = "20-50%", Min = 20, Max = 50 },
            new NumericRangePreset { Label = "50-80%", Min = 50, Max = 80 },
            new NumericRangePreset { Label = "> 80%", Min = 80, MinExclusive = true },
            new NumericRangePreset { Label = "> 90%", Min = 90, MinExclusive = true },
            new NumericRangePreset { Label = "100%", Min = 100, Max = 100 }
        };
    }
}
