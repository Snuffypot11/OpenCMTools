using System;
using System.Collections.Generic;
using System.Linq;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    public static class DeploymentStatusAnalyzer
    {
        public static DeploymentFeatureType MapFeatureType(int featureType)
        {
            return featureType switch
            {
                1 => DeploymentFeatureType.Application,
                2 => DeploymentFeatureType.Package,
                7 => DeploymentFeatureType.TaskSequence,
                _ => DeploymentFeatureType.Other
            };
        }

        public static string MapIntent(int intent)
        {
            return intent switch
            {
                0 => "Required",
                1 => "Required",
                2 => "Available",
                3 => "Simulate",
                _ => "Standard"
            };
        }

        public static DeploymentStatusSnapshot Analyze(IEnumerable<DeploymentSummaryRow> deployments)
        {
            var list = (deployments ?? Enumerable.Empty<DeploymentSummaryRow>())
                .OrderByDescending(d => d.ErrorCount)
                .ThenBy(d => d.CompliancePercent)
                .ThenBy(d => d.SoftwareName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var snap = new DeploymentStatusSnapshot
            {
                Deployments = list,
                TypeSlices = BuildTypeSlices(list),
                HealthSlices = BuildHealthSlices(list)
            };

            return snap;
        }

        public static List<PieSliceData> BuildTypeSlices(IEnumerable<DeploymentSummaryRow> deployments)
        {
            var list = (deployments ?? Enumerable.Empty<DeploymentSummaryRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Application", Label = "Applications", Value = list.Count(d => d.FeatureType == DeploymentFeatureType.Application), ColorHex = "#3182CE" },
                new PieSliceData { Key = "Task Sequence", Label = "Task Sequences", Value = list.Count(d => d.FeatureType == DeploymentFeatureType.TaskSequence), ColorHex = "#805AD5" },
                new PieSliceData { Key = "Package", Label = "Packages", Value = list.Count(d => d.FeatureType == DeploymentFeatureType.Package), ColorHex = "#38B2AC" },
                new PieSliceData { Key = "Other", Label = "Other", Value = list.Count(d => d.FeatureType == DeploymentFeatureType.Other), ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<PieSliceData> BuildHealthSlices(IEnumerable<DeploymentSummaryRow> deployments)
        {
            var list = (deployments ?? Enumerable.Empty<DeploymentSummaryRow>()).ToList();
            return new List<PieSliceData>
            {
                new PieSliceData { Key = "Errors", Label = "Has Errors", Value = list.Count(d => d.HealthState == "Errors"), ColorHex = "#F56565" },
                new PieSliceData { Key = "In Progress", Label = "In Progress", Value = list.Count(d => d.HealthState == "In Progress"), ColorHex = "#ECC94B" },
                new PieSliceData { Key = "Healthy", Label = "100% Success", Value = list.Count(d => d.HealthState == "Healthy"), ColorHex = "#48BB78" },
                new PieSliceData { Key = "Pending / Unknown", Label = "Pending / Unknown", Value = list.Count(d => d.HealthState == "Pending / Unknown"), ColorHex = "#A0AEC0" }
            }.Where(s => s.Value > 0).ToList();
        }

        public static List<DeploymentSummaryRow> Filter(
            IEnumerable<DeploymentSummaryRow> deployments,
            string? typeFilter,
            string? healthFilter,
            string? searchText)
        {
            var query = deployments ?? Enumerable.Empty<DeploymentSummaryRow>();

            if (!string.IsNullOrWhiteSpace(typeFilter) && !string.Equals(typeFilter, "All", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(d => string.Equals(d.DeploymentTypeLabel, typeFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(healthFilter) && !string.Equals(healthFilter, "All", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(d => string.Equals(d.HealthState, healthFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var q = searchText!.Trim();
                query = query.Where(d =>
                    d.SoftwareName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    d.CollectionName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    d.DeploymentId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return query.ToList();
        }
    }
}
