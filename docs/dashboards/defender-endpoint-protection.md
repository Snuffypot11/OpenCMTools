# Microsoft Defender and Endpoint Protection

Audit endpoint antimalware protection posture, signature currency, real-time protection, **Microsoft Defender for Endpoint (MDE / Sense)** onboarding status, pending remediation actions, and MECM threat detection history across collections directly inside the MECM Admin Console.

*(Screenshot placeholder — run Scan in your MECM Console or standalone launcher to capture the updated view.)*

---

## How to Use

1. Select one or more **ConfigMgr Collections** (leave blank for all devices) and click **Scan**.
2. Inspect the default interactive breakdown charts (**Protection Health**, **Signature Currency**, **MDE / Sense Onboarding**, **Threat / Infection Status**), or click **Select Charts** to include **Real-Time Protection**, **Pending Actions**, **Defender Platform Version**, **Defender Engine Version**, or **EP Deployment State**.
3. Click slices across multiple charts and/or filter any column header (`Protection Health`, `MDE Onboarding`, `Sig Age (Days)` with preset age tiers, `Last Sig Update` calendar/age presets, etc.) to cumulatively cross-filter both tabs and charts; click **Clear Filters** in the bottom footer to reset.
4. Switch between the two results tabs:
   - **Device Protection Status:** Per-device Endpoint Protection posture, platform/engine/signature versions, signature age in days, MDE / Sense onboarding and last-connected telemetry, quick/full scan timestamps, pending actions (reboot, full scan, offline scan, manual steps), and decoded `EPProductStatus` bitmask flags.
   - **Threat Detections & History:** Reported malware/PUA detections from MECM threat history (`SMS_G_System_Threats`) with decoded severity, category, detection source, cleaning action, outcome, user, process, file path, pending actions, and hex error codes. A top retention banner queries the site's **Delete Aged Threat Data** maintenance task (`SMS_SCI_SQLTask`) so you know how many days of threat history MECM retains (30 days by default, or `Unlimited` if disabled). *(Automatically scopes to devices matching active device/chart filters.)*

---

## MECM Data Sources

| Source WMI Class | Purpose | Requirement |
|---|---|---|
| `SMS_CombinedDeviceResources` | Core EP state (`EPEnabled`, AV/AS, platform/engine/signature versions, scan dates, `EPProductStatus`, infection status, deployment state, pending actions) | Built into MECM SMS Provider *(always queried)* |
| `SMS_G_System_AntimalwareHealthStatus` | Real-Time Protection (`RtpEnabled`), behavior monitoring, IOAV, NIS, and HINV signature age | Optional *(Endpoint Protection Point / Hardware Inventory class)* |
| `SMS_G_System_EndpointProtectionStatus` | Detailed EP health flags (`Protected`, `AtRisk`, `Unhealthy`, `NotYetInstalled`, `AmRemediationFailed`) | Optional *(Hardware Inventory class)* |
| `SMS_G_System_AdvancedThreatProtectionHealthStatus` | **MDE / Sense** onboarding state, Sense service running state, Last Connected timestamp, and Org ID | Optional *(requires Microsoft Defender for Endpoint / Sense inventory enabled)* |
| `SMS_G_System_Threats` | Historical threat detections (`ThreatName`, severity, category, detection source, path, process, action outcome, error code) | Optional *(threat history reporting class)* |
| `SMS_SCI_SQLTask` | Site maintenance task (`Delete Aged Threat Data`) `Enabled` and `DeleteOlderThan` days displayed above the Threat Detections & History grid | Optional *(site configuration read access; falls back cleanly if unavailable)* |

> [!NOTE]
> Any optional inventory classes not enabled in your hierarchy are gracefully skipped and noted in the bottom **Error Drawer** without interrupting the scan. By default, MECM's **Delete Aged Threat Data** site maintenance task purges stored threat detections older than 30 days; the retention banner above the **Threat Detections & History** tab displays your site's configured threshold.

---

## Row Actions, Column Sorting & Export

- **Header Right-Click Sorting:** Right-click any column header to sort by field type (**Sort A to Z / Z to A**, **Sort Lowest to Highest / Highest to Lowest** for Signature Age, or **Sort Earliest to Latest / Latest to Earliest** for timestamps), clear sorting, or open the column filter popup.
- **Right-Click Remediation:** Right-click selected device(s) or threat rows to run **Windows Defender - Update Definitions**, **Quick Scan**, **Full Scan**, open **Open in Remote Windows Security (Defender)**, **Add Selected Device(s) to Collection**, trigger **Hardware Inventory Cycle**, or open **System Information** / **Remote Log Viewer**.
- **Add Filtered to Collection & CSV Export:** Use the bottom footer buttons to populate a remediation collection or export the currently active tab (**Device Protection Status** or **Threat Detections & History**) to CSV.
