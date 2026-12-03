# Compliance Baselines

Track Configuration Baseline and Configuration Item (DCM) compliance across collections, drill into non-compliant rules and error codes, and trigger immediate baseline re-evaluation on targeted devices.

![Compliance Baselines](../assets/images/dashboard-compliance-baselines.png)

---

## How to Use

1. Select one or more **ConfigMgr Collections** (leave blank for all deployed Configuration Baselines) and click **Scan**.
2. Inspect the two interactive pie charts:
   - **Overall Baseline Compliance:** `Compliant`, `Non-Compliant`, and `Error`.
   - **Non-Compliant / Error by Baseline:** Highlights which Configuration Baselines have the most failing or non-compliant devices.
3. Filter further using the **Baseline** dropdown, pie chart slice clicks, or the **Search** box (`Device Name`, `Baseline Name`, `Collection`, `Compliance State`, `Non-Compliant Rule / CI`, `Error Hex`, and decoded `Error Description`).

---

## Row Actions & Export

Right-click any device row to launch:

- **Remote Software Center (Evaluate Baselines)**
- **Machine Policy Retrieval & Evaluation Cycle**
- **System Information**
- **Add Device(s) to Collection**

Click **Export to CSV** in the bottom bar to save the filtered report.
