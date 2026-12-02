using System;
using System.Collections.Generic;
using System.Linq;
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
                // Resolve AssignmentID from SMS_DeploymentSummary when deploymentId is AssignmentUniqueID/DeploymentID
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
                    var rows = await _wmi.QueryAsync(
                        server,
                        ns,
                        $"SELECT ResourceID, DeviceName, StatusType, StatusDescription, EnforcementErrorCode, LastComplianceMessageTime FROM SMS_AppDeploymentAssetDetails WHERE {assignmentFilter}",
                        ct: ct).ConfigureAwait(false);

                    foreach (var r in rows)
                    {
                        var st = WmiClient.GetInt32(r, "StatusType");
                        var err = GetNullableInt64(r, "EnforcementErrorCode");
                        results.Add(new DeploymentAssetDetailRow
                        {
                            ResourceId = WmiClient.GetString(r, "ResourceID"),
                            DeviceName = WmiClient.GetString(r, "DeviceName"),
                            StatusCategory = MapAppStatusType(st),
                            StatusDescription = WmiClient.GetString(r, "StatusDescription"),
                            ErrorCode = err,
                            ErrorCodeHex = LifecycleCatalogService.FormatHexErrorCode(err),
                            ErrorDescription = LifecycleCatalogService.DescribeCommonErrorCode(err),
                            LastMessageTime = WmiClient.GetDmtfDateTime(r, "LastComplianceMessageTime")
                        });
                    }
                }
            }
            else
            {
                var rows = await _wmi.QueryAsync(
                    server,
                    ns,
                    $"SELECT ResourceID, DeviceName, StatusType, StatusDescription, StatusTime, LastStatusMessageID FROM SMS_ClassicDeploymentAssetDetails WHERE DeploymentID = '{safeId}'",
                    ct: ct).ConfigureAwait(false);

                // For Task Sequences, enrich with last failing/executed step name if available
                var tsStepMap = new Dictionary<string, (string StepName, long? ExitCode)>(StringComparer.OrdinalIgnoreCase);
                if (featureType == DeploymentFeatureType.TaskSequence)
                {
                    try
                    {
                        var tsRows = await _wmi.QueryAsync(
                            server,
                            ns,
                            $"SELECT ResourceID, ActionName, ExitCode, ExecutionTime FROM SMS_TaskSequenceExecutionStatus WHERE AdvertisementID = '{safeId}'",
                            ct: ct).ConfigureAwait(false);
                        foreach (var group in tsRows.GroupBy(x => WmiClient.GetString(x, "ResourceID"), StringComparer.OrdinalIgnoreCase))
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
                    var rid = WmiClient.GetString(r, "ResourceID");
                    var st = WmiClient.GetInt32(r, "StatusType");
                    tsStepMap.TryGetValue(rid, out var tsInfo);
                    var err = tsInfo.ExitCode;
                    results.Add(new DeploymentAssetDetailRow
                    {
                        ResourceId = rid,
                        DeviceName = WmiClient.GetString(r, "DeviceName"),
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
            try
            {
                // FeatureType = 3 in SMS_DeploymentSummary corresponds to Configuration Baselines
                var sumRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT AssignmentID, SoftwareName, CollectionID, CollectionName, NumberSuccess, NumberErrors, NumberOther, NumberUnknown, SummarizationTime FROM SMS_DeploymentSummary WHERE FeatureType = 3",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in sumRows)
                {
                    var aid = WmiClient.GetString(r, "AssignmentID");
                    if (string.IsNullOrEmpty(aid)) continue;
                    baselineMap[aid] = new ComplianceBaselineSummary
                    {
                        AssignmentId = aid,
                        BaselineName = WmiClient.GetString(r, "SoftwareName"),
                        CollectionId = WmiClient.GetString(r, "CollectionID"),
                        CollectionName = WmiClient.GetString(r, "CollectionName"),
                        CompliantCount = WmiClient.GetInt32(r, "NumberSuccess"),
                        NonCompliantCount = WmiClient.GetInt32(r, "NumberOther"),
                        ErrorCount = WmiClient.GetInt32(r, "NumberErrors"),
                        UnknownCount = WmiClient.GetInt32(r, "NumberUnknown"),
                        LastEvaluationTime = WmiClient.GetDmtfDateTime(r, "SummarizationTime")
                    };
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_DeploymentSummary (Baselines)", Message = ex.Message });
            }

            try
            {
                var assignRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT AssignmentID, AssignmentName, CollectionID, CollectionName, LastModificationTime FROM SMS_BaselineAssignment",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in assignRows)
                {
                    var aid = WmiClient.GetString(r, "AssignmentID");
                    if (string.IsNullOrEmpty(aid)) continue;
                    if (!baselineMap.ContainsKey(aid))
                    {
                        baselineMap[aid] = new ComplianceBaselineSummary
                        {
                            AssignmentId = aid,
                            BaselineName = WmiClient.GetString(r, "AssignmentName"),
                            CollectionId = WmiClient.GetString(r, "CollectionID"),
                            CollectionName = WmiClient.GetString(r, "CollectionName"),
                            LastEvaluationTime = WmiClient.GetDmtfDateTime(r, "LastModificationTime")
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(new DeviceErrorEntry { Source = "SMS_BaselineAssignment", Message = ex.Message });
            }

            var deviceRows = new List<ComplianceBaselineDeviceRow>();

            async Task QueryDcmDetailsAsync(string className, string stateLabel)
            {
                try
                {
                    var rows = await _wmi.QueryAsync(server, ns, $"SELECT * FROM {className}", ct: ct).ConfigureAwait(false);
                    foreach (var r in rows)
                    {
                        var rid = WmiClient.GetString(r, "ResourceID");
                        if (ids.Count > 0 && !resourceFilter.Contains(rid)) continue;

                        var aid = WmiClient.GetString(r, "AssignmentID");
                        baselineMap.TryGetValue(aid, out var bl);
                        var blName = !string.IsNullOrWhiteSpace(bl?.BaselineName)
                            ? bl!.BaselineName
                            : WmiClient.GetString(r, "BLName");
                        if (string.IsNullOrWhiteSpace(blName)) blName = WmiClient.GetString(r, "AssignmentName");

                        var errCode = GetNullableInt64(r, "ErrorCode");
                        var ruleName = WmiClient.GetString(r, "CIName");
                        if (string.IsNullOrWhiteSpace(ruleName)) ruleName = WmiClient.GetString(r, "RuleName");

                        deviceRows.Add(new ComplianceBaselineDeviceRow
                        {
                            ResourceId = rid,
                            DeviceName = !string.IsNullOrWhiteSpace(WmiClient.GetString(r, "DeviceName"))
                                ? WmiClient.GetString(r, "DeviceName")
                                : WmiClient.GetString(r, "NetbiosName"),
                            AssignmentId = aid,
                            BaselineName = blName,
                            CollectionId = bl?.CollectionId ?? WmiClient.GetString(r, "CollectionID"),
                            CollectionName = bl?.CollectionName ?? string.Empty,
                            ComplianceState = stateLabel,
                            NonCompliantRules = ruleName,
                            ErrorCode = errCode,
                            ErrorCodeHex = LifecycleCatalogService.FormatHexErrorCode(errCode),
                            ErrorDescription = LifecycleCatalogService.DescribeCommonErrorCode(errCode),
                            LastComplianceTime = WmiClient.GetDmtfDateTime(r, "LastComplianceMessageTime")
                                ?? WmiClient.GetDmtfDateTime(r, "ComplianceDate")
                        });
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(new DeviceErrorEntry { Source = className, Message = ex.Message });
                }
            }

            await QueryDcmDetailsAsync("SMS_DCMDeploymentCompliantAssetDetails", "Compliant").ConfigureAwait(false);
            await QueryDcmDetailsAsync("SMS_DCMDeploymentNonCompliantAssetDetails", "Non-Compliant").ConfigureAwait(false);
            await QueryDcmDetailsAsync("SMS_DCMDeploymentErrorAssetDetails", "Error").ConfigureAwait(false);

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
                "SELECT ResourceID, Name, DistinguishedName, OperatingSystemNameandVersion, Build01 FROM SMS_R_System",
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

            var upgMap = new Dictionary<string, (string UpgExU, string RedReason)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var rows = await _wmi.QueryAsync(server, ns, "SELECT ResourceID, UpgExU, RedReason FROM SMS_G_System_UPGRADE_EXPERIENCE_INDICATORS", ct: ct).ConfigureAwait(false);
                foreach (var r in rows)
                {
                    var rid = WmiClient.GetString(r, "ResourceID");
                    if (!string.IsNullOrEmpty(rid))
                    {
                        upgMap[rid] = (WmiClient.GetString(r, "UpgExU"), WmiClient.GetString(r, "RedReason"));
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
                var osBuild = !string.IsNullOrWhiteSpace(os.Version) ? os.Version : WmiClient.GetString(r, "Build01");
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
                    RedReason = upg.RedReason ?? string.Empty,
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
                    "SELECT SiteCode, SiteSystem, Role, ObjectType, Status, PercentFree, BytesFree, BytesTotal FROM SMS_SiteSystemSummarizer",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in sysRows)
                {
                    var freeKb = WmiClient.GetInt64(r, "BytesFree");
                    var totalKb = WmiClient.GetInt64(r, "BytesTotal");
                    siteSystems.Add(new SiteSystemHealthRow
                    {
                        SiteCode = WmiClient.GetString(r, "SiteCode"),
                        SiteSystem = ContentDistributionAnalyzer.ExtractServerNameFromNalPath(WmiClient.GetString(r, "SiteSystem")),
                        Role = WmiClient.GetString(r, "Role"),
                        StorageObject = WmiClient.GetString(r, "ObjectType"),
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
                var supRows = await _wmi.QueryAsync(
                    server,
                    ns,
                    "SELECT SiteCode, SyncServer, LastSyncState, LastSyncStateTime, LastSyncErrorCode FROM SMS_SUPSyncStatus",
                    ct: ct).ConfigureAwait(false);

                foreach (var r in supRows)
                {
                    var stateCode = WmiClient.GetInt32(r, "LastSyncState");
                    var errCode = WmiClient.GetInt32(r, "LastSyncErrorCode");
                    supStatuses.Add(new SupSyncStatusRow
                    {
                        SiteCode = WmiClient.GetString(r, "SiteCode"),
                        SyncServer = WmiClient.GetString(r, "SyncServer"),
                        SyncState = SiteHealthAnalyzer.MapSupSyncStatus(stateCode),
                        LastSyncTime = WmiClient.GetDmtfDateTime(r, "LastSyncStateTime"),
                        LastSyncErrorCode = errCode,
                        StatusSummary = errCode == 0 ? "Healthy" : LifecycleCatalogService.FormatHexErrorCode(errCode)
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

        // ---- Phase 3A Local Helpers ----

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
