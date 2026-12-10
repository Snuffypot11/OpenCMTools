# Console Dashboards Overview

All 14 OpenCMTools dashboards are available directly under **Assets and Compliance → Overview → OpenCMTools** inside the MECM Admin Console (with zero extra nesting folders), and can also be popped out into a dedicated window via **Right-Click → Open in New Window** or launched from the [Standalone App](../getting-started/standalone-app.md).

---

## Included Dashboards

| Dashboard | Primary Use Case |
|---|---|
| **[Active Directory Cleanup Tool](ad-cleanup.md)** | Find stale or orphaned computer records that exist only in AD or only in ConfigMgr, and clean them up |
| **[BitLocker Compliance](bitlocker-compliance.md)** | Audit BitLocker recovery key backup across AD & ConfigMgr alongside encryption and compliance status |
| **[Boundary Groups and Content Location Audit](boundary-audit.md)** | Audit Boundary Groups, detect overlapping or unassigned boundaries, and identify uncovered ConfigMgr clients |
| **[Client Health and Activity](client-health.md)** | Audit active, inactive, obsolete, stale, and failing `ccmeval` clients, agent version drift, and pending reboots |
| **[Compliance Baselines](compliance-baselines.md)** | Track Configuration Baseline and Configuration Item compliance across collections and trigger re-evaluation |
| **[Content Distribution Monitor](content-distribution.md)** | Monitor Distribution Point transfer health, inspect per-DP content status, and redistribute, validate, or remove content |
| **[Deployment Status Monitor](deployment-status.md)** | Monitor Application, Package, and Task Sequence deployments and drill into failing devices with decoded error codes |
| **[Hardware and Firmware Audit](hardware-firmware-audit.md)** | Audit hardware models, chassis, UEFI, Secure Boot, TPM, BIOS, and OS versions with customizable charts and always-on nested filtering |
| **[LAPS Dashboard](laps-dashboard.md)** | Track Legacy Microsoft LAPS and Windows LAPS password coverage and client deployment across Active Directory OUs |
| **[MECM Site and Infrastructure Health](site-health.md)** | Monitor ConfigMgr site components, site system disk storage free space (with SQL auto-growth awareness), and Software Update Point (WSUS) sync status |
| **[Microsoft 365 Apps (Office 365)](office365-apps.md)** | Audit M365 update channels, build currency (via MECM SUP, local JSON override, or peer highest), `x64`/`x86` architecture, and `OfficeMgmtCOM` state |
| **[Microsoft Defender and Endpoint Protection](defender-endpoint-protection.md)** | Audit Defender AV/RTP health, signature age, MDE / Sense onboarding status, pending actions, and MECM threat detection history |
| **[Software Updates Deployment Status](software-updates.md)** | Analyze collection update compliance by age, deployment status, Software Update Group, and update classification |
| **[Windows 11 Readiness and OS Servicing](win11-readiness.md)** | Track Windows feature-update EOS lifecycle (including Win11 26H2 & offline Forward Build Detection) and Windows 11 upgrade readiness (Appraiser `UpgExU`/`Reason`, TPM 2.0, Secure Boot, RAM, Disk) |

---

## Shared Dashboard Capabilities

- **Interactive Native Vector Charts & Always-On Nested Filtering:** Click pie slices across charts (or a Distribution Point bar) to stack cumulative filters immediately while charts dynamically re-slice from remaining filters; click a selected slice again to deselect it (or reset everything via the bottom-footer **Clear Filters** button).
- **Per-Column Text, Numeric Range & Date Range Filtering:** Click any column header's funnel icon across all 14 dashboards and drill-down windows to search text, multi-select distinct values, filter numeric/percentage columns with `>=`/`>` Min and `<=`/`<` Max bounds and presets, or filter date columns (`Before` / `After` / `Between` calendar pickers plus age, LAPS expiration, and EOS servicing presets) — all stacked with chart filters and cleared via the bottom-footer **Clear Filters** button.
- **Right-Click Column Header Sorting:** Right-click any column header to sort by data type (**Sort A to Z / Z to A**, **Sort Lowest to Highest / Highest to Lowest**, or **Sort Earliest to Latest / Latest to Earliest**), clear sort, or open/clear column filters without triggering the row context menu.
- **Right-Click Row Actions:** Right-click any device or content row directly inside the dashboard grid to launch OpenCMTools remediation tools (e.g., *System Information*, *Client Information*, *Hardware Inventory Cycle*, *Add Device(s) to Collection*, *Delete from AD/ConfigMgr*, *Redistribute Content*, *Validate Content*).
- **Resizable Columns & Auto Scrollbars:** All columns can be resized and scrolled horizontally without clipping.
- **Collapsible Error Drawer:** Any failed WMI/AD/SMS Provider queries are logged cleanly in the bottom Error Drawer (`Time`, `Source`, `Message`, plus full details via **Copy All**) without interrupting the rest of the scan.
- **CSV Export:** Every dashboard includes a bottom-bar **Export to CSV** button exporting its current filtered (or full) view to standards-compliant RFC 4180 CSV.
- **Optional Local Lifecycle Override:** Both *Windows 11 Readiness and OS Servicing* and *Microsoft 365 Apps* prioritize live MECM SMS Provider metadata first, then check an optional user-editable `%AppData%\OpenCMTools\lifecycle-catalog.json` (or `%ProgramData%\OpenCMTools\lifecycle-catalog.json`) file before falling back to the built-in catalog.
