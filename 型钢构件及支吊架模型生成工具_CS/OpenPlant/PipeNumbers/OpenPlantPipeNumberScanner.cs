using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.DgnEC;
using Bentley.DgnPlatformNET.Elements;
using Bentley.ECObjects.Instance;
using Bentley.ECSystem.Repository;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 按官方 Pipeline Manager（管线管理器）的口径读取当前 DGN 里的逻辑管线。
    /// <para>
    /// 官方做法（bentley.plant.PipelineManager.dll / PipelineUtilities.GetAllPipelines）：
    /// <c>DgnUtilities.GetInstance().GetDGNConnectionForPipelineManager()</c> 取得管线管理器专用 EC 连接，
    /// 再调用 <c>BMECApi.Instance.GetEverythingFromDgn(connection)</c> 取回活动模型及全部参考模型中的实例，
    /// 只保留 <c>PIPING_NETWORK_SYSTEM</c>，用 <c>IsECInstanceReferencedOut</c> /
    /// <c>IsECInstanceFromReferenceFile</c> 判断引用，用 <c>PIPING_NETWORK_SYSTEM</c> 的关系
    /// （<c>PIPELINE_HAS_SEGMENT</c> → <c>SEGMENT_HAS_PIPING_COMPONENT</c>）取管线下构件。
    /// </para>
    /// <para>
    /// 本模块只读：不修改实例、不写模型。参考范围沿用 OPM 官方管线管理器的配置
    /// （<c>OPM_PIPELINEMANAGER_INCLUDE_REFERENCED</c>、<c>OPM_MODELS_SCANNING_FILTER</c>、
    /// <c>OPM_USE_GETEVERYTHING_IMPL_V1</c>），因此不应再用旧的三层附件递归去截断官方结果。
    /// </para>
    /// </summary>
    internal static class OpenPlantPipeNumberScanner
    {
        private const string PipelineClass = "PIPING_NETWORK_SYSTEM";
        private const string PipelineToSegment = "PIPELINE_HAS_SEGMENT";
        private const string SegmentToComponent = "SEGMENT_HAS_PIPING_COMPONENT";

        internal static PipeNumberQueryResult Scan()
        {
            try { return ScanCore(); }
            catch (Exception ex)
            {
                PipeNumberLog.Write(new List<string> { "ERROR\t" + ex });
                throw;
            }
        }

        internal static List<PipelineDiagnostic> Diagnose(Dictionary<int, IECInstance> targets)
        {
            var rows = new List<PipelineDiagnostic>();
            ScanCore(rows, targets);
            PipelineDiagnostic.Analyze(rows);
            return rows;
        }

        private static string ReadText(IECInstance instance, string field, List<string> warnings)
        {
            try
            {
                var value = instance[field];
                if (value != null) return value.StringValue;
                warnings.Add(field + " 属性缺失");
            }
            catch (Exception ex) { warnings.Add(field + " 读取失败：" + ex.Message); }
            return null;
        }

        private static PipeNumberQueryResult ScanCore(List<PipelineDiagnostic> diagnostics = null,
            Dictionary<int, IECInstance> targets = null)
        {
            Bentley.Plant.Utilities.DgnUtilities utilities =
                Bentley.Plant.Utilities.DgnUtilities.GetInstance();
            if (utilities == null)
                throw new InvalidOperationException("无法取得 OpenPlant DGN 工具实例。");

            RepositoryConnection connection = utilities.GetDGNConnectionForPipelineManager();
            if (connection == null)
                throw new InvalidOperationException("无法取得管线管理器专用的 EC 连接。");

            IECInstance[] everything = BMECApi.Instance.GetEverythingFromDgn(connection);
            if (everything == null && diagnostics != null)
                throw new InvalidOperationException("管线管理器连接未返回数据。");
            if (everything == null) everything = new IECInstance[0];

            var roots = new List<PipeNumberSource>();
            var seenInstances = new HashSet<string>(StringComparer.Ordinal);
            int skippedDeleted = 0;
            int pipelineCount = 0;
            int duplicateInstances = 0;

            for (int index = 0; index < everything.Length; index++)
            {
                IECInstance instance = everything[index];
                if (instance == null) continue;

                string className = SafeClassName(instance);
                if (!string.Equals(className, PipelineClass, StringComparison.Ordinal)) continue;

                bool markedForDeletion = false;
                try { markedForDeletion = utilities.IsECInstanceMarkedForDeletion(instance); }
                catch { if (diagnostics != null) throw; markedForDeletion = false; }
                if (markedForDeletion)
                {
                    skippedDeleted++;
                    continue;
                }

                string instanceId = SafeInstanceId(instance);
                if (diagnostics != null)
                {
                    int key = index + 1;
                    var warnings = new List<string>();
                    var entry = BuildPipelineSource(utilities, instance, instanceId, index,
                        component => { if (!targets.ContainsKey(key)) targets.Add(key, component); });
                    var pipe = entry.Elements[0];
                    if (!string.IsNullOrEmpty(entry.Issue)) warnings.Add(entry.Issue);
                    diagnostics.Add(new PipelineDiagnostic
                    {
                        Index = key, InstanceId = instanceId,
                        Name = ReadText(instance, "NAME", warnings),
                        GuidText = ReadText(instance, "GUID", warnings),
                        Origin = entry.CountReferenceFile || entry.Depth > 0 ? "参考" : pipe.StatusNote ?? "活动",
                        File = string.IsNullOrEmpty(entry.FileIdentity) ? entry.FileName : entry.FileIdentity,
                        Model = entry.ModelName, Components = pipe.Count,
                        Warning = string.Join("；", warnings)
                    });
                    continue;
                }
                if (!string.IsNullOrEmpty(instanceId) && !seenInstances.Add(instanceId))
                {
                    duplicateInstances++;
                    continue;
                }

                PipeNumberSource source = BuildPipelineSource(
                    utilities, instance, instanceId, index);
                if (source != null)
                {
                    roots.Add(source);
                    pipelineCount++;
                }
            }

            if (diagnostics != null) return null;
            var collector = new PipeNumberCollector();
            // 官方连接已经按 ReferenceModelScope 取回全部来源，不再套用旧的 3 层上限。
            PipeNumberQueryResult result = collector.Build(roots, int.MaxValue);
            if (skippedDeleted > 0)
            {
                result.Issues.Add(new PipeNumberIssue
                {
                    Message = "已忽略 " + skippedDeleted.ToString(CultureInfo.InvariantCulture)
                        + " 条标记为待删除的管线实例。",
                    SourceKind = PipeNumberSourceKind.Active
                });
            }

            AppendScanLog(everything.Length, pipelineCount, skippedDeleted,
                duplicateInstances, result);
            return result;
        }

        private static PipeNumberSource BuildPipelineSource(
            Bentley.Plant.Utilities.DgnUtilities utilities,
            IECInstance instance, string instanceId, int index, Action<IECInstance> visit = null)
        {
            string number = null;
            try
            {
                number = Bentley.Plant.Utilities.SchemaUtilities
                    .GetDisplayNameForECInstance(instance, true);
            }
            catch { number = null; }
            number = number ?? "";

            bool referencedOut = false;
            bool fromReference = false;
            try { referencedOut = utilities.IsECInstanceReferencedOut(instance); } catch { }
            try { fromReference = utilities.IsECInstanceFromReferenceFile(instance); } catch { }
            bool referenced = referencedOut || fromReference;

            string fileIdentity = "";
            string fileName = "";
            string modelName = "";
            int depth = 0;
            bool readOnly = false;
            bool locked = false;

            var dgnInstance = instance as IDgnECInstance;
            if (dgnInstance != null)
            {
                DgnModelRef modelRef = null;
                try { modelRef = dgnInstance.ModelRef; } catch { }
                if (modelRef != null)
                {
                    DescribeModelRef(modelRef, out fileIdentity, out fileName, out modelName, out depth);
                    try
                    {
                        DgnModel model = modelRef.GetDgnModel();
                        if (model != null) readOnly = model.IsReadOnly;
                    }
                    catch { }
                }
                try
                {
                    Element element = dgnInstance.Element;
                    if (element != null) locked = element.IsEffectivelyLocked(true, false);
                }
                catch { }
            }

            if (string.IsNullOrEmpty(fileName))
                fileName = referenced ? "未知参考" : "当前 DGN";

            string itemKey = !string.IsNullOrEmpty(instanceId)
                ? instanceId
                : "pipeline:" + index.ToString(CultureInfo.InvariantCulture);
            string identity = (string.IsNullOrEmpty(fileIdentity) ? fileName : fileIdentity)
                + "\u0001" + (modelName ?? "") + "\u0001" + itemKey;

            string componentWarning = null;
            int componentCount = CountComponents(instance, out componentWarning, visit);

            var source = new PipeNumberSource
            {
                Identity = identity,
                FileIdentity = fileIdentity,
                FileName = fileName,
                ModelName = modelName,
                Kind = referenced ? PipeNumberSourceKind.Referenced : PipeNumberSourceKind.Active,
                Depth = depth,
                CountReferenceFile = fromReference,
                Issue = componentWarning
            };
            source.Elements.Add(new PipeNumberElement
            {
                ElementId = 0,
                ItemKey = itemKey,
                Number = number,
                ClassName = PipelineClass,
                InstanceId = instanceId,
                Count = componentCount,
                ReadWarning = componentWarning,
                StatusNote = referencedOut && !fromReference ? "被其他文件引用" : null,
                IsReadOnly = readOnly,
                IsLocked = locked
            });
            return source;
        }

        /// <summary>
        /// 取该管线的所属文件/模型和参考层数。活动模型深度为 0，直接附件为 1，依此类推。
        /// 解析失败的只是展示信息，不影响管线本身被列入清单。
        /// </summary>
        private static void DescribeModelRef(DgnModelRef modelRef, out string fileIdentity,
            out string fileName, out string modelName, out int depth)
        {
            fileIdentity = "";
            fileName = "";
            modelName = "";
            depth = 0;
            if (modelRef == null) return;

            DgnModel model = null;
            try { model = modelRef.GetDgnModel(); } catch { }
            if (model != null)
            {
                try { modelName = model.ModelName ?? ""; } catch { }
            }

            DgnAttachment attachment = null;
            try { attachment = modelRef.AsDgnAttachment(); } catch { }
            if (attachment != null)
            {
                DgnAttachment current = attachment;
                while (current != null && depth < 64)
                {
                    depth++;
                    try { current = current.GetParentDgnAttachment(); }
                    catch { current = null; }
                }

                DgnFile file = null;
                try { file = attachment.GetDgnFile(); } catch { }
                string path = SafeFileName(file);
                if (string.IsNullOrEmpty(path))
                {
                    try { path = attachment.AttachFileName; } catch { }
                }
                fileIdentity = path ?? "";
                fileName = DisplayFileName(fileIdentity);
                if (string.IsNullOrEmpty(modelName))
                {
                    try { modelName = attachment.AttachModelName; } catch { }
                }
                return;
            }

            DgnFile modelFile = null;
            try { modelFile = modelRef.GetDgnFile(); } catch { }
            fileIdentity = SafeFileName(modelFile);
            fileName = DisplayFileName(fileIdentity);
            if (string.IsNullOrEmpty(fileName))
                fileName = "当前 DGN";
        }

        /// <summary>
        /// 按官方 Pipeline Manager 的关系链统计管线下的构件：
        /// PIPELINE_HAS_SEGMENT 的目标是管段，管段的 SEGMENT_HAS_PIPING_COMPONENT 目标是构件。
        /// 用 EC 实例 ID 去重；关系读取失败只记告警，不影响管线列入清单。
        /// </summary>
        private static int CountComponents(IECInstance pipeline, out string warning, Action<IECInstance> visit)
        {
            warning = null;
            var components = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                var relationships = pipeline.GetRelationshipInstances();
                if (relationships == null) return 0;
                foreach (IECRelationshipInstance relationship in relationships)
                {
                    if (relationship == null) continue;
                    if (!string.Equals(RelationshipClassName(relationship), PipelineToSegment,
                        StringComparison.Ordinal))
                        continue;

                    IECInstance segment = null;
                    try { segment = relationship.Target; } catch { }
                    if (segment == null) continue;

                    var segmentRelationships = segment.GetRelationshipInstances();
                    if (segmentRelationships == null) continue;
                    foreach (IECRelationshipInstance segmentRelationship in segmentRelationships)
                    {
                        if (segmentRelationship == null) continue;
                        if (!string.Equals(RelationshipClassName(segmentRelationship),
                            SegmentToComponent, StringComparison.Ordinal))
                            continue;

                        IECInstance component = null;
                        try { component = segmentRelationship.Target; } catch { }
                        if (component == null) continue;
                        visit?.Invoke(component);
                        string componentId = SafeInstanceId(component);
                        if (!string.IsNullOrEmpty(componentId)) components.Add(componentId);
                    }
                }
            }
            catch (Exception ex)
            {
                warning = "读取管线构件关系失败：" + ex.Message;
            }
            return components.Count;
        }

        private static string SafeClassName(IECInstance instance)
        {
            if (instance == null) return null;
            try
            {
                return instance.ClassDefinition == null ? null : instance.ClassDefinition.Name;
            }
            catch { return null; }
        }

        private static string RelationshipClassName(IECRelationshipInstance relationship)
        {
            if (relationship == null) return null;
            try
            {
                return relationship.ClassDefinition == null ? null : relationship.ClassDefinition.Name;
            }
            catch { return null; }
        }

        private static string SafeInstanceId(IECInstance instance)
        {
            if (instance == null) return null;
            try { return instance.InstanceId; } catch { return null; }
        }

        private static string SafeFileName(DgnFile file)
        {
            if (file == null) return "";
            try { return file.GetFileName() ?? ""; } catch { return ""; }
        }

        private static string DisplayFileName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFileName(path); } catch { return path; }
        }

        private static void AppendScanLog(int instanceCount, int pipelineCount,
            int skippedDeleted, int duplicateInstances, PipeNumberQueryResult result)
        {
            try
            {
                var lines = new List<string>();
                lines.Add("ActiveFile=" + ActiveFileName());
                lines.Add("Config.OPM_PIPELINEMANAGER_INCLUDE_REFERENCED="
                    + ConfigValue("OPM_PIPELINEMANAGER_INCLUDE_REFERENCED"));
                lines.Add("Config.OPM_MODELS_SCANNING_FILTER="
                    + ConfigValue("OPM_MODELS_SCANNING_FILTER"));
                lines.Add("Config.OPM_USE_GETEVERYTHING_IMPL_V1="
                    + ConfigValue("OPM_USE_GETEVERYTHING_IMPL_V1"));
                lines.Add("Instances=" + instanceCount.ToString(CultureInfo.InvariantCulture)
                    + "; Pipelines=" + pipelineCount.ToString(CultureInfo.InvariantCulture)
                    + "; SkippedDeleted=" + skippedDeleted.ToString(CultureInfo.InvariantCulture)
                    + "; DuplicatePipelineInstances=" + duplicateInstances.ToString(CultureInfo.InvariantCulture));
                lines.Add("Result: ActiveRows=" + result.ActiveRowCount.ToString(CultureInfo.InvariantCulture)
                    + "; ReferencedRows=" + result.ReferencedRowCount.ToString(CultureInfo.InvariantCulture)
                    + "; ReferenceFiles=" + result.ReferenceFileCount.ToString(CultureInfo.InvariantCulture)
                    + "; ActiveComponents=" + result.ActiveElementCount.ToString(CultureInfo.InvariantCulture)
                    + "; ReferencedComponents=" + result.ReferencedElementCount.ToString(CultureInfo.InvariantCulture)
                    + "; Unnumbered=" + result.UnnumberedElementCount.ToString(CultureInfo.InvariantCulture)
                    + "; Issues=" + result.Issues.Count.ToString(CultureInfo.InvariantCulture));
                foreach (PipeNumberRow row in result.Rows)
                {
                    lines.Add(string.Format(CultureInfo.InvariantCulture,
                        "ROW\t{0}\t{1}\t{2}\t{3}\tdepth={4}\tcount={5}\t{6}",
                        row.Number, row.Source, row.ReferenceName, row.ModelName,
                        row.Depth, row.ElementCount, row.Status));
                }
                foreach (PipeNumberIssue issue in result.Issues)
                    lines.Add("ISSUE\t" + (issue.Message ?? ""));
                PipeNumberLog.Write(lines);
            }
            catch
            {
                // 诊断日志失败不影响业务。
            }
        }

        private static string ActiveFileName()
        {
            try
            {
                DgnFile file = Session.Instance.GetActiveDgnFile();
                return file == null ? "" : (file.GetFileName() ?? "");
            }
            catch { return ""; }
        }

        private static string ConfigValue(string name)
        {
            try
            {
                if (!Bentley.DgnPlatformNET.ConfigurationManager.IsVariableDefined(name))
                    return "<unset>";
                string value = Bentley.DgnPlatformNET.ConfigurationManager.GetVariable(name);
                return string.IsNullOrEmpty(value) ? "<empty>" : value;
            }
            catch { return "<error>"; }
        }
    }
}
