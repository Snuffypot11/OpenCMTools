# Deployment Status Monitor

Monitor active **Application**, **Package**, and **Task Sequence** deployments from a single view and drill into per-device status, hex error codes, decoded error descriptions, and last Task Sequence steps.

![Deployment Status Monitor](../assets/images/dashboard-deployment-status.png)

---

## How to Use

1. Open **Deployment Status Monitor** (loads active deployments automatically; click **Refresh** to reload).
2. Inspect the two interactive pie charts:
   - **Deployment Health:** `Healthy`, `In Progress`, `Has Errors`, and `Pending / Unknown`.
   - **Deployment Type:** `Applications`, `Packages`, and `Task Sequences`.
3. Filter by **Type** (`All`, `Application`, `Package`, `Task Sequence`), click any pie slice, or search by software or collection name.
4. **Double-click** any deployment row (or right-click → **View Asset Details & Errors**) to open the **Deployment Asset Details** window showing per-device status, enforcement/error hex codes, decoded error descriptions, and last Task Sequence step.

---

## Row Actions & Export

Inside the **Deployment Asset Details** drill-down window, right-click any device to:

- **Remote Software Center**
- **Rerun Deployment**
- **Open Client Log File Folder**
- **System Information**

Click **Export to CSV** on either the main deployments view or the asset details window.
