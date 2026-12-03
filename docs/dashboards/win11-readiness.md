# Windows 11 Readiness and OS Servicing

Audit Windows 10/11 and Windows Server servicing lifecycles alongside Windows 11 upgrade readiness (Microsoft Compatibility Appraiser `UpgExU`/`Reason`, TPM 2.0, UEFI Secure Boot, RAM, and C: free disk space).

![Windows 11 Readiness and OS Servicing](../assets/images/dashboard-win11-readiness.png)

---

## How to Use

1. Select one or more **ConfigMgr Collections** (leave blank for all devices) and click **Scan**.
2. Inspect the three interactive pie charts:
   - **Windows 11 Readiness:** `Windows 11 Installed`, `Ready for Windows 11`, `Not Ready / Blocked`, and `Unknown`.
   - **OS Servicing Lifecycle:** `Supported`, `Nearing EOS (<=180d)`, `End of Servicing`, and `Unknown`.
   - **OS Feature Version:** Breakdown by feature release (`Win11 26H2`, `Win11 25H2`, `Win11 24H2`, `Win10 22H2`, `Server 2025`, etc.).
3. Click any pie slice to filter the results grid, or use **Search** to filter by device, OS build, or blocker reason.

---

## Staying Current Offline (Zero Internet Calls)

Lifecycle status is resolved strictly offline using a 3-tier priority order:

1. **Tier 1 — Live MECM (`SMS_ProductLifecycle`):** Uses ConfigMgr's own product lifecycle metadata whenever populated.
2. **Tier 2 — Optional Local JSON Override:** Reads `%AppData%\OpenCMTools\lifecycle-catalog.json` or `%ProgramData%\OpenCMTools\lifecycle-catalog.json` if present, allowing admins to override or pre-register builds and EOS dates without waiting for an OpenCMTools update.
3. **Tier 3 — Built-In Catalog + Forward Build Detection:** Ships with current Windows 10/11/Server build EOS dates (including **Windows 11 26H2 / build `26300`**). Any future Windows 11 client build newer than the catalog automatically classifies as **`Supported`** (`Forward Build Detection`) rather than `Unknown` — even before MECM or OpenCMTools is updated.

---

## Row Actions & Export

- Click **Add Filtered to Collection** to target blocked, ready, or End-of-Servicing devices in ConfigMgr.
- Right-click any device row to launch **System Information**, **Remote Windows Security (TPM / Firmware)**, **Hardware Inventory Cycle**, or **Add Device(s) to Collection**.
- Click **Export to CSV** in the bottom bar.
