# Remote Tools

All interactive remote inspection, troubleshooting, and session tools are consolidated under **OpenCMTools → Remote Tools**.

---

## System Information (Multi-Device)

Inspect and manage 11 categories of live system data across one device, multiple selected devices, or an entire Device Collection.

![System Information (Multi-Device)](../assets/images/tool-system-information.png)

### Included Tabs (11)
| Tab | Data Source | Multi-Device View & Actions |
|---|---|---|
| **Operating Systems** | `Win32_OperatingSystem`, `Win32_ComputerSystem` | Side-by-side comparison across devices (OS caption, version, build, architecture, install date, last boot, logged-on user) |
| **Hardware** | `Win32_ComputerSystem`, `Win32_BIOS`, `Win32_Processor`, `Win32_OperatingSystem`, TPM | Manufacturer, model, serial number, BIOS, CPU, RAM (GB), TPM |
| **Disks** | `Win32_LogicalDisk` | Drive letter, label, filesystem, total size, free space, % free |
| **Network** | `Win32_NetworkAdapterConfiguration`, `Win32_NetworkAdapter` | Adapter/interface name, connection status, VPN detection badge (Cisco AnyConnect, GlobalProtect, WireGuard, OpenVPN, FortiClient, Pulse/Ivanti, Zscaler, WAN Miniport, etc.), IPv4/IPv6 addresses, subnet mask, default gateway, DNS servers, DHCP server & lease obtained/expires, MAC address, and link speed; includes a contextual **Flush DNS** (`ipconfig /flushdns`) action button and right-click quick-copy menu (**Copy IPv4 Address**, **Copy MAC Address**, **Copy IPv6 Address**, **Copy DNS Servers**, **Copy Gateway**, **Copy Cell Value**, and **Copy Adapter Details** across one or multiple selected rows) |
| **Applications** | Remote Registry `Uninstall` keys *(safe — never queries `Win32_Product`)* | Grouped by app + version; searchable; **Uninstall** selected apps across checked devices |
| **Windows Updates** | `Win32_QuickFixEngineering` | Grouped by KB ID (`HotFixId`) with description and install date |
| **Services** | `Win32_Service` | Grouped by service; **Start**, **Stop**, and **Restart** across checked devices |
| **Drivers** | `Win32_PnPSignedDriver` | Grouped by driver name, provider, version, signed state |
| **User Profiles** | `Win32_UserProfile` | Grouped/per-device profiles with **Delete Profile** action *(with confirmation; WMI errors on loaded/system profiles report to the Error Drawer)* |
| **Local Group Members** | ADSI (`WinNT://`) | Inspect `Administrators`, `Remote Desktop Users`, `Users`, `Power Users`, and `Hyper-V Administrators`; **Add / Remove Member** |
| **Batteries** | `Win32_Battery` / WMI battery status | Design capacity, full charge capacity, health %, charge state |

- **Group by Item Toggle:** On by default for multi-device views on the 6 groupable tabs (`Applications`, `Windows Updates`, `Services`, `Drivers`, `User Profiles`, `Local Group Members`); uncheck to switch to a flat list.
- **Right-Click Copy:** Right-click any cell or multi-row selection on flat System Information tabs to copy the clicked cell or selected row(s); on the **Network** tab, quick-copy **IPv4**, **MAC**, **IPv6**, **DNS Servers**, **Gateway**, **Cell Value**, or full **Adapter Details**.
- **Cached Tab Loads & Refresh:** Switching tabs caches results for snappy navigation; click **Refresh** to re-query live.
- **Export to CSV:** Exports the current tab across all loaded devices.

---

## Remote Software Center (Multi-Device)

Inspect and act on Software Center deployments directly from the admin console — across single or multiple devices.

![Remote Software Center](../assets/images/tool-remote-software-center.png)

### Left Navigation Rail (4 Sections)
- **Applications** (`root\ccm\ClientSDK:CCM_Application`) — View install state (`Installed`, `Available`, `Failed`, `Installing`) and bulk **Install**, **Uninstall**, **Repair**, or trigger **App Deployment Eval** across checked devices.
- **Software Updates** (`root\ccm\ClientSDK:CCM_SoftwareUpdate`) — View available/pending/installed updates, deadline, reboot state, and trigger **Install**, **Install All Pending**, **Update Scan**, or **Update Eval** across checked devices.
- **Task Sequences** (`root\ccm\ClientSDK:CCM_Program`) — View deployed task sequences and programs; trigger **Run** across checked devices.
- **Compliance** (`root\ccm\dcm:SMS_DesiredConfiguration`) — Inspect Configuration Baselines (`Compliant`, `NonCompliant`, `Error`, `Unknown`, last eval time) and trigger **Evaluate** across checked devices.

---

## Remote Windows Security (Multi-Device, 9 Tabs)

Audit and remediate endpoint security posture across one or many devices simultaneously.

![Remote Windows Security](../assets/images/tool-remote-windows-security.png)

| Tab | What It Shows | Built-In Actions |
|---|---|---|
| **BitLocker** | Drive letter, protection status, encryption %, conversion status, cipher method, key protectors (`root\CIMV2\Security\MicrosoftVolumeEncryption`) | **Suspend Protection**, **Resume Protection**, **View Recovery Keys** |
| **TPM** | Spec/TCG version, Activated, Enabled, Owned, Ready, Manufacturer, Manufacturer Version, FIPS Ready, Locked Out (`root\CIMV2\Security\MicrosoftTpm`) | **Clear TPM** *(with confirmation)* |
| **Firmware** | UEFI enabled, Secure Boot state, BIOS version, **Secure Boot 2023 CA Certificate** update readiness (`WindowsUEFICA2023Capable`), status, error code, and confidence level | **Run Secure Boot Task** (`\Microsoft\Windows\PI\Secure-Boot-Update`) |
| **Virtualization-Based Security** | VBS status (`Running` / `Enabled (Not Running)` / `Not Enabled`), Credential Guard, HVCI (Memory Integrity), running & configured security services | Live refresh & CSV export |
| **Defender** | Antivirus enabled, Real-Time Protection, Antimalware Client Version, Engine Version, Signature Version, Last Signature Update, Last Quick/Full Scan (`root\Microsoft\Windows\Defender`) | **Quick Scan**, **Full Scan**, **Update Definitions** |
| **Threat Detections** | Live Windows Defender threat detections (`MSFT_MpThreatDetection` + `MSFT_MpThreat`): threat name, severity, category, status, active flag, cleaning action, detection source, process, user, affected resource paths, detection time, pending actions, and error code | **Quick Scan**, **Full Scan**, **Update Definitions**, CSV Export |
| **Defender Exclusions** | Configured Path, Extension, Process, and IP Address exclusions | Audit & CSV export |
| **Windows Firewall** | Domain, Private, and Public profile enabled states and default Inbound/Outbound actions *(queried from `ActiveStore` to reflect GPO/MDM overrides)* | Audit & CSV export |
| **Firewall Rules** | Display name, Action (`Allow`/`Block`), Direction (`Inbound`/`Outbound`), Profiles, Enabled state (`root\StandardCimv2:MSFT_NetFirewallRule`) | **Enable Rule**, **Disable Rule** |

---

## Remote Support Launcher *(Single Device Only)*

Unified helpdesk session inspector and quick support launcher built natively on Windows Terminal Services (`wtsapi32.dll`).

![Remote Support Launcher](../assets/images/tool-remote-support-launcher.png)

### Session Inspection & Management
- Lists all **Active** and **Disconnected** user sessions (`Session ID`, `User`, `State`, `Session Name`, `Client Name`, `Logon Time`, `Idle Time`).
- **Send Message:** Delivers an interactive Windows dialog directly to the selected session (`WTSSendMessage`).
- **Disconnect Session** and **Log Off Session:** Gracefully disconnect or log off a stuck user session *(both prompt for confirmation)*.

### Quick Support Launchers
- **MECM Remote Control (`CmRcViewer.exe`):** Auto-detected from the local MECM Admin Console directory (or overridden in **Settings → External Tools**).
- **Remote Desktop (RDP):** Launches `mstsc.exe /v:<host>`.
- **RDP Shadow Selected Session:** Launches `mstsc.exe /v:<host> /shadow:<id>` with two checkboxes — **Allow Control (`/control`)** and **Require User Consent**, **both enabled by default**. Unchecking **Require User Consent** displays an amber warning banner and prompts for explicit confirmation reminding the technician to inform the signed-in user before connecting with `/noConsentPrompt`.

---

## Remote Event Viewer

Browse and filter remote Windows Event Logs natively via `System.Diagnostics.Eventing.Reader.EventLogSession` (RPC / Event Log service) in a fast split-pane viewer.

![Remote Event Viewer](../assets/images/tool-remote-event-viewer.png)

### Key Features
- **Hierarchical Log Tree:** Left sidebar lists **Windows Logs** (`Application`, `Security`, `Setup`, `System`, `ForwardedEvents`) plus expandable **Applications and Services Logs** (`Microsoft → Windows → ...`, ConfigMgr, Defender, BitLocker, LAPS, etc.).
- **Auto-Applying Filter Bar (Server-Side XPath + Client-Side Search):**
  - **Device** selector (when multiple devices are targeted)
  - **Severity (XPath):** `All`, `Critical`, `Error`, `Critical & Error`, `Warning`, `Information`, `Verbose`
  - **Event ID(s) (XPath):** Single ID or comma-separated list (e.g., `1000, 7036, 4625`)
  - **Start / End Date (XPath):** Range pickers converted to UTC XPath `TimeCreated`
  - **Max Entries:** Numeric input (default **`200`**, range `10`–`2000`)
  - **Source (client-side):** Substring filter on event provider/source name
  - **Keyword (client-side):** Search across message text, source, task category, and ID
- **Pagination:** Clean `Previous` / `Page N` / `Next` paging for responsive browsing.
- **Detail Pane:** Toggle between formatted **General** message view and raw **XML View**, with **Copy Event Details** and **Export CSV**.

---

## Remote Registry Editor

Native WPF remote registry explorer built on `Microsoft.Win32.RegistryKey.OpenRemoteBaseKey` (requires the **Remote Registry** service on the target endpoint; respects the **Fast Offline Pre-Check** setting).

![Remote Registry Editor](../assets/images/tool-remote-registry.png)

- Browse `HKEY_LOCAL_MACHINE`, `HKEY_USERS`, `HKEY_CLASSES_ROOT`, and `HKEY_CURRENT_CONFIG`.
- Lazy-expanding tree with instant path jump bar (`HKLM\`, `HKU\`, `HKCR\`, `HKCC\`), value type/data display (`String`, `ExpandString`, `DWord`, `QWord`, `Binary`, `MultiString`), **Set Value** (create/edit), **Delete Value** *(with confirmation)*, and a one-click **Start RemoteRegistry Svc** helper button.

---

## Additional Remote Tools

- **Running Processes:** Live view of remote processes (`Device`, `PID`, `Process Name`, `Memory (MB)`, `Started`, `Command Line`) with bulk **Terminate Selected** across single or multiple devices.
- **Connect to `C$` *(single device)*:** Opens `\\<device>\C$` directly in Windows File Explorer.
- **Interactive PowerShell Prompt *(single device)*:** Launches an interactive WinRM PowerShell remoting session (`Enter-PSSession -ComputerName <device>`).
- **Interactive Command Prompt *(Optional PsExec, single device)*:** Launches an interactive remote `cmd.exe` session using your configured Sysinternals `PsExec.exe` / `PsExec64.exe` path in [Settings](../getting-started/settings.md).
- **Manage Computer *(single device)*:** Launches Microsoft Computer Management (`compmgmt.msc /computer:\\<device>`).
