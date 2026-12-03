# Boundary Groups and Content Location Audit

Audit ConfigMgr Boundary Groups, detect overlapping IP ranges or unassigned boundaries, and identify active clients whose IP subnet or Active Directory site is not covered by any Boundary Group.

![Boundary Groups and Content Location Audit](../assets/images/dashboard-boundary-audit.png)

---

## How to Use

1. Open **Boundary Groups and Content Location Audit** (loads automatically from the SMS Provider; click **Refresh** to reload).
2. Inspect the two interactive pie charts:
   - **Boundary Assignment & Overlaps:** `Healthy Boundaries`, `Overlapping`, and `Unassigned`.
   - **Active Client Boundary Coverage:** `Covered by Boundary` vs `Uncovered / Orphaned`.
3. Click any pie slice to jump directly to the matching tab and filter its grid, or switch between the three tabs:
   - **Boundary Groups:** Shows assigned site systems (DP / MP / SUP), boundary count, default site, and group health (`Healthy`, `Empty (No Boundaries)`, `No Site Systems`).
   - **Boundaries & Overlaps:** Lists every IP Subnet, IP Address Range, and AD Site boundary, flagging unassigned boundaries and overlapping IP ranges.
   - **Uncovered Clients:** Lists active ConfigMgr clients whose reported IP subnets/addresses and AD site do not match any boundary assigned to a Boundary Group.

---

## Row Actions & Export

Right-click any uncovered client row to trigger:

- **Discovery Data Collection Cycle**
- **Client Information**
- **System Information**

Click **Export Active Tab CSV** in the bottom bar to export the currently active tab.
