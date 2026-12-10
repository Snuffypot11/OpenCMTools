using System;
using System.Collections.Generic;

namespace OpenCMTools.Core.Models
{
    // ---- Dashboard 7: Client Health & Activity ----

    public enum ClientHealthBucket
    {
        Healthy,
        Unhealthy,
        Inactive,
        NoClient,
        Obsolete
    }

    public sealed class ClientHealthRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
        public string SiteCode { get; set; } = string.Empty;
        public bool HasClient { get; set; }
        public bool IsActive { get; set; }
        public bool IsObsolete { get; set; }
        public string ClientVersion { get; set; } = string.Empty;
        public string SiteClientVersion { get; set; } = string.Empty;
        public bool IsVersionCurrent { get; set; }
        public string VersionStatus => !HasClient
            ? "No Client"
            : (string.IsNullOrWhiteSpace(SiteClientVersion)
                ? "Unknown"
                : (IsVersionCurrent ? "Current" : "Outdated"));
        public string ClientCheckResult { get; set; } = "No Result";
        public DateTime? LastPolicyRequest { get; set; }
        public DateTime? LastHardwareScan { get; set; }
        public DateTime? LastSoftwareScan { get; set; }
        public DateTime? LastActiveTime { get; set; }
        public string PendingRebootState { get; set; } = "None";
        public bool HasPendingReboot { get; set; }
        public ClientHealthBucket HealthBucket { get; set; }
        public string HealthStatus => HealthBucket switch
        {
            ClientHealthBucket.Healthy => "Healthy",
            ClientHealthBucket.Unhealthy => "Unhealthy",
            ClientHealthBucket.Inactive => "Inactive",
            ClientHealthBucket.NoClient => "No Client",
            ClientHealthBucket.Obsolete => "Obsolete",
            _ => "Unknown"
        };
        public string HealthIssues { get; set; } = string.Empty;
    }

    public sealed class ClientHealthScanResult
    {
        public string SiteClientVersion { get; set; } = string.Empty;
        public List<ClientHealthRow> Rows { get; set; } = new List<ClientHealthRow>();
        public List<PieSliceData> HealthStatusSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> ClientCheckSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> VersionCurrencySlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 8: Deployment Status & Monitoring ----

    public enum DeploymentFeatureType
    {
        Application,
        Package,
        TaskSequence,
        Other
    }

    public sealed class DeploymentSummaryRow
    {
        public string DeploymentId { get; set; } = string.Empty;
        public string AssignmentId { get; set; } = string.Empty;
        public string SoftwareName { get; set; } = string.Empty;
        public string CollectionId { get; set; } = string.Empty;
        public string CollectionName { get; set; } = string.Empty;
        public int FeatureTypeCode { get; set; }
        public DeploymentFeatureType FeatureType { get; set; }
        public string DeploymentTypeLabel => FeatureType switch
        {
            DeploymentFeatureType.Application => "Application",
            DeploymentFeatureType.Package => "Package",
            DeploymentFeatureType.TaskSequence => "Task Sequence",
            _ => "Other"
        };
        public string IntentLabel { get; set; } = string.Empty;
        public int TargetedCount { get; set; }
        public int SuccessCount { get; set; }
        public int InProgressCount { get; set; }
        public int ErrorCount { get; set; }
        public int RequirementsNotMetCount { get; set; }
        public int UnknownCount { get; set; }
        public double CompliancePercent => TargetedCount <= 0
            ? 0.0
            : Math.Round((SuccessCount * 100.0) / TargetedCount, 1);
        public string HealthState => ErrorCount > 0
            ? "Errors"
            : (InProgressCount > 0
                ? "In Progress"
                : (TargetedCount > 0 && SuccessCount >= TargetedCount ? "Healthy" : "Pending / Unknown"));
        public DateTime? CreationTime { get; set; }
        public DateTime? DeploymentTime { get; set; }
        public DateTime? EnforcementDeadline { get; set; }
    }

    public sealed class DeploymentAssetDetailRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string StatusCategory { get; set; } = "Unknown";
        public string StatusDescription { get; set; } = string.Empty;
        public long? ErrorCode { get; set; }
        public string ErrorCodeHex { get; set; } = string.Empty;
        public string ErrorDescription { get; set; } = string.Empty;
        public string LastStepName { get; set; } = string.Empty;
        public DateTime? LastMessageTime { get; set; }
    }

    public sealed class DeploymentStatusSnapshot
    {
        public List<DeploymentSummaryRow> Deployments { get; set; } = new List<DeploymentSummaryRow>();
        public List<PieSliceData> TypeSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> HealthSlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 9: Compliance Baselines & Configuration Items ----

    public sealed class ComplianceBaselineSummary
    {
        public string AssignmentId { get; set; } = string.Empty;
        public string BaselineName { get; set; } = string.Empty;
        public string CollectionId { get; set; } = string.Empty;
        public string CollectionName { get; set; } = string.Empty;
        public int CompliantCount { get; set; }
        public int NonCompliantCount { get; set; }
        public int ErrorCount { get; set; }
        public int UnknownCount { get; set; }
        public DateTime? LastEvaluationTime { get; set; }
        public override string ToString() => string.IsNullOrWhiteSpace(CollectionName)
            ? BaselineName
            : $"{BaselineName} ({CollectionName})";
    }

    public sealed class ComplianceBaselineDeviceRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string AssignmentId { get; set; } = string.Empty;
        public string BaselineName { get; set; } = string.Empty;
        public string CollectionId { get; set; } = string.Empty;
        public string CollectionName { get; set; } = string.Empty;
        public string ComplianceState { get; set; } = "Unknown";
        public string NonCompliantRules { get; set; } = string.Empty;
        public long? ErrorCode { get; set; }
        public string ErrorCodeHex { get; set; } = string.Empty;
        public string ErrorDescription { get; set; } = string.Empty;
        public DateTime? LastComplianceTime { get; set; }
    }

    public sealed class ComplianceBaselineScanResult
    {
        public List<ComplianceBaselineSummary> Baselines { get; set; } = new List<ComplianceBaselineSummary>();
        public List<ComplianceBaselineDeviceRow> DeviceRows { get; set; } = new List<ComplianceBaselineDeviceRow>();
        public List<PieSliceData> ComplianceSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> BaselineNonComplianceSlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 10: Windows 11 Readiness & OS Servicing Lifecycle ----

    public enum OsReadinessState
    {
        AlreadyWindows11,
        Ready,
        NotReady,
        Unknown
    }

    public enum OsServicingStatus
    {
        Supported,
        ApproachingEos,
        EndOfServicing,
        Unknown
    }

    public sealed class OsServicingReadinessRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string DistinguishedName { get; set; } = string.Empty;
        public string OperatingSystem { get; set; } = string.Empty;
        public string OsBuild { get; set; } = string.Empty;
        public string DisplayVersion { get; set; } = "Unknown";
        public OsServicingStatus ServicingStatus { get; set; } = OsServicingStatus.Unknown;
        public string ServicingStatusLabel => ServicingStatus switch
        {
            OsServicingStatus.Supported => "Supported",
            OsServicingStatus.ApproachingEos => "Approaching EOS",
            OsServicingStatus.EndOfServicing => "End of Servicing",
            _ => "Unknown"
        };
        public DateTime? EndOfServicingDate { get; set; }
        public string LifecycleSource { get; set; } = "Unknown";
        public OsReadinessState UpgradeReadiness { get; set; } = OsReadinessState.Unknown;
        public string UpgradeReadinessLabel => UpgradeReadiness switch
        {
            OsReadinessState.AlreadyWindows11 => "Windows 11 Installed",
            OsReadinessState.Ready => "Ready for Win11",
            OsReadinessState.NotReady => "Not Ready / Blocked",
            _ => "Unknown"
        };
        public string BlockerReasons { get; set; } = string.Empty;
        public string UpgExU { get; set; } = string.Empty;
        public string RedReason { get; set; } = string.Empty;
        public string TpmStatus { get; set; } = "Unknown";
        public string SecureBootStatus { get; set; } = "Unknown";
        public double? FreeDiskGb { get; set; }
        public double? TotalRamGb { get; set; }
    }

    public sealed class OsServicingScanResult
    {
        public List<OsServicingReadinessRow> Rows { get; set; } = new List<OsServicingReadinessRow>();
        public List<PieSliceData> ReadinessSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> ServicingSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> VersionSlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 11: Boundary Groups & Client Content Location Audit ----

    public sealed class BoundaryGroupAuditRow
    {
        public string GroupId { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int MemberCount { get; set; }
        public int SiteSystemCount { get; set; }
        public string AssignedSiteSystems { get; set; } = string.Empty;
        public string DefaultSiteCode { get; set; } = string.Empty;
        public bool HasOverlapWarning { get; set; }
        public string HealthStatus => SiteSystemCount == 0 && MemberCount > 0
            ? "No Site Systems"
            : (HasOverlapWarning ? "Overlapping Boundaries" : (MemberCount == 0 ? "Empty Group" : "Healthy"));
    }

    public sealed class BoundaryItemRow
    {
        public string BoundaryId { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string BoundaryType { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public int GroupCount { get; set; }
        public string GroupNames { get; set; } = string.Empty;
        public string OverlapStatus { get; set; } = "OK";
        public string OverlapDetails { get; set; } = string.Empty;
    }

    public sealed class OrphanedBoundaryDeviceRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string IpSubnets { get; set; } = string.Empty;
        public string IpAddresses { get; set; } = string.Empty;
        public string AdSiteName { get; set; } = string.Empty;
        public string BoundaryStatus { get; set; } = "Uncovered";
    }

    public sealed class BoundaryAuditSnapshot
    {
        public List<BoundaryGroupAuditRow> BoundaryGroups { get; set; } = new List<BoundaryGroupAuditRow>();
        public List<BoundaryItemRow> Boundaries { get; set; } = new List<BoundaryItemRow>();
        public List<OrphanedBoundaryDeviceRow> OrphanedDevices { get; set; } = new List<OrphanedBoundaryDeviceRow>();
        public int TotalEvaluatedClients { get; set; }
        public int CoveredClients { get; set; }
        public List<PieSliceData> BoundaryHealthSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> ClientCoverageSlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 12: MECM Site & Infrastructure Health ----

    public sealed class SiteComponentStatusRow
    {
        public string SiteCode { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        public string ComponentName { get; set; } = string.Empty;
        public string Status { get; set; } = "OK";
        public string State { get; set; } = string.Empty;
        public int Infos { get; set; }
        public int Warnings { get; set; }
        public int Errors { get; set; }
        public string AvailabilityState { get; set; } = string.Empty;
    }

    public sealed class SiteSystemHealthRow
    {
        public string SiteCode { get; set; } = string.Empty;
        public string SiteSystem { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string StorageObject { get; set; } = string.Empty;
        public string Status { get; set; } = "OK";
        public int PercentFree { get; set; }
        public string PercentFreeDisplay
        {
            get
            {
                if (PercentFree == -2)
                {
                    if (TotalSpaceGb > 0)
                    {
                        var allocPct = (int)Math.Round((FreeSpaceGb * 100.0) / TotalSpaceGb);
                        return $"{allocPct}% (Auto-Grow)";
                    }
                    return "Auto-Growth";
                }
                return PercentFree < 0 ? "N/A" : $"{PercentFree}%";
            }
        }
        public double FreeSpaceGb { get; set; }
        public double TotalSpaceGb { get; set; }
        public string DiskHealth { get; set; } = "Healthy";
    }

    public sealed class SupSyncStatusRow
    {
        public string SiteCode { get; set; } = string.Empty;
        public string SyncServer { get; set; } = string.Empty;
        public string SyncState { get; set; } = "Unknown";
        public DateTime? LastSyncTime { get; set; }
        public DateTime? LastSuccessfulSyncTime { get; set; }
        public int LastSyncErrorCode { get; set; }
        public string CatalogVersion { get; set; } = string.Empty;
        public string StatusSummary { get; set; } = string.Empty;
    }

    public sealed class SiteHealthSnapshot
    {
        public List<SiteComponentStatusRow> Components { get; set; } = new List<SiteComponentStatusRow>();
        public List<SiteSystemHealthRow> SiteSystems { get; set; } = new List<SiteSystemHealthRow>();
        public List<SupSyncStatusRow> SupSyncStatuses { get; set; } = new List<SupSyncStatusRow>();
        public List<PieSliceData> ComponentStatusSlices { get; set; } = new List<PieSliceData>();
        public List<PieSliceData> DiskHealthSlices { get; set; } = new List<PieSliceData>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Dashboard 13: Microsoft 365 Apps (Office 365) Client Dashboard ----

    public enum Office365AuditDimension
    {
        Channel,
        Version,
        Platform,
        ConfigMgrManaged,
        UpdateCurrency,
        ProductSuite
    }

    public sealed class Office365ClientRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string DistinguishedName { get; set; } = string.Empty;
        public string OperatingSystem { get; set; } = string.Empty;
        public string Channel { get; set; } = "Not Installed";
        public string CdnBaseUrl { get; set; } = string.Empty;
        public string VersionToReport { get; set; } = string.Empty;
        public string LatestKnownChannelVersion { get; set; } = string.Empty;
        public string VersionSource { get; set; } = "Unknown";
        public string UpdateCurrency { get; set; } = "Unknown";
        public string Platform { get; set; } = "Unknown";
        public string OfficeMgmtCom { get; set; } = "Unknown";
        public string UpdatesEnabled { get; set; } = "Unknown";
        public string SharedComputerLicensing { get; set; } = "No";
        public string ProductReleaseIds { get; set; } = string.Empty;
        public string ProductSuiteSummary { get; set; } = "Not Installed";
    }

    public sealed class Office365ScanResult
    {
        public List<Office365ClientRow> Rows { get; set; } = new List<Office365ClientRow>();
        public Dictionary<string, string> ChannelLatestVersions { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string VersionCurrencySource { get; set; } = "Peer Comparison";
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
    }

    // ---- Microsoft Defender and Endpoint Protection ----

    public enum DefenderAuditDimension
    {
        ProtectionHealth,
        SignatureCurrency,
        MdeOnboarding,
        ThreatStatus,
        RealTimeProtection,
        PendingActions,
        ClientVersion,
        EngineVersion,
        DeploymentState
    }

    public sealed class DefenderDeviceStatusRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
        public string OperatingSystem { get; set; } = string.Empty;
        public string OsBuild { get; set; } = string.Empty;
        public bool IsClient { get; set; }
        public bool IsActive { get; set; }

        // Endpoint Protection / Defender status from SMS_CombinedDeviceResources & HINV classes
        public bool? EpEnabled { get; set; }
        public bool? AntivirusEnabled { get; set; }
        public bool? AntispywareEnabled { get; set; }
        public bool? RtpEnabled { get; set; }
        public bool? BehaviorMonitorEnabled { get; set; }
        public bool? IoavProtectionEnabled { get; set; }
        public bool? NisEnabled { get; set; }
        public bool? OnAccessProtectionEnabled { get; set; }
        public string ClientVersion { get; set; } = string.Empty;
        public string EngineVersion { get; set; } = string.Empty;
        public string AntivirusSignatureVersion { get; set; } = string.Empty;
        public DateTime? AntivirusSignatureUpdated { get; set; }
        public string AntispywareSignatureVersion { get; set; } = string.Empty;
        public DateTime? AntispywareSignatureUpdated { get; set; }
        public int? ReportedSignatureAgeDays { get; set; }
        public DateTime? LastQuickScanEnd { get; set; }
        public DateTime? LastFullScanEnd { get; set; }
        public int? DeploymentStateCode { get; set; }
        public string DeploymentState { get; set; } = string.Empty;
        public int? DeploymentErrorCode { get; set; }
        public int? PolicyApplicationStateCode { get; set; }
        public string PolicyApplicationState { get; set; } = string.Empty;
        public uint ProductStatusMask { get; set; }
        public string ProductStatusSummary { get; set; } = string.Empty;
        public int? InfectionStatusCode { get; set; }
        public string InfectionStatus { get; set; } = string.Empty;
        public string LastThreatName { get; set; } = string.Empty;
        public DateTime? LastInfectionTime { get; set; }
        public bool PendingFullScan { get; set; }
        public bool PendingReboot { get; set; }
        public bool PendingOfflineScan { get; set; }
        public bool PendingManualSteps { get; set; }
        public bool? EpProtectedFlag { get; set; }
        public bool? EpAtRiskFlag { get; set; }
        public bool? EpUnhealthyFlag { get; set; }
        public bool? EpNotYetInstalledFlag { get; set; }
        public bool? EpRemediationFailedFlag { get; set; }

        // Microsoft Defender for Endpoint (MDE / Sense) Onboarding Status
        public int? MdeOnboardingStateCode { get; set; }
        public bool? MdeSenseRunning { get; set; }
        public DateTime? MdeLastConnected { get; set; }
        public string MdeOrgId { get; set; } = string.Empty;
        public string MdeOnboardingStatus { get; set; } = "Not Reported";

        // Analyzed Display Fields
        public string ProtectionHealth { get; set; } = "Unmanaged / No Data";
        public double? SignatureAgeDays { get; set; }
        public string SignatureAgeDisplay { get; set; } = string.Empty;
        public string SignatureCurrency { get; set; } = "No Signatures / Unknown";
        public string RealTimeProtection { get; set; } = "Not Reported";
        public string AntivirusEnabledLabel { get; set; } = "Unknown";
        public string PendingActionsSummary { get; set; } = "None";
    }

    public sealed class DefenderThreatEventRow
    {
        public string ResourceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string DetectionId { get; set; } = string.Empty;
        public string ThreatId { get; set; } = string.Empty;
        public string ThreatName { get; set; } = string.Empty;
        public int? SeverityId { get; set; }
        public string Severity { get; set; } = "Unknown";
        public int? CategoryId { get; set; }
        public string Category { get; set; } = "Unknown";
        public DateTime? DetectionTime { get; set; }
        public DateTime? ActionTime { get; set; }
        public int? DetectionSourceId { get; set; }
        public string DetectionSource { get; set; } = "Unknown";
        public int? CleaningActionId { get; set; }
        public string CleaningAction { get; set; } = "Unknown";
        public bool? ActionSuccess { get; set; }
        public string ActionOutcome { get; set; } = "Unknown";
        public string UserName { get; set; } = string.Empty;
        public string ProcessName { get; set; } = string.Empty;
        public string ResourcePath { get; set; } = string.Empty;
        public string ProductVersion { get; set; } = string.Empty;
        public uint PendingActionsMask { get; set; }
        public string PendingActions { get; set; } = "None";
        public int? ErrorCode { get; set; }
        public string ErrorCodeHex { get; set; } = string.Empty;
    }

    public sealed class DefenderDashboardSnapshot
    {
        public List<DefenderDeviceStatusRow> Devices { get; set; } = new List<DefenderDeviceStatusRow>();
        public List<DefenderThreatEventRow> Threats { get; set; } = new List<DefenderThreatEventRow>();
        public List<DeviceErrorEntry> Errors { get; set; } = new List<DeviceErrorEntry>();
        public bool HasAntimalwareHealthInventory { get; set; }
        public bool HasEndpointProtectionStatusInventory { get; set; }
        public bool HasMdeInventory { get; set; }
        public bool HasThreatHistoryInventory { get; set; }
        public string DataSourcesSummary { get; set; } = "SMS_CombinedDeviceResources";
        public int? ThreatRetentionDays { get; set; }
        public bool? ThreatRetentionTaskEnabled { get; set; }
        public string ThreatRetentionTaskName { get; set; } = string.Empty;
        public string ThreatRetentionBannerText { get; set; } = string.Empty;
    }
}
