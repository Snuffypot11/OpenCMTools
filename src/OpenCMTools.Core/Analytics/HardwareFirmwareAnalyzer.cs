using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Classifies hardware/firmware inventory records (SMBIOS chassis types, VM heuristics,
    /// CPU/Memory/Baseboard/Storage capacities &amp; free space, UEFI/SecureBoot/TPM status),
    /// builds pie chart slices for user-selected dimensions, and applies single or cumulative Nested Filtering.
    /// </summary>
    public static class HardwareFirmwareAnalyzer
    {
        private static readonly string[] Palette =
        {
            "#2196F3", "#EF4444", "#10B981", "#F59E0B",
            "#8B5CF6", "#EC4899", "#14B8A6", "#6366F1",
            "#F97316", "#64748B"
        };

        private static readonly HashSet<string> BaseboardPlaceholders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "To be filled by O.E.M.",
            "Default string",
            "None",
            "Not Applicable",
            "N/A",
            "Base Board",
            "System Board"
        };

        public static string GetDimensionDisplayName(HardwareAuditDimension dimension) => dimension switch
        {
            HardwareAuditDimension.Chassis => "Chassis",
            HardwareAuditDimension.Manufacturer => "Manufacturer",
            HardwareAuditDimension.Model => "Model",
            HardwareAuditDimension.Cpu => "CPU",
            HardwareAuditDimension.MemoryCapacity => "Memory Capacity",
            HardwareAuditDimension.Baseboard => "Baseboard",
            HardwareAuditDimension.StorageCapacity => "Storage Capacity",
            HardwareAuditDimension.StorageFreeHealth => "Storage Free %",
            HardwareAuditDimension.UefiStatus => "UEFI Status",
            HardwareAuditDimension.SecureBootStatus => "Secure Boot Status",
            HardwareAuditDimension.TpmStatus => "TPM Status",
            HardwareAuditDimension.BiosVersion => "BIOS Version",
            HardwareAuditDimension.OsVersion => "OS Version",
            _ => dimension.ToString()
        };

        public static string GetDimensionValue(HardwareFirmwareAuditRow row, HardwareAuditDimension dimension)
        {
            var raw = dimension switch
            {
                HardwareAuditDimension.Chassis => row.ChassisType,
                HardwareAuditDimension.Manufacturer => row.Manufacturer,
                HardwareAuditDimension.Model => row.Model,
                HardwareAuditDimension.Cpu => row.Cpu,
                HardwareAuditDimension.MemoryCapacity => FormatMemoryCapacityBucket(row.MemoryGb),
                HardwareAuditDimension.Baseboard => row.Baseboard,
                HardwareAuditDimension.StorageCapacity => FormatStorageCapacityBucket(row.TotalStorageGb),
                HardwareAuditDimension.StorageFreeHealth => FormatStorageFreeBucket(row.StorageFreePercent),
                HardwareAuditDimension.UefiStatus => row.UefiStatus,
                HardwareAuditDimension.SecureBootStatus => row.SecureBootStatus,
                HardwareAuditDimension.TpmStatus => row.TpmStatus,
                HardwareAuditDimension.BiosVersion => row.BiosVersion,
                HardwareAuditDimension.OsVersion => row.OsVersion,
                _ => "Unknown"
            };
            return string.IsNullOrWhiteSpace(raw) ? "Unknown" : raw.Trim();
        }

        public static string NormalizeCpuName(IEnumerable<string>? cpuNames)
        {
            if (cpuNames == null) return "Unknown";
            var cleaned = new List<string>();
            foreach (var raw in cpuNames)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var collapsed = Regex.Replace(raw!.Trim(), @"\s+", " ");
                if (!string.IsNullOrEmpty(collapsed))
                {
                    cleaned.Add(collapsed);
                }
            }

            if (cleaned.Count == 0) return "Unknown";
            if (cleaned.Count == 1) return cleaned[0];

            var distinct = cleaned.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinct.Count == 1)
            {
                return $"{cleaned.Count}x {distinct[0]}";
            }

            return string.Join(", ", distinct);
        }

        public static string NormalizeBaseboard(string? product, string? model, string? manufacturer)
        {
            static string? Clean(string? candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate)) return null;
                var trimmed = Regex.Replace(candidate!.Trim(), @"\s+", " ");
                return BaseboardPlaceholders.Contains(trimmed) ? null : trimmed;
            }

            return Clean(product) ?? Clean(model) ?? Clean(manufacturer) ?? "Unknown";
        }

        public static string FormatMemoryCapacityBucket(double? memoryGb)
        {
            if (!memoryGb.HasValue || memoryGb.Value <= 0) return "Unknown";
            var gb = memoryGb.Value;
            if (gb < 3.5) return "< 4 GB";
            if (gb < 5.0) return "4 GB";
            if (gb < 7.0) return "6 GB";
            if (gb < 9.0) return "8 GB";
            if (gb < 13.0) return "12 GB";
            if (gb < 17.0) return "16 GB";
            if (gb < 25.5) return "24 GB";
            if (gb < 34.0) return "32 GB";
            if (gb < 50.0) return "48 GB";
            if (gb < 66.0) return "64 GB";
            return "> 64 GB";
        }

        public static string FormatStorageCapacityBucket(double? totalStorageGb)
        {
            if (!totalStorageGb.HasValue || totalStorageGb.Value <= 0) return "Unknown";
            var gb = totalStorageGb.Value;
            if (gb < 100.0) return "< 100 GB";
            if (gb < 220.0) return "~128 GB";
            if (gb < 450.0) return "~256 GB";
            if (gb < 900.0) return "~512 GB";
            if (gb < 1800.0) return "~1 TB";
            return "2 TB+";
        }

        public static string FormatStorageFreeBucket(double? minFreePercent)
        {
            if (!minFreePercent.HasValue) return "Unknown";
            var pct = minFreePercent.Value;
            if (pct < 10.0) return "Critical (< 10%)";
            if (pct < 20.0) return "Low (10-20%)";
            if (pct < 40.0) return "Moderate (20-40%)";
            return "Healthy (>= 40%)";
        }

        public static void PopulateStorageMetrics(HardwareFirmwareAuditRow row, IEnumerable<HardwareStorageDriveInfo>? drives)
        {
            if (row == null) return;
            var valid = (drives ?? Enumerable.Empty<HardwareStorageDriveInfo>())
                .Where(d => d != null && d.CapacityGb > 0)
                .OrderBy(d => d.DriveLetter, StringComparer.OrdinalIgnoreCase)
                .ToList();

            row.StorageDrives = valid;
            if (valid.Count == 0)
            {
                row.TotalStorageGb = null;
                row.StorageSummary = "Unknown";
                row.StorageFreePercent = null;
                row.StorageFreeDisplay = "Unknown";
                return;
            }

            row.TotalStorageGb = Math.Round(valid.Sum(d => d.CapacityGb), 1);
            row.StorageSummary = string.Join(", ", valid.Select(d => $"{d.DriveLetter} {d.CapacityGb:0.#} GB"));
            row.StorageFreePercent = Math.Round(valid.Min(d => d.FreePercent), 1);
            row.StorageFreeDisplay = valid.Count == 1
                ? $"{valid[0].FreePercent:0.#}%"
                : string.Join(", ", valid.Select(d => $"{d.DriveLetter} {d.FreePercent:0.#}%"));
        }

        public static string MapChassisType(IEnumerable<int>? chassisCodes, string? manufacturer, string? model)
        {
            if (IsVirtualMachine(manufacturer, model))
            {
                return "VirtualMachine";
            }

            if (chassisCodes != null)
            {
                foreach (var code in chassisCodes)
                {
                    switch (code)
                    {
                        case 8:
                        case 9:
                        case 10:
                        case 11:
                        case 12:
                        case 14:
                        case 18:
                        case 21:
                        case 31:
                            return "Laptop";
                        case 30:
                        case 32:
                            return "Tablet";
                        case 13:
                            return "AllInOne";
                        case 3:
                        case 4:
                        case 5:
                        case 6:
                        case 7:
                        case 15:
                        case 16:
                        case 35:
                        case 36:
                            return "Desktop";
                        case 17:
                        case 23:
                        case 25:
                        case 28:
                        case 29:
                            return "Server";
                    }
                }
            }

            return "Unknown";
        }

        public static bool IsVirtualMachine(string? manufacturer, string? model)
        {
            var combined = $"{manufacturer} {model}";
            if (string.IsNullOrWhiteSpace(combined)) return false;

            return combined.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("VMware", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("QEMU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("KVM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("Xen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("Bochs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("Parallels", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   combined.IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string NormalizeManufacturer(string? manufacturer)
        {
            if (string.IsNullOrWhiteSpace(manufacturer)) return "Unknown";
            var m = manufacturer!.Trim();
            if (m.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) return "Microsoft";
            if (m.StartsWith("Dell", StringComparison.OrdinalIgnoreCase)) return "Dell";
            if (m.StartsWith("HP", StringComparison.OrdinalIgnoreCase) || m.StartsWith("Hewlett", StringComparison.OrdinalIgnoreCase)) return "HP";
            if (m.StartsWith("Lenovo", StringComparison.OrdinalIgnoreCase)) return "Lenovo";
            if (m.StartsWith("VMware", StringComparison.OrdinalIgnoreCase)) return "VMware";
            if (m.StartsWith("Apple", StringComparison.OrdinalIgnoreCase)) return "Apple";
            if (m.StartsWith("ASUS", StringComparison.OrdinalIgnoreCase)) return "ASUS";
            if (m.StartsWith("Acer", StringComparison.OrdinalIgnoreCase)) return "Acer";
            return m;
        }

        public static List<PieSliceData> BuildSlices(
            IEnumerable<HardwareFirmwareAuditRow> rows,
            HardwareAuditDimension dimension,
            int maxNamedSlices = 8)
        {
            var groups = (rows ?? Enumerable.Empty<HardwareFirmwareAuditRow>())
                .GroupBy(r => GetDimensionValue(r, dimension), StringComparer.OrdinalIgnoreCase)
                .Select(g => new { Value = g.First() != null ? GetDimensionValue(g.First(), dimension) : g.Key, Count = g.Count() })
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Value, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var slices = new List<PieSliceData>();
            int limit = Math.Max(1, maxNamedSlices);

            for (int i = 0; i < groups.Count && i < limit; i++)
            {
                var g = groups[i];
                slices.Add(new PieSliceData
                {
                    Key = g.Value,
                    Label = g.Value,
                    Value = g.Count,
                    ColorHex = PickColor(dimension, g.Value, i)
                });
            }

            if (groups.Count > limit)
            {
                var otherCount = groups.Skip(limit).Sum(g => g.Count);
                slices.Add(new PieSliceData
                {
                    Key = "__OTHER__",
                    Label = $"Other ({groups.Count - limit})",
                    Value = otherCount,
                    ColorHex = "#94A3B8"
                });
            }

            return slices;
        }

        public static List<HardwareFirmwareAuditRow> ApplyFilters(
            IEnumerable<HardwareFirmwareAuditRow> allRows,
            IDictionary<HardwareAuditDimension, string> activeFilters,
            int maxNamedSlices = 8)
        {
            IEnumerable<HardwareFirmwareAuditRow> current = allRows ?? Enumerable.Empty<HardwareFirmwareAuditRow>();
            if (activeFilters == null || activeFilters.Count == 0)
            {
                return current.ToList();
            }

            var allList = current.ToList();
            foreach (var kv in activeFilters)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;

                if (string.Equals(kv.Value, "__OTHER__", StringComparison.OrdinalIgnoreCase))
                {
                    var topKeys = BuildSlices(allList, kv.Key, maxNamedSlices)
                        .Where(s => !string.Equals(s.Key, "__OTHER__", StringComparison.OrdinalIgnoreCase))
                        .Select(s => s.Key)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    current = current.Where(r => !topKeys.Contains(GetDimensionValue(r, kv.Key)));
                }
                else
                {
                    var target = kv.Value;
                    var dim = kv.Key;
                    current = current.Where(r => string.Equals(GetDimensionValue(r, dim), target, StringComparison.OrdinalIgnoreCase));
                }
            }

            return current.ToList();
        }

        private static string PickColor(HardwareAuditDimension dimension, string value, int index)
        {
            if (string.Equals(value, "Unknown", StringComparison.OrdinalIgnoreCase)) return "#64748B";
            if (dimension == HardwareAuditDimension.StorageFreeHealth)
            {
                if (value.StartsWith("Critical", StringComparison.OrdinalIgnoreCase)) return "#EF4444";
                if (value.StartsWith("Low", StringComparison.OrdinalIgnoreCase)) return "#F59E0B";
                if (value.StartsWith("Moderate", StringComparison.OrdinalIgnoreCase)) return "#3B82F6";
                if (value.StartsWith("Healthy", StringComparison.OrdinalIgnoreCase)) return "#10B981";
            }

            if (dimension == HardwareAuditDimension.UefiStatus ||
                dimension == HardwareAuditDimension.SecureBootStatus ||
                dimension == HardwareAuditDimension.TpmStatus)
            {
                if (value.IndexOf("Enabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    value.IndexOf("Ready", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    value.IndexOf("2.0", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "#10B981";
                if (value.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    value.IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    value.IndexOf("Not", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "#EF4444";
            }

            return Palette[index % Palette.Length];
        }
    }
}
