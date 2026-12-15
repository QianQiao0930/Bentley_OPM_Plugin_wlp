using System;
using System.Collections.Generic;
using System.IO;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.DgnEC;
using Bentley.DgnPlatformNET.Elements;
using Bentley.EC.Persistence.Query;
using Bentley.ECObjects.Instance;
using Bentley.MstnPlatformNET;
using SteelSectionProbe.PipeAlignment;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 读取活动模型和 DGN 参考附件里的管道号（只读）。
    /// <para>
    /// 复用管道对齐模块的 OpenPlant 识别（<see cref="IOpenPlantPipeAdapter.IsPipe"/>）和
    /// EC 属性捕获（<see cref="PipeElementReader.ReadSummaryFromInstance"/>），不写模型。
    /// 参考附件递归最多 3 层，用“文件 + 模型”身份做 visited 防环。
    /// </para>
    /// </summary>
    internal static class OpenPlantPipeNumberScanner
    {
        internal static PipeNumberQueryResult Scan()
        {
            DgnFile file = Session.Instance.GetActiveDgnFile();
            DgnModel activeModel = Session.Instance.GetActiveDgnModel();
            if (file == null) throw new InvalidOperationException("没有活动 DGN 文件。");
            if (activeModel == null) throw new InvalidOperationException("没有活动 DGN 模型，请先打开一个模型。");

            var adapter = new OpenPlant2024PipeAdapter();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var roots = new List<PipeNumberSource>();
            roots.Add(BuildActiveSource(file, activeModel, adapter, visited));
            return new PipeNumberCollector().Build(roots);
        }

        private static PipeNumberSource BuildActiveSource(DgnFile file, DgnModel model,
            IOpenPlantPipeAdapter adapter, HashSet<string> visited)
        {
            var source = new PipeNumberSource
            {
                Kind = PipeNumberSourceKind.Active,
                Depth = 0
            };
            string fullPath = SafeFilePath(file);
            source.FileIdentity = fullPath;
            source.FileName = DisplayFileName(fullPath);
            if (string.IsNullOrEmpty(source.FileName)) source.FileName = "当前 DGN";
            source.ModelName = SafeModelName(model, "");
            source.Identity = PipeNumberIdentity.ForSource(
                source.FileIdentity, source.FileName, source.ModelName);
            visited.Add(source.Identity);

            try { ReadActiveModel(model, source, adapter); }
            catch (Exception ex) { AppendIssue(source, "读取活动模型失败：" + ex.Message); }

            EnumerateAttachments(model, source, 1, visited, adapter);
            return source;
        }

        private static void ReadActiveModel(DgnModel model, PipeNumberSource source,
            IOpenPlantPipeAdapter adapter)
        {
            var seen = new HashSet<ulong>();
            ECQuery query = CreateQuery();
            foreach (Element element in model.GetGraphicElements())
            {
                if (!IsUsable(element)) continue;
                var scope = FindInstancesScope.CreateScope(element, CreateScopeOption());
                using (var instances = DgnECManager.Manager.FindInstances(scope, query))
                {
                    foreach (IDgnECInstance instance in instances)
                    {
                        if (!IsPipe(adapter, instance)) continue;
                        AddPipe(source, element, instance, model, seen);
                        break;
                    }
                }
            }
        }

        private static void ReadReferenceModel(DgnAttachment attachment, DgnModel model,
            PipeNumberSource source, IOpenPlantPipeAdapter adapter)
        {
            var seen = new HashSet<ulong>();
            ECQuery query = CreateQuery();
            var scope = FindInstancesScope.CreateScope(attachment, CreateScopeOption());
            using (var instances = DgnECManager.Manager.FindInstances(scope, query))
            {
                foreach (IDgnECInstance instance in instances)
                {
                    if (!IsPipe(adapter, instance)) continue;
                    Element element = null;
                    try { element = instance.Element; } catch { element = null; }
                    if (!IsUsable(element)) continue;
                    AddPipe(source, element, instance, model, seen);
                }
            }
        }

        private static void AddPipe(PipeNumberSource source, Element element,
            IDgnECInstance instance, DgnModel model, HashSet<ulong> seen)
        {
            if (source == null || element == null || seen == null) return;

            ulong elementId;
            try { elementId = (ulong)element.ElementId; }
            catch { return; }
            if (!seen.Add(elementId)) return;

            PipeInfo summary = null;
            string warning = null;
            try { summary = PipeElementReader.ReadSummaryFromInstance(instance); }
            catch (Exception ex) { warning = "读取管道属性失败：" + ex.Message; }

            string className = summary == null ? null : summary.ClassName;
            if (string.IsNullOrEmpty(className))
            {
                try
                {
                    if (instance.ClassDefinition != null)
                        className = instance.ClassDefinition.Name;
                }
                catch { }
            }

            bool readOnly = false;
            try { readOnly = model != null && model.IsReadOnly; }
            catch { readOnly = false; }

            bool locked = false;
            try { locked = element.IsEffectivelyLocked(true, false); }
            catch { locked = false; }

            if (summary == null && string.IsNullOrEmpty(warning))
                warning = "未能读取该管道构件的 OpenPlant 属性。";

            source.Elements.Add(new PipeNumberElement
            {
                ElementId = elementId,
                Number = summary == null ? null : summary.PipeNumber,
                ClassName = className,
                InstanceId = summary == null ? null : summary.InstanceId,
                ReadWarning = warning,
                IsReadOnly = readOnly,
                IsLocked = locked
            });
        }

        private static void EnumerateAttachments(DgnModel model, PipeNumberSource parent,
            int childDepth, HashSet<string> visited, IOpenPlantPipeAdapter adapter)
        {
            if (model == null || parent == null) return;
            if (childDepth > PipeNumberCollector.MaxReferenceDepth) return;

            DgnAttachmentCollection attachments;
            try { attachments = model.GetDgnAttachments(); }
            catch (Exception ex)
            {
                AppendIssue(parent, "枚举参考附件失败：" + ex.Message);
                return;
            }
            if (attachments == null) return;

            try
            {
                foreach (DgnAttachment attachment in attachments)
                {
                    PipeNumberSource child = BuildReferenceSource(
                        attachment, childDepth, visited, adapter);
                    if (child != null) parent.Children.Add(child);
                }
            }
            catch (Exception ex)
            {
                AppendIssue(parent, "遍历参考附件失败：" + ex.Message);
            }
        }

        private static PipeNumberSource BuildReferenceSource(DgnAttachment attachment,
            int depth, HashSet<string> visited, IOpenPlantPipeAdapter adapter)
        {
            if (attachment == null) return null;

            var source = new PipeNumberSource
            {
                Kind = PipeNumberSourceKind.Referenced,
                Depth = depth
            };

            string attachFile = null;
            string attachModel = null;
            try { attachFile = attachment.AttachFileName; } catch { }
            try { attachModel = attachment.AttachModelName; } catch { }
            source.FileIdentity = attachFile ?? "";
            source.FileName = DisplayFileName(attachFile);
            source.ModelName = attachModel ?? "";
            source.Identity = PipeNumberIdentity.ForSource(
                source.FileIdentity, source.FileName, source.ModelName);

            try
            {
                bool missingFile = false;
                bool missingModel = false;
                try { missingFile = attachment.IsMissingFile; } catch { }
                try { missingModel = attachment.IsMissingModel; } catch { }

                if (missingFile)
                {
                    source.IsMissing = true;
                    source.Issue = "参考文件缺失：" + DisplayName(source);
                    return source;
                }
                if (missingModel)
                {
                    source.IsMissing = true;
                    source.Issue = "参考模型缺失：" + DisplayName(source);
                    return source;
                }

                DgnFile referenceFile = null;
                DgnModel referenceModel = null;
                try { referenceFile = attachment.GetDgnFile(); } catch { }
                try { referenceModel = attachment.GetDgnModel(); } catch { }

                string fullPath = SafeFilePath(referenceFile);
                if (!string.IsNullOrEmpty(fullPath))
                {
                    source.FileIdentity = fullPath;
                    source.FileName = DisplayFileName(fullPath);
                }
                source.ModelName = SafeModelName(referenceModel, attachModel);
                source.Identity = PipeNumberIdentity.ForSource(
                    source.FileIdentity, source.FileName, source.ModelName);

                if (!visited.Add(source.Identity)) return null;

                try { ReadReferenceModel(attachment, referenceModel, source, adapter); }
                catch (Exception ex) { AppendIssue(source, "读取参考模型失败：" + ex.Message); }

                if (referenceModel == null)
                {
                    AppendIssue(source,
                        "无法取得参考模型，未展开下级参考附件：" + DisplayName(source));
                }
                else if (depth < PipeNumberCollector.MaxReferenceDepth)
                {
                    EnumerateAttachments(referenceModel, source, depth + 1, visited, adapter);
                }
            }
            catch (Exception ex)
            {
                AppendIssue(source, "打开参考文件失败：" + ex.Message);
            }
            return source;
        }

        private static ECQuery CreateQuery()
        {
            var query = new ECQuery();
            query.SelectClause.SelectAllProperties = true;
            ECQueryProcessAccessor.SetIn(query.ExtendedDataValueSetter,
                ECQueryProcessFlags.SearchAllClasses);
            return query;
        }

        /// <summary>
        /// 作用域只查当前元素/附件自身，不自动并入下级参考；隐藏图层上的构件也纳入清单。
        /// </summary>
        private static FindInstancesScopeOption CreateScopeOption()
        {
            var option = new FindInstancesScopeOption(DgnECHostType.Element);
            option.ExposesHidden = true;
            return option;
        }

        private static bool IsPipe(IOpenPlantPipeAdapter adapter, IDgnECInstance instance)
        {
            if (adapter == null || instance == null) return false;
            try { return adapter.IsPipe(instance); }
            catch { return false; }
        }

        private static bool IsUsable(Element element)
        {
            if (element == null) return false;
            try { return element.IsValid && !element.IsDeleted; }
            catch { return false; }
        }

        private static string SafeFilePath(DgnFile file)
        {
            if (file == null) return "";
            try { return file.GetFileName() ?? ""; }
            catch { return ""; }
        }

        private static string SafeModelName(DgnModel model, string fallback)
        {
            if (model == null) return fallback ?? "";
            try
            {
                string name = model.ModelName;
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch { }
            return fallback ?? "";
        }

        private static string DisplayFileName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFileName(path); }
            catch { return path; }
        }

        private static string DisplayName(PipeNumberSource source)
        {
            if (source == null) return "";
            if (!string.IsNullOrEmpty(source.FileName) && !string.IsNullOrEmpty(source.ModelName))
                return source.FileName + " / " + source.ModelName;
            return source.FileName ?? source.ModelName ?? "";
        }

        private static void AppendIssue(PipeNumberSource source, string message)
        {
            if (source == null || string.IsNullOrEmpty(message)) return;
            source.Issue = string.IsNullOrEmpty(source.Issue)
                ? message
                : source.Issue + "；" + message;
        }
    }
}
