# MECM Site and Infrastructure Health

Monitor ConfigMgr site server components, site system storage volumes (including SQL Server database and transaction log auto-growth awareness), and Software Update Point (WSUS) synchronization health.

![MECM Site and Infrastructure Health](../assets/images/dashboard-site-health.png)

---

## How to Use

1. Open **MECM Site and Infrastructure Health** (loads automatically from the SMS Provider; click **Refresh** to reload).
2. Inspect the two interactive pie charts:
   - **Site Component Status:** `OK`, `Warning`, and `Critical` across all ConfigMgr site components (`SMS_ComponentSummarizer`).
   - **Site System Storage Health:** `Healthy (>20% Free)`, `SQL Auto-Growth (OK)`, `Warning (11-20% Free)`, and `Critical (<=10% Free)` (`SMS_SiteSystemSummarizer`).
3. Click any pie slice to jump directly to the matching tab and filter its grid, or switch between the three tabs:
   - **Site Components:** Component status, service state, availability, and error/warning/info message counts.
   - **Site System Storage:** Disk drives (`ObjectType = 0`), SQL Databases (`ObjectType = 1`), and SQL Transaction Logs (`ObjectType = 2`) with free/total GB and clear `Auto-Growth (OK)` reporting when SQL Server auto-growth (`PercentFree = -2`) is enabled.
   - **WSUS / SUP Sync:** Software Update Point server (`WSUSServerName`), sync state, last sync time, last successful sync, catalog version, and sync error code (`SMS_SUPSyncStatus`).

---

## Export

Click **Export Active Tab CSV** in the bottom bar to export the currently selected tab (`Site Components`, `Site System Storage`, or `WSUS / SUP Sync`).
