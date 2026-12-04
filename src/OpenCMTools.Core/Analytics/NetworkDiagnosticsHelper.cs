using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Pure helper for parsing NIC IPv4/IPv6 addresses, formatting link speeds, detecting VPN adapters,
    /// and extracting/formatting network adapter values for clipboard copy actions.
    /// </summary>
    public static class NetworkDiagnosticsHelper
    {
        private static readonly (string Keyword, string Label)[] VpnSignatures =
        {
            ("cisco anyconnect", "Cisco AnyConnect"),
            ("cisco secure client", "Cisco Secure Client"),
            ("pangp", "GlobalProtect"),
            ("globalprotect", "GlobalProtect"),
            ("wireguard", "WireGuard"),
            ("wintun", "WireGuard / Wintun"),
            ("tailscale", "Tailscale"),
            ("zerotier", "ZeroTier"),
            ("fortissl", "FortiClient VPN"),
            ("fortinet", "FortiClient VPN"),
            ("tap-windows", "OpenVPN"),
            ("openvpn", "OpenVPN"),
            ("juniper", "Pulse / Ivanti"),
            ("pulse secure", "Pulse / Ivanti"),
            ("ivanti", "Ivanti Secure"),
            ("sonicwall", "SonicWall VPN"),
            ("check point", "Check Point VPN"),
            ("checkpoint", "Check Point VPN"),
            ("zscaler", "Zscaler"),
            ("wan miniport (ikev2)", "Windows IKEv2 VPN"),
            ("wan miniport (sstp)", "Windows SSTP VPN"),
            ("wan miniport (l2tp)", "Windows L2TP VPN"),
            ("wan miniport (pptp)", "Windows PPTP VPN"),
            ("ras async", "RAS / VPN"),
            ("vpn", "VPN")
        };

        public static (bool IsVpn, string Hint) DetectVpn(string? adapterName, string? serviceName, string? pnpDeviceId, string? interfaceAlias)
        {
            var combined = $"{adapterName} {serviceName} {pnpDeviceId} {interfaceAlias}";
            if (string.IsNullOrWhiteSpace(combined))
            {
                return (false, string.Empty);
            }

            foreach (var sig in VpnSignatures)
            {
                if (combined.IndexOf(sig.Keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return (true, sig.Label);
                }
            }

            return (false, string.Empty);
        }

        public static (string IPv4, string IPv6) SplitIpAddresses(IEnumerable<string>? addresses)
        {
            if (addresses == null) return (string.Empty, string.Empty);
            var v4 = new List<string>();
            var v6 = new List<string>();

            foreach (var raw in addresses)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (trimmed.Contains(":"))
                {
                    v6.Add(trimmed);
                }
                else
                {
                    v4.Add(trimmed);
                }
            }

            return (string.Join(", ", v4), string.Join(", ", v6));
        }

        public static string FormatLinkSpeed(ulong? bitsPerSecond)
        {
            if (!bitsPerSecond.HasValue || bitsPerSecond.Value == 0 || bitsPerSecond.Value >= 9_000_000_000_000_000_000UL)
            {
                return string.Empty;
            }

            double bps = bitsPerSecond.Value;
            if (bps >= 1_000_000_000.0)
            {
                return $"{bps / 1_000_000_000.0:0.##} Gbps";
            }
            if (bps >= 1_000_000.0)
            {
                return $"{bps / 1_000_000.0:0.##} Mbps";
            }
            if (bps >= 1_000.0)
            {
                return $"{bps / 1_000.0:0.#} Kbps";
            }
            return $"{bps:0} bps";
        }

        public static string MapNetConnectionStatus(int? statusCode)
        {
            if (!statusCode.HasValue) return "Enabled";
            return statusCode.Value switch
            {
                0 => "Disconnected",
                1 => "Connecting",
                2 => "Connected",
                3 => "Disconnecting",
                4 => "Hardware Not Present",
                5 => "Hardware Disabled",
                6 => "Hardware Malfunction",
                7 => "Media Disconnected",
                8 => "Authenticating",
                9 => "Auth Succeeded",
                10 => "Auth Failed",
                11 => "Invalid Address",
                12 => "Credentials Required",
                _ => $"Code {statusCode.Value}"
            };
        }

        public static List<string> ExtractCopyValueList(
            IEnumerable<NetworkAdapterInfo>? adapters,
            Func<NetworkAdapterInfo, string?> selector)
        {
            var values = new List<string>();
            if (adapters == null || selector == null) return values;
            foreach (var adapter in adapters)
            {
                if (adapter == null) continue;
                var raw = selector(adapter);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    values.Add(raw!.Trim());
                }
            }
            return values;
        }

        public static string ExtractCopyValues(
            IEnumerable<NetworkAdapterInfo>? adapters,
            Func<NetworkAdapterInfo, string?> selector)
        {
            var list = ExtractCopyValueList(adapters, selector);
            return list.Count == 0 ? string.Empty : string.Join(Environment.NewLine, list);
        }

        public static string FormatAdapterDetailsForCopy(IEnumerable<NetworkAdapterInfo>? adapters)
        {
            if (adapters == null) return string.Empty;
            var list = adapters.Where(a => a != null).ToList();
            if (list.Count == 0) return string.Empty;

            if (list.Count == 1)
            {
                var a = list[0];
                var sb = new StringBuilder();
                void AppendField(string label, string? val)
                {
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        sb.Append(label).Append(": ").AppendLine(val!.Trim());
                    }
                }

                AppendField("Device", a.DeviceName);
                AppendField("Alias", a.InterfaceAlias);
                AppendField("Adapter", a.AdapterName);
                AppendField("Status", a.Status);
                AppendField("IPv4", a.IPv4Addresses);
                AppendField("Subnet", a.SubnetMask);
                AppendField("Gateway", a.DefaultGateway);
                AppendField("DNS Servers", a.DnsServers);
                AppendField("DHCP", a.DhcpSummary);
                if (a.DhcpLeaseExpires.HasValue)
                {
                    AppendField("Lease Expires", a.DhcpLeaseExpires.Value.ToString("yyyy-MM-dd HH:mm"));
                }
                AppendField("MAC Address", a.MacAddress);
                AppendField("Link Speed", a.LinkSpeed);
                AppendField("VPN", a.VpnStatus);
                AppendField("IPv6", a.IPv6Addresses);
                return sb.ToString().TrimEnd();
            }

            var multi = new StringBuilder();
            multi.AppendLine("Device\tAlias\tAdapter\tIPv4\tSubnet\tGateway\tDNS Servers\tDHCP\tMAC Address\tLink Speed\tVPN\tIPv6");
            foreach (var a in list)
            {
                multi.AppendLine(string.Join("\t",
                    SanitizeTsv(a.DeviceName),
                    SanitizeTsv(a.InterfaceAlias),
                    SanitizeTsv(a.AdapterName),
                    SanitizeTsv(a.IPv4Addresses),
                    SanitizeTsv(a.SubnetMask),
                    SanitizeTsv(a.DefaultGateway),
                    SanitizeTsv(a.DnsServers),
                    SanitizeTsv(a.DhcpSummary),
                    SanitizeTsv(a.MacAddress),
                    SanitizeTsv(a.LinkSpeed),
                    SanitizeTsv(a.VpnStatus),
                    SanitizeTsv(a.IPv6Addresses)));
            }
            return multi.ToString().TrimEnd();
        }

        public static string TruncateForMenuPreview(string? value, int maxLength = 36)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var singleLine = value!.Trim().Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
            if (maxLength <= 3) return singleLine;
            if (singleLine.Length <= maxLength) return singleLine;
            return singleLine.Substring(0, maxLength - 3) + "...";
        }

        private static string SanitizeTsv(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            return value!.Trim().Replace('\t', ' ').Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
