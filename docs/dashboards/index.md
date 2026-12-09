# Console Dashboards Overview

All 13 OpenCMTools dashboards are available directly under **Assets and Compliance → Overview → OpenCMTools** inside the MECM Admin Console (with zero extra nesting folders), and can also be popped out into a dedicated window via **Right-Click → Open in New Window** or launched from the [Standalone App](../getting-started/standalone-app.md).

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
| **[Hardware and Firmware Audit](hardware-firmware-audit.md)** | Audit hardware models, chassis, UEFI, Secure Boot, TPM, BIOS, and OS versions with customizable charts and Nested Filtering |
| **[LAPS Dashboard](laps-dashboard.md)** | Track Legacy Microsoft LAPS and Windows LAPS password coverage and client deployment across Active Directory OUs |
| **[MECM Site and Infrastructure Health](site-health.md)** | Monitor ConfigMgr site components, site system disk storage free space (with SQL auto-growth awareness), and Software Update Point (WSUS) sync status |
| **[Microsoft 365 Apps (Office 365)](office365-apps.md)** | Audit M365 update channels, build currency (via MECM SUP, local JSON override, or peer highest), `x64`/`x86` architecture, and `OfficeMgmtCOM` state |
| **[Software Updates Deployment Status](software-updates.md)** | Analyze collection update compliance by age, deployment status, Software Update Group, and update classification |
| **[Windows 11 Readiness and OS Servicing](win11-readiness.md)** | Track Windows feature-update EOS lifecycle (including Win11 26H2 & offline Forward Build Detection) and Windows 11 upgrade readiness (Appraiser `UpgExU`/`Reason`, TPM 2.0, Secure Boot, RAM, Disk) |

---

## Shared Dashboard Capabilities

- **Interactive Native Vector Charts:** Click any pie slice or Distribution Point bar to filter the data grid immediately; click the selected slice again to reset (or use **Clear Filters** / **Show All DPs**).
- **Per-Column & Numeric Range Filtering:** Click any column header's funnel icon across all 13 dashboards and drill-down windows to search text, multi-select distinct values, or filter numeric/percentage columns by Min/Max ranges and quick presets — stacked cleanly on top of chart slices and search filters and cleared anytime via **Clear Filters**.
- **Right-Click Row Actions:** Right-click any device or content row directly inside the dashboard grid to launch OpenCMTools remediation tools (e.g., *System Information*, *Client Information*, *Hardware Inventory Cycle*, *Add Device(s) to Collection*, *Delete from AD/ConfigMgr*, *Redistribute Content*, *Validate Content*).
- **Resizable Columns & Auto Scrollbars:** All columns can be resized and scrolled horizontally without clipping.
- **Collapsible Error Drawer:** Any failed WMI/AD/SMS Provider queries are logged cleanly in the bottom Error Drawer (`Time`, `Source`, `Message`, plus full details via **Copy All**) without interrupting the rest of the scan.
- **CSV Export:** Every dashboard includes a bottom-bar **Export to CSV** button exporting its current filtered (or full) view to standards-compliant RFC 4180 CSV.
- **Optional Local Lifecycle Override:** Both *Windows 11 Readiness and OS Servicing* and *Microsoft 365 Apps* prioritize live MECM SMS Provider metadata first, then check an optional user-editable `%AppData%\OpenCMTools\lifecycle-catalog.json` (or `%ProgramData%\OpenCMTools\lifecycle-catalog.json`) file before falling back to the built-in catalog.
