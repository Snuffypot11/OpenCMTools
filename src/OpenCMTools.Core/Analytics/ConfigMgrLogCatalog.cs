using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace OpenCMTools.Core.Analytics
{
    public sealed class ConfigMgrLogMetadata
    {
        public string Category { get; }
        public string Description { get; }

        public ConfigMgrLogMetadata(string category, string description)
        {
            Category = category;
            Description = description;
        }
    }

    /// <summary>
    /// Authoritative offline catalog of Microsoft Configuration Manager log file descriptions
    /// based on Microsoft Learn (intune/configmgr/core/plan-design/hierarchy/log-files).
    /// Handles exact names, rotated timestamped logs (e.g. AppEnforce-20261202-143022.log),
    /// and user-scoped logs (SCClient_*.log, SCNotify_*.log, SleepAgent_*.log).
    /// </summary>
    public static class ConfigMgrLogCatalog
    {
        private static readonly Regex RotatedSuffixRegex = new Regex(@"-\d{8}-\d{6}$", RegexOptions.Compiled);

        private static readonly Dictionary<string, ConfigMgrLogMetadata> Entries = new Dictionary<string, ConfigMgrLogMetadata>(StringComparer.OrdinalIgnoreCase)
        {
            // Application Management & Packages
            ["AppDiscovery.log"] = new ConfigMgrLogMetadata("Application Management", "Records discovery and detection method evaluation for Configuration Manager applications on the client."),
            ["AppEnforce.log"] = new ConfigMgrLogMetadata("Application Management", "Records enforcement actions (install, uninstall, repair, exit codes, and command lines) for applications on the client."),
            ["AppIntentEval.log"] = new ConfigMgrLogMetadata("Application Management", "Records current vs. intended application state, applicability, requirements, deployment types, and dependencies."),
            ["AppGroupHandler.log"] = new ConfigMgrLogMetadata("Application Management", "Records detection and enforcement information for application groups."),
            ["execmgr.log"] = new ConfigMgrLogMetadata("Packages & Task Sequences", "Records details about classic packages, programs, and task sequences executing on the client."),
            ["TSDTHandler.log"] = new ConfigMgrLogMetadata("Application Management", "Logs task sequence deployment type execution from app enforcement through task sequence launch (use with AppEnforce.log and smsts.log)."),
            ["SoftwareCenterSystemTasks.log"] = new ConfigMgrLogMetadata("Software Center", "Records activities related to Software Center prerequisite component validation."),
            ["VirtualApp.log"] = new ConfigMgrLogMetadata("Application Management", "Records evaluation and enforcement details for Application Virtualization (App-V) deployment types."),
            ["Ccm32BitLauncher.log"] = new ConfigMgrLogMetadata("Application Management", "Records actions for starting applications marked to run as 32-bit on 64-bit clients."),

            // Software Updates & Patching
            ["WUAHandler.log"] = new ConfigMgrLogMetadata("Software Updates", "Records communication with the Windows Update Agent (WUA) for update scans, catalog syncs, and update installation."),
            ["UpdatesDeployment.log"] = new ConfigMgrLogMetadata("Software Updates", "Records software update deployment evaluation, enforcement scheduling, deadlines, and user notifications."),
            ["UpdatesHandler.log"] = new ConfigMgrLogMetadata("Software Updates", "Records software update download and installation processing on the client."),
            ["UpdatesStore.log"] = new ConfigMgrLogMetadata("Software Updates", "Records compliance status of software updates scanned on the client."),
            ["ScanAgent.log"] = new ConfigMgrLogMetadata("Software Updates", "Records requests for software update scans and tools required to scan against WSUS/SUP."),
            ["RebootCoordinator.log"] = new ConfigMgrLogMetadata("Software Updates & Reboots", "Records system restart coordination, pending reboot countdowns, grace periods, and maintenance window enforcement."),
            ["DeltaDownload.log"] = new ConfigMgrLogMetadata("Software Updates", "Records download activity for express updates and updates fetched via Delivery Optimization."),
            ["WindowsUpdate.log"] = new ConfigMgrLogMetadata("Windows Update", "Windows Update Agent diagnostic log for update detection, download, and installation."),

            // Content Transfer & Cache
            ["CAS.log"] = new ConfigMgrLogMetadata("Content & Cache", "Content Access Service — maintains the local CCM package cache, cache size limits, and content lookup requests."),
            ["ContentTransferManager.log"] = new ConfigMgrLogMetadata("Content & Cache", "Schedules Background Intelligent Transfer Service (BITS) or SMB jobs to download or access packages."),
            ["DataTransferService.log"] = new ConfigMgrLogMetadata("Content & Cache", "Records all BITS/HTTP/HTTPS communication for policy and package downloads from Distribution Points and Management Points."),
            ["CMBITSManager.log"] = new ConfigMgrLogMetadata("Content & Cache", "Records information for Configuration Manager BITS transfer jobs on the device."),
            ["FileBITS.log"] = new ConfigMgrLogMetadata("Content & Cache", "Records SMB package access and file download tasks."),
            ["LocationServices.log"] = new ConfigMgrLogMetadata("Boundaries & Location", "Records client activity for locating Management Points, Software Update Points, and Distribution Points via Boundary Groups."),
            ["LocationCache.log"] = new ConfigMgrLogMetadata("Boundaries & Location", "Records activity for location cache use and maintenance on the client."),
            ["SrcUpdateMgr.log"] = new ConfigMgrLogMetadata("Content & Cache", "Records updates to Windows Installer (MSI) source lists pointing to nearby Distribution Points."),

            // Client Health, Core Agent & Communication
            ["CcmExec.log"] = new ConfigMgrLogMetadata("Client Operations", "Records core activities of the Configuration Manager client and SMS Agent Host (CcmExec) service."),
            ["CcmEval.log"] = new ConfigMgrLogMetadata("Client Health", "Records client health evaluation (ccmeval) checks and automatic remediation results for required components."),
            ["CcmEvalTask.log"] = new ConfigMgrLogMetadata("Client Health", "Records client status evaluation activities initiated by the scheduled evaluation task."),
            ["CcmMessaging.log"] = new ConfigMgrLogMetadata("Client Communication", "Records message queue and HTTP/HTTPS communication between the client and Management Points."),
            ["CCMNotificationAgent.log"] = new ConfigMgrLogMetadata("Client Notification", "Records fast-channel (BGB) client notification operations such as right-click actions, scripts, and CMPivot."),
            ["BgbHttpProxy.log"] = new ConfigMgrLogMetadata("Client Notification", "Records HTTP proxy relay activity between clients and the BGB notification server."),
            ["CcmRestart.log"] = new ConfigMgrLogMetadata("Client Operations", "Records SMS Agent Host (CcmExec) service restart activity."),
            ["ClientIDManagerStartup.log"] = new ConfigMgrLogMetadata("Client Registration", "Creates and maintains the client GUID and records client registration and site assignment tasks."),
            ["ClientLocation.log"] = new ConfigMgrLogMetadata("Client Registration", "Records tasks related to client site assignment, AD site lookup, and assigned Management Point."),
            ["ClientAuth.log"] = new ConfigMgrLogMetadata("Client Security", "Records signing, PKI certificate selection, and authentication activity for the client."),
            ["CertificateMaintenance.log"] = new ConfigMgrLogMetadata("Client Security", "Maintains certificates for Active Directory Domain Services and Management Points."),
            ["CMHttpsReadiness.log"] = new ConfigMgrLogMetadata("Client Security", "Records results of the HTTPS Readiness Assessment Tool checking PKI client authentication certificates."),
            ["ClientServicing.log"] = new ConfigMgrLogMetadata("Client Setup & Upgrade", "Records client deployment state messages during auto-upgrade and client piloting."),
            ["StateMessage.log"] = new ConfigMgrLogMetadata("Client Communication", "Records creation and delivery of state messages sent from the client to the Management Point."),
            ["StateMessageProvider.log"] = new ConfigMgrLogMetadata("Client Communication", "Records information for the component sending state messages from the client to the site."),
            ["StatusAgent.log"] = new ConfigMgrLogMetadata("Client Operations", "Records status messages generated by client components."),
            ["FSPStateMessage.log"] = new ConfigMgrLogMetadata("Client Communication", "Records state messages sent by the client to a Fallback Status Point."),
            ["Scheduler.log"] = new ConfigMgrLogMetadata("Client Operations", "Records activities of scheduled tasks and triggers for all client operations."),
            ["MaintenanceCoordinator.log"] = new ConfigMgrLogMetadata("Client Operations", "Records general client maintenance window and task coordination."),
            ["SmsClientMethodProvider.log"] = new ConfigMgrLogMetadata("Client Operations", "Records WMI client schedule invocations (e.g., TriggerSchedule actions)."),
            ["smscliui.log"] = new ConfigMgrLogMetadata("Client Operations", "Records usage of the Configuration Manager applet in Control Panel."),
            ["CCMSDKProvider.log"] = new ConfigMgrLogMetadata("Client Operations", "Records activities for the client SDK WMI interfaces (root\\ccm\\ClientSDK)."),
            ["ccmsqlce.log"] = new ConfigMgrLogMetadata("Client Health", "Records activity for the client's embedded SQL Server Compact Edition (CE) database."),
            ["Ccmperf.log"] = new ConfigMgrLogMetadata("Client Operations", "Records maintenance and capture of client performance counters."),
            ["Diagnostics.log"] = new ConfigMgrLogMetadata("Client Health", "Records the status of client diagnostic actions."),
            ["InternetProxy.log"] = new ConfigMgrLogMetadata("Client Communication", "Records network proxy configuration and usage activity for the client."),

            // Policy, Compliance & Scripts
            ["PolicyAgent.log"] = new ConfigMgrLogMetadata("Policy", "Records client policy requests sent via Data Transfer Service."),
            ["PolicyAgentProvider.log"] = new ConfigMgrLogMetadata("Policy", "Records policy changes processed by the Policy Agent WMI provider."),
            ["PolicyEvaluator.log"] = new ConfigMgrLogMetadata("Policy", "Records evaluation and compilation of machine/user policies on the client, including software update policies."),
            ["setuppolicyevaluator.log"] = new ConfigMgrLogMetadata("Policy", "Records configuration and inventory policy creation in WMI during client setup."),
            ["CIAgent.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records remediation and compliance evaluation for Compliance Baselines, software updates, and applications."),
            ["CIDownloader.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records Configuration Item definition downloads."),
            ["CIStateStore.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records compliance state changes for Configuration Items, baselines, updates, and applications."),
            ["CIStore.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records Configuration Item store operations on the client."),
            ["CITaskMgr.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records task scheduling for each application/CI deployment type (download, install, uninstall)."),
            ["DCMAgent.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records high-level evaluation, conflict reporting, and remediation of Configuration Baselines and Items."),
            ["DCMReporting.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records reporting of policy platform compliance results into state messages."),
            ["DcmWmiProvider.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records reading Configuration Item synclets from WMI."),
            ["SettingsAgent.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records enforcement of specific applications, application group orchestration, and co-management policies."),
            ["ExpressionSolver.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records enhanced detection method evaluation when verbose/debug logging is enabled."),
            ["PolicyPlatformClient.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records remediation and compliance activity for Microsoft Policy Platform providers."),
            ["PolicySdk.log"] = new ConfigMgrLogMetadata("Compliance & CI", "Records activities for policy system SDK interfaces."),
            ["Scripts.log"] = new ConfigMgrLogMetadata("Scripts & CMPivot", "Records execution activity when ConfigMgr PowerShell scripts run on the client."),

            // Inventory, Metering & Affinity
            ["InventoryAgent.log"] = new ConfigMgrLogMetadata("Inventory & Discovery", "Records Hardware Inventory, Software Inventory, and Heartbeat Discovery (DDR) collection on the client."),
            ["InventoryProvider.log"] = new ConfigMgrLogMetadata("Inventory & Discovery", "Detailed WMI provider trace for Hardware Inventory, Software Inventory, and Heartbeat Discovery."),
            ["FileSystemFile.log"] = new ConfigMgrLogMetadata("Inventory & Discovery", "Records activity of the WMI provider for Software Inventory and File Collection."),
            ["Mifprovider.log"] = new ConfigMgrLogMetadata("Inventory & Discovery", "Records activity of the WMI provider for Management Information Format (MIF) files."),
            ["AssetAdvisor.log"] = new ConfigMgrLogMetadata("Inventory & Discovery", "Records activities of Asset Intelligence inventory collection on the client."),
            ["mtrmgr.log"] = new ConfigMgrLogMetadata("Software Metering", "Monitors all software metering processes on the client."),
            ["SWMTRReportGen.log"] = new ConfigMgrLogMetadata("Software Metering", "Generates software metering usage data reports logged in mtrmgr.log."),
            ["UserAffinity.log"] = new ConfigMgrLogMetadata("User Device Affinity", "Records details about User Device Affinity (UDA) primary user determination."),
            ["UserAffinityProvider.log"] = new ConfigMgrLogMetadata("User Device Affinity", "Technical details from the component tracking User Device Affinity."),

            // Security, BitLocker, Co-Management, Remote Control & Power
            ["BitLockerManagementHandler.log"] = new ConfigMgrLogMetadata("Security & BitLocker", "Records BitLocker management policy evaluation, encryption enforcement, and key escrow."),
            ["EndpointProtectionAgent.log"] = new ConfigMgrLogMetadata("Security & Defender", "Records Defender / Endpoint Protection installation and antimalware policy application."),
            ["ExternalEventAgent.log"] = new ConfigMgrLogMetadata("Security & Defender", "Records history of Endpoint Protection malware detections and client status events."),
            ["ATPHandler.log"] = new ConfigMgrLogMetadata("Security & Defender", "Records Microsoft Defender for Endpoint (ATP) onboarding and policy handling."),
            ["CoManagementHandler.log"] = new ConfigMgrLogMetadata("Co-Management & Entra", "Records co-management enrollment, workload switches, and Intune/MECM coordination."),
            ["ComplRelayAgent.log"] = new ConfigMgrLogMetadata("Co-Management & Entra", "Records co-management workload activity for compliance policies."),
            ["CcmAad.log"] = new ConfigMgrLogMetadata("Co-Management & Entra", "Records Microsoft Entra ID (Azure AD) authentication token requests on the client."),
            ["ADALOperationProvider.log"] = new ConfigMgrLogMetadata("Co-Management & Entra", "Records legacy Entra ID token requests (replaced by CcmAad.log in ConfigMgr 2107+)."),
            ["CertEnrollAgent.log"] = new ConfigMgrLogMetadata("Security & Certificates", "Records Windows Hello for Business and SCEP/NDES certificate enrollment requests."),
            ["CmRcService.log"] = new ConfigMgrLogMetadata("Remote Control", "Records activity for the Configuration Manager Remote Control service on the client."),
            ["Pwrmgmt.log"] = new ConfigMgrLogMetadata("Power Management", "Records power management and wake-up proxy client configuration."),
            ["PwrProvider.log"] = new ConfigMgrLogMetadata("Power Management", "Records power management WMI provider activity and power plan application."),
            ["SensorEndpoint.log"] = new ConfigMgrLogMetadata("Endpoint Analytics", "Records execution of Endpoint Analytics policy and client data upload."),
            ["SensorWmiProvider.log"] = new ConfigMgrLogMetadata("Endpoint Analytics", "Records WMI provider activity for the Endpoint Analytics sensor."),
            ["SensorManagedProvider.log"] = new ConfigMgrLogMetadata("Endpoint Analytics", "Records gathering and processing of events for Endpoint Analytics."),

            // Client Installation & Setup (C:\Windows\ccmsetup\Logs)
            ["ccmsetup.log"] = new ConfigMgrLogMetadata("Client Setup", "Records ccmsetup.exe tasks for ConfigMgr client installation, upgrade, and uninstallation."),
            ["ccmsetup-ccmeval.log"] = new ConfigMgrLogMetadata("Client Setup", "Records ccmsetup.exe tasks triggered by ccmeval for client health remediation."),
            ["CcmRepair.log"] = new ConfigMgrLogMetadata("Client Setup", "Records ConfigMgr client repair activities."),
            ["client.msi.log"] = new ConfigMgrLogMetadata("Client Setup", "Verbose Windows Installer (MSI) log for client.msi installation or removal."),

            // OSD & Task Sequences
            ["smsts.log"] = new ConfigMgrLogMetadata("OS Deployment / TS", "Primary Task Sequence execution log recording every step, condition, command line, and error during OSD or TS runs."),
            ["setupact.log"] = new ConfigMgrLogMetadata("OS Deployment / TS", "Windows Setup activity log during OS upgrades and feature updates."),
            ["setuperr.log"] = new ConfigMgrLogMetadata("OS Deployment / TS", "Windows Setup error log capturing fatal failures during OS upgrades and feature updates.")
        };

        public static ConfigMgrLogMetadata Describe(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return new ConfigMgrLogMetadata("General", "Select a log file to view its description and inspect entries.");
            }

            var name = Path.GetFileName(fileName!.Trim());
            if (Entries.TryGetValue(name, out var exact))
            {
                return exact;
            }

            // Strip rotated timestamp suffix: e.g. AppEnforce-20261202-143022.log -> AppEnforce.log
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var strippedStem = RotatedSuffixRegex.Replace(stem, string.Empty);
            if (!string.Equals(strippedStem, stem, StringComparison.Ordinal))
            {
                var baseName = strippedStem + ext;
                if (Entries.TryGetValue(baseName, out var rotated))
                {
                    return new ConfigMgrLogMetadata(rotated.Category, $"(Archived/Rotated Log) {rotated.Description}");
                }
            }

            // Handle wildcard user-scoped logs
            if (name.StartsWith("SCClient_", StringComparison.OrdinalIgnoreCase))
            {
                return new ConfigMgrLogMetadata("Software Center", "Records Software Center UI activity for the specified user on the client computer.");
            }
            if (name.StartsWith("SCNotify_", StringComparison.OrdinalIgnoreCase))
            {
                return new ConfigMgrLogMetadata("Software Center", "Records Software Center toast/notification activity for the specified user.");
            }
            if (name.StartsWith("SleepAgent_", StringComparison.OrdinalIgnoreCase))
            {
                return new ConfigMgrLogMetadata("Power Management", "Main log file for Configuration Manager wake-up proxy on the client.");
            }
            if (name.StartsWith("smsts", StringComparison.OrdinalIgnoreCase))
            {
                return new ConfigMgrLogMetadata("OS Deployment / TS", "Task Sequence execution log (archived or active) recording step progress, exit codes, and errors.");
            }
            if (name.StartsWith("ccmsetup", StringComparison.OrdinalIgnoreCase))
            {
                return new ConfigMgrLogMetadata("Client Setup", "Configuration Manager client setup/upgrade diagnostic log.");
            }

            return new ConfigMgrLogMetadata("Client / Windows Log", "Configuration Manager or Windows diagnostic log file.");
        }
    }
}
