# Hardware and Firmware Audit Dashboard

Audit hardware specifications (**CPU**, **Memory**, **Baseboard**, **Storage Capacity & Free %**), models, chassis types, UEFI, Secure Boot, TPM, BIOS versions, and OS builds across any **ConfigMgr Device Collection** — ideal for hardware lifecycle audits, low-disk-space remediation, Windows 11 readiness, BIOS upgrade campaigns, and Secure Boot / TPM audits.

![Hardware and Firmware Audit Dashboard](../assets/images/dashboard-hardware-audit.png)

---

## Inventory Fields Collected

Click **Scan** to query ConfigMgr hardware inventory (`SMS_G_System_COMPUTER_SYSTEM`, `SMS_G_System_SYSTEM_ENCLOSURE`, `SMS_G_System_PROCESSOR`, `SMS_G_System_X86_PC_MEMORY`, `SMS_G_System_BASEBOARD`, `SMS_G_System_LOGICAL_DISK`, `SMS_G_System_PC_BIOS`, `SMS_G_System_FIRMWARE`, `SMS_G_System_TPM`, `SMS_G_System_OPERATING_SYSTEM`):

- **CPU** (`SMS_G_System_PROCESSOR` — normalized model string; multi-socket identical CPUs shown as `2x ...`)
- **Memory (GB)** (`SMS_G_System_X86_PC_MEMORY` total physical RAM in GB)
- **Baseboard** (`SMS_G_System_BASEBOARD` motherboard product/model, filtering generic OEM placeholders)
- **Storage (GB)** (`SMS_G_System_LOGICAL_DISK` fixed drives with drive letters & capacities, e.g., `C: 237.9 GB, D: 931.5 GB`)
- **Storage Free (%)** (free percentage per fixed drive; numeric sorting and range filtering evaluate against the lowest fixed-drive free % so constrained system or data drives surface immediately)

---

## Customizable Charts, Nested Filtering & Per-Column Filtering

1. Click **Select Charts** to choose which pie charts are displayed (up to **13 dimensions**; defaults to `Chassis`, `Manufacturer`, and `Model`):
   - **Chassis** (`VirtualMachine`, `Laptop`, `Tablet`, `AllInOne`, `Desktop`, `Server`, `Unknown`)
   - **Manufacturer**
   - **Model**
   - **CPU**
   - **Memory Capacity** *(bucketed, e.g., `8 GB`, `16 GB`, `32 GB`, `64 GB`, `> 64 GB`)*
   - **Baseboard**
   - **Storage Capacity** *(bucketed total fixed storage, e.g., `~256 GB`, `~512 GB`, `~1 TB`, `2 TB+`)*
   - **Storage Free %** *(`Critical (< 10%)`, `Low (10-20%)`, `Moderate (20-40%)`, `Healthy (>= 40%)`)*
   - **UEFI Status**
   - **Secure Boot Status**
   - **TPM Status**
   - **BIOS Version**
   - **OS Version**
2. **Nested Pie Chart Filtering *(Always On)*:**
   - Clicking slices across multiple visible charts cumulatively stacks filters (for example: `Chassis = Laptop` → `Manufacturer = Dell` → `Storage Free % = Critical (< 10%)`), while each chart dynamically re-slices from the remaining active filters.
3. **Per-Column Filtering *(Stacked With Pie Chart Filters)*:**
   - Every column header includes a filter funnel icon on the right (while clicking the header text continues to sort normally — numerically for Memory, Storage, and Storage Free %, and chronologically for BIOS Date).
   - **Text & Distinct Values Columns:** Search substring text and/or multi-select distinct values (with live counts narrowed by active pie filters and other active column filters).
   - **Numeric Range Columns (`Storage Free (%)`, `Memory (GB)`, `Storage (GB)`):** Click quick range presets (such as `< 4 GB`, `4-8 GB`, `8-16 GB`, `16-32 GB`, `>= 32 GB` for Memory; `< 10%`, `< 20%`, `20-50%`, `>= 50%` for Storage Free %) or enter custom **Min** (`>=`/`>`) and **Max** (`<=`/`<`) bounds (with an option to include/exclude `Unknown` / blank values, plus drive-letter text filtering on `Storage (GB)`).
   - **Date Range Column (`BIOS Date`):** Filter before, after, or between calendar dates (`>=`/`>` and `<=`/`<`, with an option to include/exclude `Unknown` / blank dates).
   - All active pie and column filters appear together in the bottom status bar and reset with a single click on **Clear Filters** in the bottom footer bar.

---

## Row Actions & Export

Right-click one or more rows in the grid to:

- Open **System Information** or **Client Information**
- Trigger **Hardware Inventory Cycle** or **Ping System(s)**

Click **Export to CSV** in the bottom bar to export the filtered inventory slice (including CPU, Memory, Baseboard, Storage capacities, and Storage Free %).
