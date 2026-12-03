using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Pure helper for parsing NIC IPv4/IPv6 addresses, formatting link speeds, and detecting VPN adapters.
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
    }
}
