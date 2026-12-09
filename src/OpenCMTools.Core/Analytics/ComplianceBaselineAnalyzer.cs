using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class ComplianceBaselineAnalyzer
    {
        private static readonly string[] Palette =
        {
            "#F56565", "#ED8936", "#ECC94B", "#805AD5", "#3182CE", "#38B2AC", "#E53E3E", "#DD6B20"
        };

        public static ComplianceBaselineScanResult Analyze(
            IEnumerable<ComplianceBaselineSummary> baselines,
            IEnumerable<ComplianceBaselineDeviceRow> deviceRows)
        {
            var baselineList = (baselines ?? Enumerable.Empty<ComplianceBaselineSummary>())
                .OrderByDescending(b => b.NonCompliantCount + b.ErrorCount)
                .ThenBy(b => b.BaselineName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var rows = (deviceRows ?? Enumerable.Empty<ComplianceBaselineDeviceRow>())
                .OrderBy(r => r.ComplianceState == "Error" ? 0 : (r.ComplianceState == "Non-Compliant" ? 1 : (r.ComplianceState == "Unknown" ? 2 : 3)))
                .ThenBy(r => r.BaselineName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var result = new ComplianceBaselineScanResult
            {
                Baselines = baselineList,
                DeviceRows = rows
            };

            result.ComplianceSlices = BuildComplianceSlices(rows, baselineList);
            result.BaselineNonComplianceSlices = BuildBaselineNonComplianceSlices(rows, baselineList);

            return result;
        }

        public static List<PieSliceData> BuildComplianceSlices(
            IEnumerable<ComplianceBaselineDeviceRow> rows,
            IEnumerable<ComplianceBaselineSummary>? fallbackBaselines = null)
        {
            var rowList = (rows ?? Enumerable.Empty<ComplianceBaselineDeviceRow>()).ToList();
            var baselineList = (fallbackBaselines ?? Enumerable.Empty<ComplianceBaselineSummary>()).ToList();

            int compliant = rowList.Count > 0 ? rowList.Count(r => r.ComplianceState == "Compliant") : baselineList.Sum(b => b.CompliantCount);
            int nonCompliant = rowList.Count > 0 ? rowList.Count(r => r.ComplianceState == "Non-Compliant") : baselineList.Sum(b => b.NonCompliantCount);
            int error = rowList.Count > 0 ? rowList.Count(r => r.ComplianceState == "Error") : baselineList.Sum(b => b.ErrorCount);
            int unknown = rowList.Count > 0 ? rowList.Count(r => r.ComplianceState == "Unknown") : baselineList.Sum(b => b.UnknownCount);

            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Compliant", Label = "Compliant", Value = compliant, ColorHex = "#48BB78" },
                new PieSliceData { Key = "Non-Compliant", Label = "Non-Compliant", Value = nonCompliant, ColorHex = "#F56565" },
                new PieSliceData { Key = "Error", Label = "Error", Value = error, ColorHex = "#ED8936" },
                new PieSliceData { Key = "Unknown", Label = "Unknown", Value = unknown, ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildBaselineNonComplianceSlices(
            IEnumerable<ComplianceBaselineDeviceRow> rows,
            IEnumerable<ComplianceBaselineSummary>? fallbackBaselines = null)
        {
            var rowList = (rows ?? Enumerable.Empty<ComplianceBaselineDeviceRow>()).ToList();
            var baselineList = (fallbackBaselines ?? Enumerable.Empty<ComplianceBaselineSummary>()).ToList();

            var nonCompByBaseline = rowList
                .Where(r => r.ComplianceState == "Non-Compliant" || r.ComplianceState == "Error")
                .GroupBy(r => string.IsNullOrWhiteSpace(r.BaselineName) ? "Unknown Baseline" : r.BaselineName, StringComparer.OrdinalIgnoreCase)
                .Select(g => new { Name = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .Take(8)
                .ToList();

            if (nonCompByBaseline.Count == 0 && baselineList.Count > 0)
            {
                nonCompByBaseline = baselineList
                    .Where(b => b.NonCompliantCount + b.ErrorCount > 0)
                    .Select(b => new { Name = b.BaselineName, Count = b.NonCompliantCount + b.ErrorCount })
                    .OrderByDescending(x => x.Count)
                    .Take(8)
                    .ToList();
            }

            return nonCompByBaseline
                .Select((x, idx) => new PieSliceData
                {
                    Key = x.Name,
                    Label = x.Name,
                    Value = x.Count,
                    ColorHex = Palette[idx % Palette.Length]
                })
                .ToList();
        }
    }
}
