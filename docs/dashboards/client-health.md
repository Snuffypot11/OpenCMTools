# Client Health and Activity

Audit ConfigMgr client health, `ccmeval` evaluation results, agent version currency against your site's target version, stale policy/inventory check-ins, and pending reboots across one or more collections.

![Client Health and Activity](../assets/images/dashboard-client-health.png)

---

## How to Use

1. Select one or more **ConfigMgr Collections** (leave blank for all devices), adjust the **Stale (days)** threshold (default `14` days), and click **Scan**.
2. Check the top-right **Site Client Version** badge and inspect the three interactive pie charts:
   - **Client Health Status:** `Healthy`, `Unhealthy / Stale`, `Inactive / Obsolete`, and `No Client`.
   - **Client Check (`ccmeval`):** `Passed`, `Failed`, and `No Result`.
   - **Client Version Currency:** `Current Version`, `Outdated Version`, and `No Client`.
3. Click any pie slice to filter the results grid, or use **Search** to filter by device name, version, or detected issues (`Last Policy Request`, `Last HW Scan`, `Last Active`, `Pending Reboot`).

---

## Row Actions & Export

Right-click any device row to remediate directly:

- **Run Client Check (`ccmeval`)**
- **Restart SMS Agent Host Service (`CcmExec`)**
- **Repair Client**
- **Client Information** & **System Information**
- **Add Device(s) to Collection**

Click **Export to CSV** in the bottom bar to export the current view.
