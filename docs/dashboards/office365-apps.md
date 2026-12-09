# Microsoft 365 Apps (Office 365)

Audit Microsoft 365 Apps (Click-to-Run) update channels, build currency, `x64`/`x86` architecture, ConfigMgr management state (`OfficeMgmtCOM`), Shared Computer Licensing, and installed Office suites (`Visio`, `Project`, `Legacy MSI Office`).

![Microsoft 365 Apps (Office 365)](../assets/images/dashboard-office365.png)

---

## How to Use

1. Select one or more **ConfigMgr Collections** (leave blank for all devices) and click **Scan**.
2. Inspect the default interactive charts (**Update Channel**, **Update Currency**, **Architecture (x64/x86)**, **ConfigMgr Managed**), or click **Select Charts** to add **Office Version** and **Product Suite**.
3. Click slices across multiple charts (and/or use column header filters) to cumulatively cross-filter both the grid and the remaining charts automatically; click **Clear Filters** in the bottom bar to reset.
4. Check the top-right **Version Reference** badge to see how latest channel builds were resolved:
   1. **MECM Software Updates (SUP):** Automatically extracts the newest active non-superseded Microsoft 365 Apps update version per channel from `SMS_SoftwareUpdate`.
   2. **Local JSON Override:** Optional `%AppData%\OpenCMTools\lifecycle-catalog.json` (or `%ProgramData%\OpenCMTools\lifecycle-catalog.json`) for air-gapped or custom channel targets.
   3. **Peer Highest Fallback:** Compares each client against the highest observed build in the same channel across your scanned devices when M365 updates are not synced in WSUS.

---

## Row Actions & Export

- Click **Add Filtered to Collection** to create a targeted remediation collection (e.g., outdated Semi-Annual or unmanaged CDN devices).
- Right-click any row to launch **Software Updates Scan Cycle**, **Hardware Inventory Cycle**, **System Information**, or **Add Device(s) to Collection**.
- Click **Export to CSV** to export the filtered report.
