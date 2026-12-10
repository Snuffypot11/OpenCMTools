using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using OpenCMTools.Connectors.Wmi;
using OpenCMTools.Core.Analytics;
using OpenCMTools.Core.Models;

namespace OpenCMTools.Connectors.SmsProvider
{
    public sealed partial class SmsProviderClient
    {
        // ---- Dashboard 7: Client Health & Activity ----

        public async Task<ClientHealthScanResult> GetClientHealthAsync(
            string server,
            string siteCode,
            IEnumerable<string> collectionIds,
            int staleDays = 14,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var ids = NormalizeIds(collectionIds);
            var resourceFilter = await ResolveCollectionResourceIdsAsync(server, ns, ids, ct).ConfigureAwait(false);
            var errors = new List<DeviceErrorEntry>();

            string siteVersion = string.Empty;
            try
            {
                var siteRows = await _wmi.QueryAsync(server, ns, $"SELECT SiteCode, Version FROM SMS_Site WHERE SiteCode = '{EscapeWql(siteCode)}'", ct: ct).ConfigureAwait(false);
                siteVersion = siteRows.Select(r => WmiClient.GetString(r, "Version")).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(siteVersion))
                {
                    var anySite = await _wmi.QueryAsync(server, ns, "SELECT Version FROM SMS_Site", ct: ct).ConfigureAwait(false);
                    siteVersion = anySite.Select(r => WmiClient.GetString(r, "Version")).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_Site", Message = $"Could not read site client version: {ex.Message}" });
            }

            var evalMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var evalRows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, Result FROM SMS_CH_EvalResult", ct: ct).ConfigureAwait(false);
                foreach (var er in evalRows)
                {
                    var rid = WmiClient.GetString(er, "ResourceID");
                    var res = GetNullableInt32(er, "Result");
                    if (!string.IsNullOrEmpty(rid) && res.HasValue)
                    {
                        evalMap[rid] = res.Value;
                    }
                }
            }
            catch
            {
                // Optional class; SMS_CombinedDeviceResources.ClientCheckPass is primary
            }

            var rawRows = new List<ClientHealthRow>();
            var combRows = await _wmi.QueryAsync(
                server,
                ns,
                "SELECT ResourceID, Name, Domain, SiteCode, IsClient, IsActive, IsObsolete, ClientVersion, ClientCheckPass, LastPolicyRequest, LastHardwareScan, LastSoftwareScan, LastActiveTime, ClientState FROM SMS_CombinedDeviceResources",
                ct: ct).ConfigureAwait(false);

            foreach (var r in combRows)
            {
                var rid = WmiClient.GetString(r, "ResourceID");
                if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                var checkPass = GetNullableInt32(r, "ClientCheckPass");
                if ((!checkPass.HasValue || checkPass.Value == 0) && evalMap.TryGetValue(rid, out var evalRes))
                {
                    checkPass = evalRes;
                }

                var clientState = WmiClient.GetInt32(r, "ClientState");
                var rebootText = ClientHealthAnalyzer.MapPendingRebootFlags(clientState);

                rawRows.Add(new ClientHealthRow
                {
                    ResourceId = rid,
                    Name = WmiClient.GetString(r, "Name"),
                    Domain = WmiClient.GetString(r, "Domain"),
                    SiteCode = WmiClient.GetString(r, "SiteCode"),
                    HasClient = WmiClient.GetBool(r, "IsClient"),
                    IsActive = WmiClient.GetBool(r, "IsActive"),
                    IsObsolete = WmiClient.GetBool(r, "IsObsolete"),
                    ClientVersion = WmiClient.GetString(r, "ClientVersion"),
                    ClientCheckResult = ClientHealthAnalyzer.MapClientCheckResult(checkPass),
                    LastPolicyRequest = WmiClient.GetDmtfDateTime(r, "LastPolicyRequest"),
                    LastHardwareScan = WmiClient.GetDmtfDateTime(r, "LastHardwareScan"),
                    LastSoftwareScan = WmiClient.GetDmtfDateTime(r, "LastSoftwareScan"),
                    LastActiveTime = WmiClient.GetDmtfDateTime(r, "LastActiveTime"),
                    HasPendingReboot = clientState > 0,
                    PendingRebootState = rebootText
                });
            }

            var analyzed = ClientHealthAnalyzer.Analyze(rawRows, siteVersion, staleDays);
            analyzed.Errors.AddRange(errors);
            return analyzed;
        }

        // ---- Dashboard 8: Deployment Status & Monitoring ----

        public async Task<DeploymentStatusSnapshot> GetDeploymentStatusSnapshotAsync(
            string server,
            string siteCode,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var errors = new List<DeviceErrorEntry>();
            var list = new List<DeploymentSummaryRow>();

            var rows = await _wmi.QueryAsync(
                server,
                ns,
                "SELECT DeploymentID, AssignmentID, SoftwareName, CollectionID, CollectionName, FeatureType, DeploymentIntent, NumberTargeted, NumberSuccess, NumberInProgress, NumberErrors, NumberOther, NumberUnknown, CreationTime, DeploymentTime, EnforcementDeadline FROM SMS_DeploymentSummary WHERE FeatureType = 1 OR FeatureType = 2 OR FeatureType = 7",
                ct: ct).ConfigureAwait(false);

            foreach (var r in rows)
            {
                var ftCode = WmiClient.GetInt32(r, "FeatureType");
                var intentCode = WmiClient.GetInt32(r, "DeploymentIntent");
                list.Add(new DeploymentSummaryRow
                {
                    DeploymentId = WmiClient.GetString(r, "DeploymentID"),
                    AssignmentId = WmiClient.GetString(r, "AssignmentID"),
                    SoftwareName = WmiClient.GetString(r, "SoftwareName"),
                    CollectionId = WmiClient.GetString(r, "CollectionID"),
                    CollectionName = WmiClient.GetString(r, "CollectionName"),
                    FeatureTypeCode = ftCode,
                    FeatureType = DeploymentStatusAnalyzer.MapFeatureType(ftCode),
                    IntentLabel = DeploymentStatusAnalyzer.MapIntent(intentCode),
                    TargetedCount = WmiClient.GetInt32(r, "NumberTargeted"),
                    SuccessCount = WmiClient.GetInt32(r, "NumberSuccess"),
                    InProgressCount = WmiClient.GetInt32(r, "NumberInProgress"),
                    ErrorCount = WmiClient.GetInt32(r, "NumberErrors"),
                    RequirementsNotMetCount = WmiClient.GetInt32(r, "NumberOther"),
                    UnknownCount = WmiClient.GetInt32(r, "NumberUnknown"),
                    CreationTime = WmiClient.GetDmtfDateTime(r, "CreationTime"),
                    DeploymentTime = WmiClient.GetDmtfDateTime(r, "DeploymentTime"),
                    EnforcementDeadline = WmiClient.GetDmtfDateTime(r, "EnforcementDeadline")
                });
            }

            var snap = DeploymentStatusAnalyzer.Analyze(list);
            snap.Errors.AddRange(errors);
            return snap;
        }

        public async Task<IReadOnlyList<DeploymentAssetDetailRow>> GetDeploymentAssetDetailsAsync(
            string server,
            string siteCode,
            string deploymentId,
            DeploymentFeatureType featureType,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var safeId = EscapeWql(deploymentId);
            var results = new List<DeploymentAssetDetailRow>();

            if (featureType == DeploymentFeatureType.Application)
            {
                string assignmentFilter = int.TryParse(deploymentId, out _)
                    ? $"AssignmentID = {safeId}"
                    : string.Empty;

                if (string.IsNullOrEmpty(assignmentFilter))
                {
                    try
                    {
                        var dep = await _wmi.QueryAsync(server, ns, $"SELECT AssignmentID FROM SMS_DeploymentSummary WHERE DeploymentID = '{safeId}'", ct: ct).ConfigureAwait(false);
                        var aid = dep.Select(r => WmiClient.GetString(r, "AssignmentID")).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                        if (!string.IsNullOrWhiteSpace(aid) && int.TryParse(aid, out _))
                        {
                            assignmentFilter = $"AssignmentID = {aid}";
                        }
                    }
                    catch { }
                }

                if (!string.IsNullOrEmpty(assignmentFilter))
                {
                    // Optional error detail lookup (SMS_AppDeploymentErrorAssetDetails carries the actual ErrorCode)
                    var errMap = new Dictionary<string, (long? ErrorCode, string DtName)>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        var errRows = await _wmi.QueryAsync(
                            server,
                            ns,
                            $"SELECT * FROM SMS_AppDeploymentErrorAssetDetails WHERE {assignmentFilter}",
                            ct: ct).ConfigureAwait(false);
                        foreach (var er in errRows)
                        {
                            var key = FirstNonEmpty(er, "MachineID", "ResourceID", "MachineName", "DeviceName");
                            if (!string.IsNullOrEmpty(key))
                            {
                                errMap[key] = (GetNullableInt64(er, "ErrorCode") ?? GetNullableInt64(er, "EnforcementErrorCode"), WmiClient.GetString(er, "DTName"));
                            }
                        }
                    }
                    catch { }

                    // Use SELECT * so column differences across MECM versions never trigger WMI Generic failure
                    var rows = await _wmi.QueryAsync(
                        server,
                        ns,
                        $"SELECT * FROM SMS_AppDeploymentAssetDetails WHERE {assignmentFilter}",
                        ct: ct).ConfigureAwait(false);

                    foreach (var r in rows)
                    {
                        var rid = FirstNonEmpty(r, "MachineID", "ResourceID");
                        var devName = FirstNonEmpty(r, "MachineName", "DeviceName");
                        var st = GetNullableInt32(r, "StatusType") ?? GetNullableInt32(r, "AppStatusType") ?? 4;
                        var enfState = GetNullableInt32(r, "EnforcementState");
                        var dtName = WmiClient.GetString(r, "DTName");

                        long? err = GetNullableInt64(r, "ErrorCode") ?? GetNullableInt64(r, "EnforcementErrorCode");
                        if (!err.HasValue)
                        {
                            if (!string.IsNullOrEmpty(rid) && errMap.TryGetValue(rid, out var e1)) err = e1.ErrorCode;
                            else if (!string.IsNullOrEmpty(devName) && errMap.TryGetValue(devName, out var e2)) err = e2.ErrorCode;
                        }

                        var enfText = MapAppEnforcementState(enfState);
                        var statusDesc = string.IsNullOrWhiteSpace(dtName)
                            ? enfText
                            : (string.IsNullOrWhiteSpace(enfText) ? dtName : $"{enfText} ({dtName})");

                        results.Add(new DeploymentAssetDetailRow
                        {
                            ResourceId = rid,
                            DeviceName = devName,
                            StatusCategory = MapAppStatusType(st),
                            StatusDescription = statusDesc,
                            ErrorCode = err,
                            ErrorCodeHex = LifecycleCatalogService.FormatHexErrorCode(err),
                            ErrorDescription = LifecycleCatalogService.DescribeCommonErrorCode(err),
                            LastMessageTime = WmiClient.GetDmtfDateTime(r, "StartTime")
                                ?? WmiClient.GetDmtfDateTime(r, "StatusTime")
                                ?? WmiClient.GetDmtfDateTime(r, "LastComplianceMessageTime")
                        });
                    }
                }
            }
            else
            {
                var rows = await _wmi.QueryAsync(
                    server,
                    ns,
                    $"SELECT * FROM SMS_ClassicDeploymentAssetDetails WHERE DeploymentID = '{safeId}'",
                    ct: ct).ConfigureAwait(false);

                var tsStepMap = new Dictionary<string, (string StepName, long? ExitCode)>(StringComparer.OrdinalIgnoreCase);
                if (featureType == DeploymentFeatureType.TaskSequence)
                {
                    try
                    {
                        var tsRows = await _wmi.QueryAsync(
                            server,
                            ns,
                            $"SELECT * FROM SMS_TaskSequenceExecutionStatus WHERE AdvertisementID = '{safeId}'",
                            ct: ct).ConfigureAwait(false);
                        foreach (var group in tsRows.GroupBy(x => FirstNonEmpty(x, "ResourceID", "MachineID"), StringComparer.OrdinalIgnoreCase))
                        {
                            var latest = group.OrderByDescending(x => WmiClient.GetDmtfDateTime(x, "ExecutionTime") ?? DateTime.MinValue).FirstOrDefault();
                            if (latest != null && !string.IsNullOrEmpty(group.Key))
                            {
                                tsStepMap[group.Key] = (WmiClient.GetString(latest, "ActionName"), GetNullableInt64(latest, "ExitCode"));
                            }
                        }
                    }
                    catch { }
                }

                foreach (var r in rows)
                {
                    var rid = FirstNonEmpty(r, "DeviceID", "ResourceID", "MachineID");
                    var devName = FirstNonEmpty(r, "DeviceName", "MachineName");
                    var st = GetNullableInt32(r, "StatusType") ?? 4;
                    tsStepMap.TryGetValue(rid, out var tsInfo);
                    var err = tsInfo.ExitCode;
                    results.Add(new DeploymentAssetDetailRow
                    {
                        ResourceId = rid,
                        DeviceName = devName,
                        StatusCategory = MapAppStatusType(st),
                        StatusDescription = WmiClient.GetString(r, "StatusDescription"),
                        ErrorCode = err,
                        ErrorCodeHex = LifecycleCatalogService.FormatHexErrorCode(err),
                        ErrorDescription = LifecycleCatalogService.DescribeCommonErrorCode(err),
                        LastStepName = tsInfo.StepName ?? string.Empty,
                        LastMessageTime = WmiClient.GetDmtfDateTime(r, "StatusTime")
                    });
                }
            }

            return results
                .OrderBy(r => r.StatusCategory == "Error" ? 0 : (r.StatusCategory == "In Progress" ? 1 : (r.StatusCategory == "Unknown" ? 2 : 3)))
                .ThenBy(r => r.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // ---- Dashboard 9: Compliance Baselines & Configuration Items ----

        public async Task<ComplianceBaselineScanResult> GetComplianceBaselinesAsync(
            string server,
            string siteCode,
            IEnumerable<string> collectionIds,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var ids = NormalizeIds(collectionIds);
            var resourceFilter = await ResolveCollectionResourceIdsAsync(server, ns, ids, ct).ConfigureAwait(false);
            var errors = new List<DeviceErrorEntry>();

            var baselineMap = new Dictionary<string, ComplianceBaselineSummary>(StringComparer.OrdinalIgnoreCase);

            // 1. Primary source: SMS_BaselineAssignment (strictly Configuration Baseline deployments)
            try
            {
                var assignRows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_BaselineAssignment", ct: ct).ConfigureAwait(false);
                foreach (var r in assignRows)
                {
                    var aid = WmiClient.GetString(r, "AssignmentID");
                    if (string.IsNullOrEmpty(aid)) continue;
                    baselineMap[aid] = new ComplianceBaselineSummary
                    {
                        AssignmentId = aid,
                        BaselineName = FirstNonEmpty(r, "AssignmentName", "BaselineName"),
                        CollectionId = FirstNonEmpty(r, "TargetCollectionID", "CollectionID"),
                        CollectionName = WmiClient.GetString(r, "CollectionName"),
                        LastEvaluationTime = WmiClient.GetDmtfDateTime(r, "LastModificationTime")
                    };
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_BaselineAssignment", Message = ex.Message });
            }

            // 2. Enrich summary counts from SMS_DeploymentSummary WHERE FeatureType = 6 (6 = Configuration Baseline)
            try
            {
                var sumRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT * FROM SMS_DeploymentSummary WHERE FeatureType = 6",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in sumRows)
                {
                    var aid = WmiClient.GetString(r, "AssignmentID");
                    if (string.IsNullOrEmpty(aid)) continue;
                    if (!baselineMap.TryGetValue(aid, out var bl))
                    {
                        bl = new ComplianceBaselineSummary
                        {
                            AssignmentId = aid,
                            BaselineName = FirstNonEmpty(r, "SoftwareName", "ApplicationName"),
                            CollectionId = WmiClient.GetString(r, "CollectionID"),
                            CollectionName = WmiClient.GetString(r, "CollectionName")
                        };
                        baselineMap[aid] = bl;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(bl.BaselineName)) bl.BaselineName = FirstNonEmpty(r, "SoftwareName", "ApplicationName");
                        if (string.IsNullOrWhiteSpace(bl.CollectionName)) bl.CollectionName = WmiClient.GetString(r, "CollectionName");
                        if (string.IsNullOrWhiteSpace(bl.CollectionId)) bl.CollectionId = WmiClient.GetString(r, "CollectionID");
                    }

                    bl.CompliantCount = WmiClient.GetInt32(r, "NumberSuccess");
                    bl.NonCompliantCount = WmiClient.GetInt32(r, "NumberOther");
                    bl.ErrorCount = WmiClient.GetInt32(r, "NumberErrors");
                    bl.UnknownCount = WmiClient.GetInt32(r, "NumberUnknown");
                    bl.LastEvaluationTime = WmiClient.GetDmtfDateTime(r, "SummarizationTime") ?? bl.LastEvaluationTime;
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_DeploymentSummary (FeatureType=6 Baseline)", Message = ex.Message });
            }

            var deviceRows = new List<ComplianceBaselineDeviceRow>();

            async Task QueryDcmDetailsAsync(string primaryClass, string? fallbackClass, string stateLabel)
            {
                IReadOnlyList<Dictionary<string, object?>>? rows = null;
                try
                {
                    rows = await _wmi.QueryAsync(server, ns, $"SELECT * FROM {primaryClass}", ct: ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (!string.IsNullOrEmpty(fallbackClass))
                    {
                        try
                        {
                            rows = await _wmi.QueryAsync(server, ns, $"SELECT * FROM {fallbackClass}", ct: ct).ConfigureAwait(false);
                        }
                        catch (Exception ex2)
                        {
                            errors.Add(new DeviceErrorEntry { Source = primaryClass, Message = ex2.Message });
                            return;
                        }
                    }
                    else
                    {
                        errors.Add(new DeviceErrorEntry { Source = primaryClass, Message = ex.Message });
                        return;
                    }
                }

                if (rows == null) return;
                foreach (var r in rows)
                {
                    var rid = FirstNonEmpty(r, "AssetID", "ResourceID", "ItemKey");
                    if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                    var aid = WmiClient.GetString(r, "AssignmentID");
                    // Only include rows tied to a Configuration Baseline (avoid unrelated DCM objects)
                    if (baselineMap.Count > 0 && !string.IsNullOrEmpty(aid) && !baselineMap.ContainsKey(aid))
                    {
                        continue;
                    }

                    baselineMap.TryGetValue(aid, out var bl);
                    var blName = !string.IsNullOrWhiteSpace(bl?.BaselineName)
                        ? bl!.BaselineName
                        : FirstNonEmpty(r, "BLName", "AssignmentName");

                    var errCode = GetNullableInt64(r, "ErrorCode");
                    var ciName = WmiClient.GetString(r, "CIName");
                    var ruleName = FirstNonEmpty(r, "RuleName", "RuleDescription", "ObjectName");
                    var nonCompSummary = string.IsNullOrWhiteSpace(ciName)
                        ? ruleName
                        : (string.IsNullOrWhiteSpace(ruleName) ? ciName : $"{ciName}: {ruleName}");

                    var errDesc = WmiClient.GetString(r, "ErrorDescription");
                    if (string.IsNullOrWhiteSpace(errDesc))
                    {
                        errDesc = LifecycleCatalogService.DescribeCommonErrorCode(errCode);
                    }

                    deviceRows.Add(new ComplianceBaselineDeviceRow
                    {
                        ResourceId = rid,
                        DeviceName = FirstNonEmpty(r, "AssetName", "DeviceName", "NetbiosName"),
                        AssignmentId = aid,
                        BaselineName = blName,
                        CollectionId = bl?.CollectionId ?? FirstNonEmpty(r, "TargetCollectionID", "CollectionID"),
                        CollectionName = bl?.CollectionName ?? string.Empty,
                        ComplianceState = stateLabel,
                        NonCompliantRules = stateLabel == "Compliant" ? string.Empty : nonCompSummary,
                        ErrorCode = errCode,
                        ErrorCodeHex = LifecycleCatalogService.FormatHexErrorCode(errCode),
                        ErrorDescription = errDesc,
                        LastComplianceTime = WmiClient.GetDmtfDateTime(r, "LastComplianceMessageTime")
                            ?? WmiClient.GetDmtfDateTime(r, "ComplianceDate")
                            ?? bl?.LastEvaluationTime
                    });
                }
            }

            await QueryDcmDetailsAsync("SMS_DCMDeploymentCompliantAssetDetails", "SMS_DCMDeploymentCompliantDetailsPerAsset", "Compliant").ConfigureAwait(false);
            await QueryDcmDetailsAsync("SMS_DCMDeploymentNonCompliantAssetDetails", "SMS_DCMDeploymentNonCompliantDetailsPerAsset", "Non-Compliant").ConfigureAwait(false);
            await QueryDcmDetailsAsync("SMS_DCMDeploymentErrorAssetDetails", "SMS_DCMDeploymentErrorDetailsPerAsset", "Error").ConfigureAwait(false);

            var filteredBaselines = ids.Count > 0
                ? baselineMap.Values.Where(b => ids.Contains(b.CollectionId, StringComparer.OrdinalIgnoreCase) ||
                                                deviceRows.Any(d => string.Equals(d.AssignmentId, b.AssignmentId, StringComparison.OrdinalIgnoreCase))).ToList()
                : baselineMap.Values.ToList();

            var result = ComplianceBaselineAnalyzer.Analyze(filteredBaselines, deviceRows);
            result.Errors.AddRange(errors);
            return result;
        }

        // ---- Dashboard 10: Windows 11 Readiness & OS Servicing Lifecycle ----

        public async Task<OsServicingScanResult> GetOsServicingReadinessAsync(
            string server,
            string siteCode,
            IEnumerable<string> collectionIds,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var ids = NormalizeIds(collectionIds);
            var resourceFilter = await ResolveCollectionResourceIdsAsync(server, ns, ids, ct).ConfigureAwait(false);
            var errors = new List<DeviceErrorEntry>();

            var sysRows = await _wmi.QueryAsync(
                server,
                ns,
                "SELECT ResourceID, Name, DistinguishedName, OperatingSystemNameandVersion, Build, BuildExt FROM SMS_R_System",
                ct: ct).ConfigureAwait(false);

            var osMap = new Dictionary<string, (string Caption, string Version)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, Caption, Version, BuildNumber FROM SMS_G_System_OPERATING_SYSTEM", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        var ver = WmiClient.GetString(r, "Version");
                        if (string.IsNullOrWhiteSpace(ver)) ver = WmiClient.GetString(r, "BuildNumber");
                        osMap[rid] = (WmiClient.GetString(r, "Caption"), ver);
                    }
                }
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_G_System_OPERATING_SYSTEM", Message = ex.Message }); }

            var fwMap = new Dictionary<string, (string Uefi, string SecureBoot)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, UEFI, SecureBoot FROM SMS_G_System_FIRMWARE", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        var uefiInt = GetNullableInt32(r, "UEFI");
                        var sbInt = GetNullableInt32(r, "SecureBoot");
                        string uefi = uefiInt == 1 ? "Enabled" : (uefiInt == 0 ? "Legacy BIOS" : "Unknown");
                        string sb = sbInt == 1 ? "Enabled" : (sbInt == 0 ? "Disabled" : "Unknown");
                        fwMap[rid] = (uefi, sb);
                    }
                }
            }
            catch { }

            var tpmMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, SpecVersion, IsEnabled_InitialValue, IsActivated_InitialValue FROM SMS_G_System_TPM", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        var specRaw = WmiClient.GetString(r, "SpecVersion");
                        var specShort = !string.IsNullOrWhiteSpace(specRaw) ? specRaw.Split(',')[0].Trim() : string.Empty;
                        var enabled = WmiClient.GetBool(r, "IsEnabled_InitialValue");
                        var activated = WmiClient.GetBool(r, "IsActivated_InitialValue");
                        tpmMap[rid] = (enabled && activated)
                            ? (string.IsNullOrWhiteSpace(specShort) ? "Enabled" : $"TPM {specShort} Ready")
                            : (enabled ? "Enabled (Not Activated)" : "Disabled");
                    }
                }
            }
            catch { }

            var diskMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, FreeSpace FROM SMS_G_System_LOGICAL_DISK WHERE DeviceID = 'C:'", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    var freeMb = GetNullableDouble(r, "FreeSpace");
                    if (!string.IsNullOrEmpty(rid) && freeMb.HasValue)
                    {
                        // SMS_G_System_LOGICAL_DISK.FreeSpace is stored in MB
                        diskMap[rid] = Math.Round(freeMb.Value / 1024.0, 1);
                    }
                }
            }
            catch { }

            var ramMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, TotalPhysicalMemory FROM SMS_G_System_X86_PC_MEMORY", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    var kb = GetNullableDouble(r, "TotalPhysicalMemory");
                    if (!string.IsNullOrEmpty(rid) && kb.HasValue)
                    {
                        ramMap[rid] = Math.Round(kb.Value / (1024.0 * 1024.0), 1);
                    }
                }
            }
            catch { }

            var upgMap = new Dictionary<string, (string UpgExU, string Reason, DateTime? Timestamp)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // SMS_G_System_UPGRADE_EXPERIENCE_INDICATORS exposes UpgExU, UpgExProp, Reason (not RedReason), Version, and TimeStamp.
                var rows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_UPGRADE_EXPERIENCE_INDICATORS", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (string.IsNullOrEmpty(rid)) continue;

                    var upgEx = FirstNonEmpty(r, "UpgExU", "UpgExProp");
                    var reason = FirstNonEmpty(r, "Reason", "RedReason");
                    var ts = WmiClient.GetDmtfDateTime(r, "TimeStamp");

                    if (!upgMap.TryGetValue(rid, out var existing) ||
                        (ts.HasValue && (!existing.Timestamp.HasValue || ts.Value >= existing.Timestamp.Value)) ||
                        (string.IsNullOrWhiteSpace(existing.UpgExU) && !string.IsNullOrWhiteSpace(upgEx)))
                    {
                        upgMap[rid] = (upgEx, reason, ts);
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_G_System_UPGRADE_EXPERIENCE_INDICATORS", Message = $"Upgrade Experience Indicators not populated in Hardware Inventory (using TPM/Secure Boot/RAM/Disk checks instead): {ex.Message}" });
            }

            // Tier 1 optional live MECM Product Lifecycle lookup (when populated by ConfigMgr)
            var mecmLifecycleByProduct = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var lcRows = await _wmi.QueryAsync(server, ns, "SELECT ProductName, ExtendedSupportEndDate, MainstreamSupportEndDate FROM SMS_ProductLifecycle", ct: ct).ConfigureAwait(false);
                foreach (var r in lcRows)
                {
                    var pname = WmiClient.GetString(r, "ProductName");
                    var eos = WmiClient.GetDmtfDateTime(r, "ExtendedSupportEndDate") ?? WmiClient.GetDmtfDateTime(r, "MainstreamSupportEndDate");
                    if (!string.IsNullOrWhiteSpace(pname) && eos.HasValue)
                    {
                        mecmLifecycleByProduct[pname.Trim()] = eos.Value;
                    }
                }
            }
            catch
            {
                // Optional MECM lifecycle class; falls back seamlessly to Local Override -> Built-In Catalog
            }

            var rawRows = new List<OsServicingReadinessRow>();
            foreach (var r in sysRows)
            {
                var rid = WmiClient.GetString(r, "ResourceID");
                if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                osMap.TryGetValue(rid, out var os);
                fwMap.TryGetValue(rid, out var fw);
                tpmMap.TryGetValue(rid, out var tpm);
                upgMap.TryGetValue(rid, out var upg);

                var osCaption = !string.IsNullOrWhiteSpace(os.Caption) ? os.Caption : WmiClient.GetString(r, "OperatingSystemNameandVersion");
                var osBuild = !string.IsNullOrWhiteSpace(os.Version) ? os.Version : FirstNonEmpty(r, "Build", "BuildExt");
                DateTime? mecmEos = null;
                if (!string.IsNullOrWhiteSpace(osCaption) && mecmLifecycleByProduct.TryGetValue(osCaption.Trim(), out var dt))
                {
                    mecmEos = dt;
                }

                rawRows.Add(new OsServicingReadinessRow
                {
                    ResourceId = rid,
                    Name = WmiClient.GetString(r, "Name"),
                    DistinguishedName = WmiClient.GetString(r, "DistinguishedName"),
                    OperatingSystem = osCaption,
                    OsBuild = osBuild,
                    EndOfServicingDate = mecmEos,
                    UpgExU = upg.UpgExU ?? string.Empty,
                    RedReason = upg.Reason ?? string.Empty,
                    TpmStatus = string.IsNullOrWhiteSpace(tpm) ? "Unknown" : tpm,
                    SecureBootStatus = string.IsNullOrWhiteSpace(fw.SecureBoot) ? "Unknown" : fw.SecureBoot,
                    FreeDiskGb = diskMap.TryGetValue(rid, out var diskGb) ? diskGb : (double?)null,
                    TotalRamGb = ramMap.TryGetValue(rid, out var ramGb) ? ramGb : (double?)null
                });
            }

            var result = OsServicingReadinessAnalyzer.Analyze(rawRows);
            result.Errors.AddRange(errors);
            return result;
        }

        // ---- Dashboard 11: Boundary Groups & Client Content Location Audit ----

        public async Task<BoundaryAuditSnapshot> GetBoundaryAuditSnapshotAsync(
            string server,
            string siteCode,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var errors = new List<DeviceErrorEntry>();

            var groupNamesById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var groupSiteSystems = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var ssRows = await _wmi.QueryAsync(server, ns, "SELECT GroupID, ServerNALPath FROM SMS_BoundaryGroupSiteSystems", ct: ct).ConfigureAwait(false);
                foreach (var r in ssRows)
                {
                    var gid = WmiClient.GetString(r, "GroupID");
                    var srv = ContentDistributionAnalyzer.ExtractServerNameFromNalPath(WmiClient.GetString(r, "ServerNALPath"));
                    if (string.IsNullOrEmpty(gid) || string.IsNullOrEmpty(srv)) continue;
                    if (!groupSiteSystems.TryGetValue(gid, out var list))
                    {
                        list = new List<string>();
                        groupSiteSystems[gid] = list;
                    }
                    if (!list.Contains(srv, StringComparer.OrdinalIgnoreCase)) list.Add(srv);
                }
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_BoundaryGroupSiteSystems", Message = ex.Message }); }

            var groups = new List<BoundaryGroupAuditRow>();
            var bgRows = await _wmi.QueryAsync(server, ns, "SELECT GroupID, Name, Description, MemberCount, SiteSystemCount, DefaultSiteCode FROM SMS_BoundaryGroup", ct: ct).ConfigureAwait(false);
            foreach (var r in bgRows)
            {
                var gid = WmiClient.GetString(r, "GroupID");
                var name = WmiClient.GetString(r, "Name");
                groupNamesById[gid] = name;
                groupSiteSystems.TryGetValue(gid, out var ssList);

                groups.Add(new BoundaryGroupAuditRow
                {
                    GroupId = gid,
                    GroupName = name,
                    Description = WmiClient.GetString(r, "Description"),
                    MemberCount = WmiClient.GetInt32(r, "MemberCount"),
                    SiteSystemCount = WmiClient.GetInt32(r, "SiteSystemCount"),
                    AssignedSiteSystems = ssList != null ? string.Join(", ", ssList) : string.Empty,
                    DefaultSiteCode = WmiClient.GetString(r, "DefaultSiteCode")
                });
            }

            var boundaryToGroups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var memRows = await _wmi.QueryAsync(server, ns, "SELECT GroupID, BoundaryID FROM SMS_BoundaryGroupMembers", ct: ct).ConfigureAwait(false);
                foreach (var r in memRows)
                {
                    var bid = WmiClient.GetString(r, "BoundaryID");
                    var gid = WmiClient.GetString(r, "GroupID");
                    if (string.IsNullOrEmpty(bid) || string.IsNullOrEmpty(gid)) continue;
                    var gName = groupNamesById.TryGetValue(gid, out var n) ? n : gid;
                    if (!boundaryToGroups.TryGetValue(bid, out var list))
                    {
                        list = new List<string>();
                        boundaryToGroups[bid] = list;
                    }
                    if (!list.Contains(gName, StringComparer.OrdinalIgnoreCase)) list.Add(gName);
                }
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_BoundaryGroupMembers", Message = ex.Message }); }

            var boundaries = new List<BoundaryItemRow>();
            var bRows = await _wmi.QueryAsync(server, ns, "SELECT BoundaryID, DisplayName, BoundaryType, Value, GroupCount FROM SMS_Boundary", ct: ct).ConfigureAwait(false);
            foreach (var r in bRows)
            {
                var bid = WmiClient.GetString(r, "BoundaryID");
                boundaryToGroups.TryGetValue(bid, out var gList);
                var gCount = gList != null ? gList.Count : WmiClient.GetInt32(r, "GroupCount");
                boundaries.Add(new BoundaryItemRow
                {
                    BoundaryId = bid,
                    DisplayName = WmiClient.GetString(r, "DisplayName"),
                    BoundaryType = BoundaryAuditAnalyzer.MapBoundaryType(WmiClient.GetInt32(r, "BoundaryType")),
                    Value = WmiClient.GetString(r, "Value"),
                    GroupCount = gCount,
                    GroupNames = gList != null ? string.Join(", ", gList) : string.Empty
                });
            }

            var clientNetRows = new List<(string ResourceId, string Name, string[] Subnets, string[] IpAddresses, string AdSite)>();
            try
            {
                var devRows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, Name, IPSubnets, IPAddresses, ADSiteName FROM SMS_R_System WHERE Client = 1", ct: ct).ConfigureAwait(false);
                foreach (var r in devRows)
                {
                    clientNetRows.Add((
                        WmiClient.GetString(r, "ResourceID"),
                        WmiClient.GetString(r, "Name"),
                        ExtractStringArray(r, "IPSubnets"),
                        ExtractStringArray(r, "IPAddresses"),
                        WmiClient.GetString(r, "ADSiteName")));
                }
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_R_System", Message = ex.Message }); }

            var snap = BoundaryAuditAnalyzer.Analyze(groups, boundaries, clientNetRows);
            snap.Errors.AddRange(errors);
            return snap;
        }

        // ---- Dashboard 12: MECM Site & Infrastructure Health ----

        public async Task<SiteHealthSnapshot> GetSiteHealthSnapshotAsync(
            string server,
            string siteCode,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var errors = new List<DeviceErrorEntry>();
            var components = new List<SiteComponentStatusRow>();
            var siteSystems = new List<SiteSystemHealthRow>();
            var supStatuses = new List<SupSyncStatusRow>();

            try
            {
                var compRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT SiteCode, MachineName, ComponentName, Status, State, Infos, Warnings, Errors, AvailabilityState FROM SMS_ComponentSummarizer WHERE TallyInterval = '0001128000100008'",
                    ct: ct).ConfigureAwait(false);

                if (compRows.Count == 0)
                {
                    compRows = await _wmi.QueryAsync(
                        server,
                        ns,
                        "SELECT SiteCode, MachineName, ComponentName, Status, State, Infos, Warnings, Errors, AvailabilityState FROM SMS_ComponentSummarizer",
                        ct: ct).ConfigureAwait(false);
                }

                // Deduplicate by SiteCode + MachineName + ComponentName keeping highest severity
                var dedup = new Dictionary<string, SiteComponentStatusRow>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in compRows)
                {
                    var sc = WmiClient.GetString(r, "SiteCode");
                    var mach = WmiClient.GetString(r, "MachineName");
                    var cname = WmiClient.GetString(r, "ComponentName");
                    var key = $"{sc}|{mach}|{cname}";
                    var row = new SiteComponentStatusRow
                    {
                        SiteCode = sc,
                        MachineName = mach,
                        ComponentName = cname,
                        Status = SiteHealthAnalyzer.MapSummarizerStatus(WmiClient.GetInt32(r, "Status")),
                        State = SiteHealthAnalyzer.MapComponentState(WmiClient.GetInt32(r, "State")),
                        Infos = WmiClient.GetInt32(r, "Infos"),
                        Warnings = WmiClient.GetInt32(r, "Warnings"),
                        Errors = WmiClient.GetInt32(r, "Errors"),
                        AvailabilityState = SiteHealthAnalyzer.MapAvailabilityState(WmiClient.GetInt32(r, "AvailabilityState"))
                    };

                    if (!dedup.TryGetValue(key, out var existing) || row.Errors > existing.Errors)
                    {
                        dedup[key] = row;
                    }
                }
                components.AddRange(dedup.Values);
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_ComponentSummarizer", Message = ex.Message }); }

            try
            {
                var sysRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT * FROM SMS_SiteSystemSummarizer",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in sysRows)
                {
                    var freeKb = WmiClient.GetInt64(r, "BytesFree");
                    var totalKb = WmiClient.GetInt64(r, "BytesTotal");
                    var objType = WmiClient.GetInt32(r, "ObjectType");
                    var siteObj = WmiClient.GetString(r, "SiteObject");
                    siteSystems.Add(new SiteSystemHealthRow
                    {
                        SiteCode = WmiClient.GetString(r, "SiteCode"),
                        SiteSystem = ContentDistributionAnalyzer.ExtractServerNameFromNalPath(WmiClient.GetString(r, "SiteSystem")),
                        Role = WmiClient.GetString(r, "Role"),
                        StorageObject = SiteHealthAnalyzer.MapStorageObjectType(objType, siteObj),
                        Status = SiteHealthAnalyzer.MapSummarizerStatus(WmiClient.GetInt32(r, "Status")),
                        PercentFree = WmiClient.GetInt32(r, "PercentFree"),
                        // BytesFree/BytesTotal in SMS_SiteSystemSummarizer are reported in KB
                        FreeSpaceGb = Math.Round(freeKb / (1024.0 * 1024.0), 1),
                        TotalSpaceGb = Math.Round(totalKb / (1024.0 * 1024.0), 1)
                    });
                }
            }
            catch (Exception ex) { errors.Add(new DeviceErrorEntry { Source = "SMS_SiteSystemSummarizer", Message = ex.Message }); }

            try
            {
                // Use SELECT * (SMS_SUPSyncStatus uses WSUSServerName, not SyncServer)
                var supRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT * FROM SMS_SUPSyncStatus",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in supRows)
                {
                    var stateCode = WmiClient.GetInt32(r, "LastSyncState");
                    var errCode = WmiClient.GetInt32(r, "LastSyncErrorCode");
                    var catVer = WmiClient.GetString(r, "SyncCatalogVersion");
                    var summary = errCode == 0
                        ? (string.IsNullOrWhiteSpace(catVer) ? "Healthy" : $"Healthy (Catalog v{catVer})")
                        : LifecycleCatalogService.FormatHexErrorCode(errCode);

                    supStatuses.Add(new SupSyncStatusRow
                    {
                        SiteCode = WmiClient.GetString(r, "SiteCode"),
                        SyncServer = FirstNonEmpty(r, "WSUSServerName", "SyncServer", "WSUSSourceServer"),
                        SyncState = SiteHealthAnalyzer.MapSupSyncStatus(stateCode),
                        LastSyncTime = WmiClient.GetDmtfDateTime(r, "LastSyncStateTime"),
                        LastSuccessfulSyncTime = WmiClient.GetDmtfDateTime(r, "LastSuccessfulSyncTime"),
                        LastSyncErrorCode = errCode,
                        CatalogVersion = catVer,
                        StatusSummary = summary
                    });
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_SUPSyncStatus", Message = $"Software Update Point sync status unavailable (SUP may not be configured): {ex.Message}" });
            }

            var snap = SiteHealthAnalyzer.Analyze(components, siteSystems, supStatuses);
            snap.Errors.AddRange(errors);
            return snap;
        }

        // ---- Dashboard 13: Microsoft 365 Apps (Office 365) Client Dashboard ----

        public async Task<Office365ScanResult> GetOffice365InventoryAsync(
            string server,
            string siteCode,
            IEnumerable<string> collectionIds,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var ids = NormalizeIds(collectionIds);
            var resourceFilter = await ResolveCollectionResourceIdsAsync(server, ns, ids, ct).ConfigureAwait(false);
            var errors = new List<DeviceErrorEntry>();
            var localOverride = LifecycleCatalogService.TryLoadLocalOverride();

            var sysRows = await _wmi.QueryAsync(
                server,
                ns,
                "SELECT ResourceID, Name, DistinguishedName, OperatingSystemNameandVersion FROM SMS_R_System",
                ct: ct).ConfigureAwait(false);

            var o365Map = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_OFFICE365PROPLUSCONFIGURATIONS", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        o365Map[rid] = r;
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_G_System_OFFICE365PROPLUSCONFIGURATIONS", Message = $"Microsoft 365 Apps hardware inventory class unavailable or not enabled: {ex.Message}" });
            }

            // Detect legacy MSI Office installs via Add/Remove Programs for devices missing C2R inventory
            var legacyOfficeMap = new Dictionary<string, (string DisplayName, string Version, string Arch)>(StringComparer.OrdinalIgnoreCase);
            async Task ScanLegacyOfficeArpAsync(string arpClass, string arch)
            {
                try
                {
                    var rows = await _wmi.QueryAsync(
                        server,
                        ns,
                        $"SELECT ResourceID, DisplayName, Version FROM {arpClass} WHERE DisplayName LIKE 'Microsoft Office Standard%' OR DisplayName LIKE 'Microsoft Office Professional%' OR DisplayName LIKE 'Microsoft Office LTSC%'",
                        ct: ct).ConfigureAwait(false);
                    foreach (var r in rows)
                    {
                        var rid = WmiClient.GetString(r, "ResourceID");
                        if (!string.IsNullOrEmpty(rid) && !o365Map.ContainsKey(rid) && !legacyOfficeMap.ContainsKey(rid))
                        {
                            legacyOfficeMap[rid] = (WmiClient.GetString(r, "DisplayName"), WmiClient.GetString(r, "Version"), arch);
                        }
                    }
                }
                catch { }
            }

            await ScanLegacyOfficeArpAsync("SMS_G_System_ADD_REMOVE_PROGRAMS_64", "x64").ConfigureAwait(false);
            await ScanLegacyOfficeArpAsync("SMS_G_System_ADD_REMOVE_PROGRAMS", "x86").ConfigureAwait(false);

            // Tier 1 live version currency: inspect active non-superseded Microsoft 365 Apps updates in MECM SUP
            var mecmSupLatestByChannel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var supUpdates = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT LocalizedDisplayName FROM SMS_SoftwareUpdate WHERE IsSuperseded = 0 AND IsExpired = 0 AND (LocalizedDisplayName LIKE '%Microsoft 365 Apps Update%' OR LocalizedDisplayName LIKE '%Office 365 Client Update%')",
                    ct: ct).ConfigureAwait(false);

                foreach (var u in supUpdates)
                {
                    var title = WmiClient.GetString(u, "LocalizedDisplayName");
                    var channel = LifecycleCatalogService.NormalizeFriendlyChannelName(title);
                    var ver = LifecycleCatalogService.TryExtractVersionFromTitle(title);
                    if (!string.IsNullOrWhiteSpace(channel) && !string.IsNullOrWhiteSpace(ver))
                    {
                        if (!mecmSupLatestByChannel.TryGetValue(channel!, out var cur) ||
                            LifecycleCatalogService.CompareVersions(ver, cur) > 0)
                        {
                            mecmSupLatestByChannel[channel!] = ver!;
                        }
                    }
                }
            }
            catch
            {
                // SUP M365 updates may not be synced; Analyzer cleanly falls back to Local Override -> Peer Highest
            }

            var rawRows = new List<Office365ClientRow>();
            foreach (var r in sysRows)
            {
                var rid = WmiClient.GetString(r, "ResourceID");
                if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                var devName = WmiClient.GetString(r, "Name");
                var dn = WmiClient.GetString(r, "DistinguishedName");
                var os = WmiClient.GetString(r, "OperatingSystemNameandVersion");

                if (o365Map.TryGetValue(rid, out var cfg))
                {
                    var cdn = WmiClient.GetString(cfg, "CDNBaseUrl");
                    var gpoCh = WmiClient.GetString(cfg, "GPOChannel");
                    var updCh = WmiClient.GetString(cfg, "UpdateChannel");
                    var channel = LifecycleCatalogService.DecodeOffice365Channel(cdn, gpoCh, updCh, localOverride);
                    var platform = WmiClient.GetString(cfg, "Platform");
                    var mgmtCom = GetNullableBoolString(cfg, "OfficeMgmtCOM", "Managed by ConfigMgr", "Unmanaged / CDN");
                    var updEnabled = GetNullableBoolString(cfg, "UpdatesEnabled", "Enabled", "Disabled");
                    var scl = GetNullableBoolString(cfg, "SharedComputerLicensing", "Yes", "No");

                    rawRows.Add(new Office365ClientRow
                    {
                        ResourceId = rid,
                        Name = devName,
                        DistinguishedName = dn,
                        OperatingSystem = os,
                        Channel = channel,
                        CdnBaseUrl = cdn,
                        VersionToReport = WmiClient.GetString(cfg, "VersionToReport"),
                        Platform = string.IsNullOrWhiteSpace(platform) ? "Unknown" : platform.Trim().ToLowerInvariant(),
                        OfficeMgmtCom = mgmtCom,
                        UpdatesEnabled = updEnabled,
                        SharedComputerLicensing = scl,
                        ProductReleaseIds = WmiClient.GetString(cfg, "ProductReleaseIds")
                    });
                }
                else if (legacyOfficeMap.TryGetValue(rid, out var legacy))
                {
                    rawRows.Add(new Office365ClientRow
                    {
                        ResourceId = rid,
                        Name = devName,
                        DistinguishedName = dn,
                        OperatingSystem = os,
                        Channel = "Legacy MSI Office",
                        VersionToReport = legacy.Version,
                        Platform = legacy.Arch,
                        OfficeMgmtCom = "N/A (MSI)",
                        UpdatesEnabled = "Windows Update / WSUS",
                        SharedComputerLicensing = "No",
                        ProductReleaseIds = legacy.DisplayName
                    });
                }
                else
                {
                    rawRows.Add(new Office365ClientRow
                    {
                        ResourceId = rid,
                        Name = devName,
                        DistinguishedName = dn,
                        OperatingSystem = os,
                        Channel = "Not Installed",
                        VersionToReport = string.Empty,
                        Platform = "N/A",
                        OfficeMgmtCom = "N/A",
                        UpdatesEnabled = "N/A",
                        SharedComputerLicensing = "No"
                    });
                }
            }

            var result = Office365AppsAnalyzer.Analyze(rawRows, mecmSupLatestByChannel, localOverride);
            result.Errors.AddRange(errors);
            return result;
        }

        // ---- Dashboard 14: Microsoft Defender and Endpoint Protection ----

        public async Task<DefenderDashboardSnapshot> GetDefenderSnapshotAsync(
            string server,
            string siteCode,
            IEnumerable<string> collectionIds,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var ids = NormalizeIds(collectionIds);
            var resourceFilter = await ResolveCollectionResourceIdsAsync(server, ns, ids, ct).ConfigureAwait(false);
            var errors = new List<DeviceErrorEntry>();

            // 1. Primary device & EP status telemetry from SMS_CombinedDeviceResources
            List<Dictionary<string, object?>> combRows;
            try
            {
                combRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT ResourceID, Name, Domain, IsClient, IsActive, " +
                    "EPEnabled, EPAntivirusEnabled, EPAntispywareEnabled, EPClientVersion, EPEngineVersion, " +
                    "EPAntivirusSignatureLastVersion, EPAntivirusSignatureLastUpdateDateTime, " +
                    "EPAntispywareSignatureLastVersion, EPAntispywareSignatureLastUpdateDateTime, " +
                    "EPDeploymentState, EPDeploymentDescription, EPDeploymentErrorCode, " +
                    "EPPolicyApplicationState, EPPolicyApplicationDescription, EPPolicyApplicationErrorCode, " +
                    "EPProductStatus, EPLastQuickScanDateTimeEnd, EPLastFullScanDateTimeEnd, " +
                    "EPInfectionStatus, EPLastThreatName, EPLastInfectionTime, " +
                    "EPPendingFullScan, EPPendingReboot, EPPendingOfflineScan, EPPendingManualSteps " +
                    "FROM SMS_CombinedDeviceResources",
                    ct: ct).ConfigureAwait(false);
            }
            catch
            {
                // Fallback for older MECM schema builds missing newer EP columns
                combRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT * FROM SMS_CombinedDeviceResources",
                    ct: ct).ConfigureAwait(false);
            }

            // Optional OS info from SMS_R_System
            var osMap = new Dictionary<string, (string Os, string Build)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var sysRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT ResourceID, OperatingSystemNameandVersion, Build FROM SMS_R_System",
                    ct: ct).ConfigureAwait(false);
                foreach (var sr in sysRows)
                {
                    var rid = WmiClient.GetString(sr, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        osMap[rid] = (WmiClient.GetString(sr, "OperatingSystemNameandVersion"), WmiClient.GetString(sr, "Build"));
                    }
                }
            }
            catch { }

            // 2. Optional Hardware Inventory: SMS_G_System_AntimalwareHealthStatus (RTP/engine details + sig age)
            bool hasAmHealth = false;
            var amHealthMap = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_AntimalwareHealthStatus", ct: ct).ConfigureAwait(false);
                hasAmHealth = true;
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid)) amHealthMap[rid] = r;
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry
                {
                    Source = "SMS_G_System_AntimalwareHealthStatus",
                    Message = $"Antimalware Health inventory class unavailable (optional): {ex.Message}"
                });
            }

            // 3. Optional Hardware Inventory: SMS_G_System_EndpointProtectionStatus
            bool hasEpStatus = false;
            var epStatusMap = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_EndpointProtectionStatus", ct: ct).ConfigureAwait(false);
                hasEpStatus = true;
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid)) epStatusMap[rid] = r;
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry
                {
                    Source = "SMS_G_System_EndpointProtectionStatus",
                    Message = $"Endpoint Protection Status inventory class unavailable (optional): {ex.Message}"
                });
            }

            // 4. Optional Hardware Inventory: SMS_G_System_AdvancedThreatProtectionHealthStatus (MDE / Sense onboarding)
            bool hasMde = false;
            var mdeMap = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_AdvancedThreatProtectionHealthStatus", ct: ct).ConfigureAwait(false);
                hasMde = true;
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid)) mdeMap[rid] = r;
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry
                {
                    Source = "SMS_G_System_AdvancedThreatProtectionHealthStatus",
                    Message = $"MDE / Sense onboarding class unavailable (optional): {ex.Message}"
                });
            }

            var rawDevices = new List<DefenderDeviceStatusRow>();
            var deviceNameByRid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var r in combRows)
            {
                var rid = WmiClient.GetString(r, "ResourceID");
                if (string.IsNullOrEmpty(rid)) continue;
                var devName = WmiClient.GetString(r, "Name");
                if (!string.IsNullOrEmpty(devName)) deviceNameByRid[rid] = devName;

                if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                osMap.TryGetValue(rid, out var osTuple);

                var row = new DefenderDeviceStatusRow
                {
                    ResourceId = rid,
                    Name = devName,
                    Domain = WmiClient.GetString(r, "Domain"),
                    OperatingSystem = osTuple.Os ?? string.Empty,
                    OsBuild = osTuple.Build ?? string.Empty,
                    IsClient = GetNullableBool(r, "IsClient") ?? false,
                    IsActive = GetNullableBool(r, "IsActive") ?? false,
                    EpEnabled = GetNullableBool(r, "EPEnabled"),
                    AntivirusEnabled = GetNullableBool(r, "EPAntivirusEnabled"),
                    AntispywareEnabled = GetNullableBool(r, "EPAntispywareEnabled"),
                    ClientVersion = WmiClient.GetString(r, "EPClientVersion"),
                    EngineVersion = WmiClient.GetString(r, "EPEngineVersion"),
                    AntivirusSignatureVersion = WmiClient.GetString(r, "EPAntivirusSignatureLastVersion"),
                    AntivirusSignatureUpdated = WmiClient.GetDmtfDateTime(r, "EPAntivirusSignatureLastUpdateDateTime"),
                    AntispywareSignatureVersion = WmiClient.GetString(r, "EPAntispywareSignatureLastVersion"),
                    AntispywareSignatureUpdated = WmiClient.GetDmtfDateTime(r, "EPAntispywareSignatureLastUpdateDateTime"),
                    LastQuickScanEnd = WmiClient.GetDmtfDateTime(r, "EPLastQuickScanDateTimeEnd"),
                    LastFullScanEnd = WmiClient.GetDmtfDateTime(r, "EPLastFullScanDateTimeEnd"),
                    DeploymentStateCode = GetNullableInt32(r, "EPDeploymentState"),
                    DeploymentErrorCode = GetNullableInt32(r, "EPDeploymentErrorCode"),
                    PolicyApplicationStateCode = GetNullableInt32(r, "EPPolicyApplicationState"),
                    ProductStatusMask = GetNullableUInt32(r, "EPProductStatus") ?? 0u,
                    InfectionStatusCode = GetNullableInt32(r, "EPInfectionStatus"),
                    LastThreatName = WmiClient.GetString(r, "EPLastThreatName"),
                    LastInfectionTime = WmiClient.GetDmtfDateTime(r, "EPLastInfectionTime"),
                    PendingFullScan = GetNullableBool(r, "EPPendingFullScan") ?? false,
                    PendingReboot = GetNullableBool(r, "EPPendingReboot") ?? false,
                    PendingOfflineScan = GetNullableBool(r, "EPPendingOfflineScan") ?? false,
                    PendingManualSteps = GetNullableBool(r, "EPPendingManualSteps") ?? false
                };

                var depDesc = WmiClient.GetString(r, "EPDeploymentDescription");
                if (!string.IsNullOrWhiteSpace(depDesc)) row.DeploymentState = depDesc;
                var polDesc = WmiClient.GetString(r, "EPPolicyApplicationDescription");
                if (!string.IsNullOrWhiteSpace(polDesc)) row.PolicyApplicationState = polDesc;

                if (amHealthMap.TryGetValue(rid, out var am))
                {
                    row.EpEnabled ??= GetNullableBool(am, "Enabled");
                    row.AntivirusEnabled ??= GetNullableBool(am, "AntivirusEnabled");
                    row.AntispywareEnabled ??= GetNullableBool(am, "AntispywareEnabled");
                    row.RtpEnabled ??= GetNullableBool(am, "RtpEnabled");
                    row.OnAccessProtectionEnabled ??= GetNullableBool(am, "OnAccessProtectionEnabled");
                    row.BehaviorMonitorEnabled ??= GetNullableBool(am, "BehaviorMonitorEnabled");
                    row.IoavProtectionEnabled ??= GetNullableBool(am, "IoavProtectionEnabled");
                    row.NisEnabled ??= GetNullableBool(am, "NisEnabled");
                    if (string.IsNullOrWhiteSpace(row.ClientVersion)) row.ClientVersion = WmiClient.GetString(am, "Version");
                    if (string.IsNullOrWhiteSpace(row.EngineVersion)) row.EngineVersion = WmiClient.GetString(am, "EngineVersion");
                    if (string.IsNullOrWhiteSpace(row.AntivirusSignatureVersion)) row.AntivirusSignatureVersion = WmiClient.GetString(am, "AntivirusSignatureVersion");
                    row.AntivirusSignatureUpdated ??= WmiClient.GetDmtfDateTime(am, "AntivirusSignatureUpdateDateTime");
                    row.ReportedSignatureAgeDays ??= GetNullableInt32(am, "AntivirusSignatureAge");
                    row.LastQuickScanEnd ??= WmiClient.GetDmtfDateTime(am, "LastQuickScanDateTimeEnd");
                    row.LastFullScanEnd ??= WmiClient.GetDmtfDateTime(am, "LastFullScanDateTimeEnd");
                }

                if (epStatusMap.TryGetValue(rid, out var ep))
                {
                    row.EpProtectedFlag = GetNullableBool(ep, "Protected");
                    row.EpAtRiskFlag = GetNullableBool(ep, "AtRisk");
                    row.EpUnhealthyFlag = GetNullableBool(ep, "Unhealthy");
                    row.EpNotYetInstalledFlag = GetNullableBool(ep, "NotYetInstalled");
                    row.EpRemediationFailedFlag = GetNullableBool(ep, "AmRemediationFailed");
                    if (GetNullableBool(ep, "AmFullscanRequired") == true) row.PendingFullScan = true;
                    if (GetNullableBool(ep, "AmRestartRequired") == true || GetNullableBool(ep, "PendingReboot") == true) row.PendingReboot = true;
                    if (GetNullableBool(ep, "AmOfflineScanRequired") == true) row.PendingOfflineScan = true;
                    if (GetNullableBool(ep, "AmManualStepsRequired") == true) row.PendingManualSteps = true;
                }

                if (mdeMap.TryGetValue(rid, out var mde))
                {
                    row.MdeOnboardingStateCode = GetNullableInt32(mde, "OnboardingState");
                    row.MdeSenseRunning = GetNullableBool(mde, "SenseIsRunning");
                    row.MdeLastConnected = WmiClient.GetDmtfDateTime(mde, "LastConnected");
                    row.MdeOrgId = WmiClient.GetString(mde, "OrgId");
                }

                rawDevices.Add(row);
            }

            // 5. Optional Hardware Inventory / EP State: SMS_G_System_Threats (Detection history)
            bool hasThreats = false;
            var rawThreats = new List<DefenderThreatEventRow>();
            try
            {
                var threatRows = await _wmi.QueryAsync(server, ns, "SELECT * FROM SMS_G_System_Threats", ct: ct).ConfigureAwait(false);
                hasThreats = true;
                foreach (var tr in threatRows)
                {
                    var rid = WmiClient.GetString(tr, "ResourceID");
                    if (string.IsNullOrEmpty(rid)) continue;
                    if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                    deviceNameByRid.TryGetValue(rid, out var dName);
                    rawThreats.Add(new DefenderThreatEventRow
                    {
                        ResourceId = rid,
                        DeviceName = string.IsNullOrWhiteSpace(dName) ? rid : dName!,
                        DetectionId = WmiClient.GetString(tr, "DetectionID"),
                        ThreatId = WmiClient.GetString(tr, "ThreatID"),
                        ThreatName = WmiClient.GetString(tr, "ThreatName"),
                        SeverityId = GetNullableInt32(tr, "SeverityID"),
                        CategoryId = GetNullableInt32(tr, "CategoryID"),
                        DetectionTime = WmiClient.GetDmtfDateTime(tr, "DetectionTime"),
                        ActionTime = WmiClient.GetDmtfDateTime(tr, "ActionTime"),
                        DetectionSourceId = GetNullableInt32(tr, "DetectionSource"),
                        CleaningActionId = GetNullableInt32(tr, "CleaningAction"),
                        ActionSuccess = GetNullableBool(tr, "ActionSuccess"),
                        UserName = WmiClient.GetString(tr, "UserName"),
                        ProcessName = WmiClient.GetString(tr, "Process"),
                        ResourcePath = WmiClient.GetString(tr, "Path"),
                        ProductVersion = WmiClient.GetString(tr, "ProductVersion"),
                        PendingActionsMask = GetNullableUInt32(tr, "PendingActions") ?? 0u,
                        ErrorCode = GetNullableInt32(tr, "ErrorCode")
                    });
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry
                {
                    Source = "SMS_G_System_Threats",
                    Message = $"Defender threat history class unavailable (optional): {ex.Message}"
                });
            }

            // 6. Optional Site Maintenance Task check: SMS_SCI_SQLTask ("Delete Aged Threat Data")
            int? threatRetentionDays = null;
            bool? threatRetentionTaskEnabled = null;
            string threatRetentionTaskName = string.Empty;
            try
            {
                var safeSiteCode = EscapeWql(siteCode);
                var sciRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    $"SELECT ItemName, TaskName, SiteCode, Enabled, DeleteOlderThan, FileType FROM SMS_SCI_SQLTask WHERE SiteCode = '{safeSiteCode}' AND FileType = 2",
                    ct: ct).ConfigureAwait(false);

                if (sciRows.Count == 0)
                {
                    sciRows = await _wmi.QueryAsync(
                        server,
                        ns,
                        $"SELECT ItemName, TaskName, SiteCode, Enabled, DeleteOlderThan, FileType FROM SMS_SCI_SQLTask WHERE SiteCode = '{safeSiteCode}'",
                        ct: ct).ConfigureAwait(false);
                }

                if (sciRows.Count == 0)
                {
                    sciRows = await _wmi.QueryAsync(
                        server,
                        ns,
                        "SELECT * FROM SMS_SCI_SQLTask",
                        ct: ct).ConfigureAwait(false);
                }

                var bestTask = sciRows
                    .Select(r => new
                    {
                        Row = r,
                        TaskName = WmiClient.GetString(r, "TaskName"),
                        ItemName = WmiClient.GetString(r, "ItemName"),
                        RowSiteCode = WmiClient.GetString(r, "SiteCode"),
                        FileType = GetNullableInt32(r, "FileType")
                    })
                    .Where(x => DefenderHealthAnalyzer.IsDeleteAgedThreatDataTask(x.TaskName, x.ItemName))
                    .OrderByDescending(x => x.FileType == 2 ? 1 : 0)
                    .ThenByDescending(x => string.Equals(x.RowSiteCode, siteCode, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(x =>
                        string.Equals(x.TaskName, "Delete Aged Threat Data", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(x.ItemName, "Delete Aged Threat Data", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .FirstOrDefault();

                if (bestTask != null)
                {
                    threatRetentionTaskEnabled = GetNullableBool(bestTask.Row, "Enabled");
                    threatRetentionDays = GetNullableInt32(bestTask.Row, "DeleteOlderThan");
                    threatRetentionTaskName = FirstNonEmpty(bestTask.Row, "TaskName", "ItemName");
                }
            }
            catch
            {
                // Non-fatal: analysts without Site Configuration RBA rights fall back cleanly to the banner default notice
            }

            var analyzed = DefenderHealthAnalyzer.Analyze(rawDevices, rawThreats);
            analyzed.HasAntimalwareHealthInventory = hasAmHealth;
            analyzed.HasEndpointProtectionStatusInventory = hasEpStatus;
            analyzed.HasMdeInventory = hasMde;
            analyzed.HasThreatHistoryInventory = hasThreats;
            analyzed.ThreatRetentionDays = threatRetentionDays;
            analyzed.ThreatRetentionTaskEnabled = threatRetentionTaskEnabled;
            analyzed.ThreatRetentionTaskName = threatRetentionTaskName;
            analyzed.ThreatRetentionBannerText = DefenderHealthAnalyzer.FormatThreatRetentionBanner(
                threatRetentionDays,
                threatRetentionTaskEnabled,
                threatRetentionTaskName);

            var srcParts = new List<string> { "CombinedDeviceResources" };
            if (hasAmHealth) srcParts.Add("AntimalwareHealth");
            if (hasEpStatus) srcParts.Add("EndpointProtectionStatus");
            if (hasMde) srcParts.Add("MDE/Sense");
            if (hasThreats) srcParts.Add("Threats");
            analyzed.DataSourcesSummary = $"Sources: {string.Join(" + ", srcParts)}";

            analyzed.Errors.AddRange(errors);
            return analyzed;
        }

        // ---- Device Collection Folder Tree & Creation ----

        public async Task<SmsCollectionTreeSnapshot> GetDeviceCollectionTreeAsync(
            string server,
            string siteCode,
            CancellationToken ct = default)
        {
            var ns = SiteNamespace(siteCode);
            var snapshot = new SmsCollectionTreeSnapshot();
            var folderMap = new Dictionary<int, SmsCollectionFolderNode>
            {
                [0] = snapshot.RootFolder
            };

            // 1. Load Device Collection Folders (ObjectType = 5000)
            try
            {
                var nodeRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT ContainerNodeID, Name, ParentContainerNodeID FROM SMS_ObjectContainerNode WHERE ObjectType = 5000",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in nodeRows)
                {
                    var id = WmiClient.GetInt32(r, "ContainerNodeID");
                    if (id <= 0) continue;
                    folderMap[id] = new SmsCollectionFolderNode
                    {
                        ContainerNodeId = id,
                        ParentContainerNodeId = WmiClient.GetInt32(r, "ParentContainerNodeID"),
                        Name = WmiClient.GetString(r, "Name")
                    };
                }

                foreach (var node in folderMap.Values.Where(n => n.ContainerNodeId > 0).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (folderMap.TryGetValue(node.ParentContainerNodeId, out var parent))
                    {
                        parent.Children.Add(node);
                    }
                    else
                    {
                        snapshot.RootFolder.Children.Add(node);
                    }
                }

                PopulateFolderPaths(snapshot.RootFolder, "Root");
            }
            catch
            {
                // Folder metadata is optional; fall back to flat Root
            }

            // 2. Map CollectionID -> ContainerNodeID
            var colToFolder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var itemRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT InstanceKey, ContainerNodeID FROM SMS_ObjectContainerItem WHERE ObjectType = 5000",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in itemRows)
                {
                    var key = WmiClient.GetString(r, "InstanceKey");
                    var cid = WmiClient.GetInt32(r, "ContainerNodeID");
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        colToFolder[key] = cid;
                    }
                }
            }
            catch { }

            // 3. Load all Device Collections (CollectionType = 2)
            var colRows = await _wmi.QueryAsync(
                server,
                ns,
                "SELECT CollectionID, Name, MemberCount, Comment, LimitToCollectionID, LimitToCollectionName FROM SMS_Collection WHERE CollectionType = 2",
                ct: ct).ConfigureAwait(false);

            foreach (var r in colRows)
            {
                var colId = WmiClient.GetString(r, "CollectionID");
                var folderId = colToFolder.TryGetValue(colId, out var fid) ? fid : 0;
                var folderPath = folderMap.TryGetValue(folderId, out var fnode) ? fnode.FullPath : "Root";

                snapshot.Collections.Add(new SmsCollectionSummary
                {
                    CollectionId = colId,
                    Name = WmiClient.GetString(r, "Name"),
                    MemberCount = WmiClient.GetInt32(r, "MemberCount"),
                    Comment = WmiClient.GetString(r, "Comment"),
                    LimitToCollectionId = WmiClient.GetString(r, "LimitToCollectionID"),
                    LimitToCollectionName = WmiClient.GetString(r, "LimitToCollectionName"),
                    ContainerNodeId = folderId,
                    FolderPath = folderPath
                });
            }

            snapshot.Collections = snapshot.Collections
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return snapshot;
        }

        private static void PopulateFolderPaths(SmsCollectionFolderNode node, string path)
        {
            node.FullPath = path;
            node.Children = node.Children.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var child in node.Children)
            {
                PopulateFolderPaths(child, $"{path}\\{child.Name}");
            }
        }

        public Task<SmsCollectionSummary> CreateDeviceCollectionAsync(
            string server,
            string siteCode,
            string name,
            string limitingCollectionId,
            string comment,
            int parentContainerNodeId = 0,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Collection name is required.", nameof(name));
            if (string.IsNullOrWhiteSpace(limitingCollectionId)) limitingCollectionId = "SMS00001";

            return Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var ns = SiteNamespace(siteCode);
                var scope = _wmi.CreateScope(server, ns);

                using var colClass = new ManagementClass(scope, new ManagementPath("SMS_Collection"), null);
                using var newCol = colClass.CreateInstance();
                newCol["Name"] = name.Trim();
                newCol["Comment"] = (comment ?? string.Empty).Trim();
                newCol["OwnedByThisSite"] = true;
                newCol["CollectionType"] = 2u; // Device Collection
                newCol["LimitToCollectionID"] = limitingCollectionId.Trim();
                newCol["RefreshType"] = 2u; // Periodic update

                var path = newCol.Put();
                newCol.Get();
                var newId = newCol["CollectionID"]?.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(newId) && path != null)
                {
                    var rawPath = path.RelativePath ?? string.Empty;
                    int q1 = rawPath.IndexOf('"');
                    int q2 = rawPath.LastIndexOf('"');
                    if (q1 >= 0 && q2 > q1) newId = rawPath.Substring(q1 + 1, q2 - q1 - 1);
                }

                // Optionally move into the target MECM Console folder
                if (parentContainerNodeId > 0 && !string.IsNullOrWhiteSpace(newId))
                {
                    try
                    {
                        using var containerClass = new ManagementClass(scope, new ManagementPath("SMS_ObjectContainerItem"), null);
                        using var inParams = containerClass.GetMethodParameters("MoveMembers");
                        inParams["InstanceKeys"] = new[] { newId };
                        inParams["ContainerNodeID"] = 0u;
                        inParams["TargetContainerNodeID"] = (uint)parentContainerNodeId;
                        inParams["ObjectType"] = 5000u;
                        containerClass.InvokeMethod("MoveMembers", inParams, null);
                    }
                    catch
                    {
                        // Collection was created successfully at Root; folder move is best-effort
                    }
                }

                return new SmsCollectionSummary
                {
                    CollectionId = newId,
                    Name = name.Trim(),
                    Comment = (comment ?? string.Empty).Trim(),
                    LimitToCollectionId = limitingCollectionId.Trim(),
                    ContainerNodeId = parentContainerNodeId,
                    MemberCount = 0
                };
            }, ct);
        }

        // ---- Phase 3A Local Helpers ----

        private static string FirstNonEmpty(Dictionary<string, object?> row, params string[] keys)
        {
            foreach (var k in keys)
            {
                var v = WmiClient.GetString(row, k);
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return string.Empty;
        }

        private static string MapAppEnforcementState(int? state) => state switch
        {
            null => string.Empty,
            0 => "Enforcement State Unknown",
            1 => "Enforcement started",
            2 => "Waiting for content",
            3 => "Waiting for another installation",
            4 => "Waiting for maintenance window",
            5 => "Restart required before installing",
            6 => "General failure",
            7 => "Pending installation",
            8 => "Installing",
            9 => "Pending system restart",
            10 => "Successfully installed",
            11 => "Failed to install",
            12 => "Downloading content",
            13 => "Downloaded content",
            14 => "Failed to download content",
            1000 => "Success",
            1001 => "Already compliant",
            1002 => "Simulate success",
            2000 => "In progress",
            3000 => "Requirements not met",
            4000 => "Unknown",
            5000 => "Deployment failed",
            _ => $"State {state.Value}"
        };

        private static List<string> NormalizeIds(IEnumerable<string>? collectionIds) =>
            (collectionIds ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        private static long? GetNullableInt64(Dictionary<string, object?> row, string key)
        {
            if (row.TryGetValue(key, out var val) && val != null)
            {
                try { return Convert.ToInt64(val); } catch { }
            }
            return null;
        }

        private static string GetNullableBoolString(Dictionary<string, object?> row, string key, string trueLabel, string falseLabel)
        {
            if (!row.TryGetValue(key, out var val) || val == null) return "Unknown";
            if (val is bool b) return b ? trueLabel : falseLabel;
            var s = val.ToString()?.Trim() ?? string.Empty;
            if (s.Equals("True", StringComparison.OrdinalIgnoreCase) || s == "1") return trueLabel;
            if (s.Equals("False", StringComparison.OrdinalIgnoreCase) || s == "0") return falseLabel;
            return string.IsNullOrWhiteSpace(s) ? "Unknown" : s;
        }

        private static string[] ExtractStringArray(Dictionary<string, object?> row, string key)
        {
            if (!row.TryGetValue(key, out var val) || val == null) return Array.Empty<string>();
            if (val is string[] arr) return arr;
            if (val is string s) return new[] { s };
            if (val is Array generic)
            {
                var list = new List<string>();
                foreach (var item in generic)
                {
                    var text = item?.ToString();
                    if (!string.IsNullOrWhiteSpace(text)) list.Add(text!);
                }
                return list.ToArray();
            }
            return Array.Empty<string>();
        }

        private static string MapAppStatusType(int statusType) => statusType switch
        {
            1 => "Success",
            2 => "In Progress",
            3 => "Requirements Not Met",
            4 => "Unknown",
            5 => "Error",
            _ => "Unknown"
        };
    }
}
