using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bentley.DgnPlatformNET.Elements;
using Bentley.EC.Persistence;
using Bentley.ECObjects.Instance;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;
using Bentley.Plant.Utilities;
using SteelSectionProbe.PipeAlignment;

namespace SteelSectionProbe.PipeNumbers
{
    // EC handles stay on the host thread and never survive a preview/confirmation boundary.
    internal static class OpenPlantPipeSync
    {
        private const string Pipeline = "PIPING_NETWORK_SYSTEM";

        internal static string Context()
        {
            var model = Session.Instance.GetActiveDgnModel();
            if (model == null || !model.Is3d) throw new InvalidOperationException("请打开活动三维模型。");
            return Session.Instance.GetActiveDgnFile().GetFileName() + " / " + model.GetModelId()
                + " / " + NativeSupportElements.ActiveModelToken();
        }

        private static void VerifyUnits(IEnumerable<PipeSyncField> fields)
        {
            var workspace = Bentley.MstnPlatformNET.InteropServices.Utilities.ComApp?.ActiveWorkspace;
            string root = workspace?.ConfigurationVariableValue("_USTN_WORKSETSTANDARDS", true)?.Trim();
            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
                throw new InvalidOperationException("无法确认工作集单位。");
            var schema = XDocument.Load(Path.Combine(root, "OpenPlant", "Schemas",
                "OpenPlant_Supplemental_Units.01.08.ecschema.xml"));
            var pipeline = schema.Root.Elements().Single(e => (string)e.Attribute("typeName") == Pipeline);
            foreach (var field in fields)
            {
                var property = pipeline.Elements().SingleOrDefault(e => (string)e.Attribute("propertyName") == field.Key);
                var unit = property?.Descendants().SingleOrDefault(e => e.Name.LocalName == "UnitName");
                if (unit?.Value != (field.Pressure ? "KILOPASCAL_GAUGE" : "DEGREE_CELSIUS"))
                    throw new InvalidOperationException(field.Name + " 的工作集存储单位不支持。");
            }
        }

        internal static unsafe List<PipeSyncTarget> Read(List<PipeSyncField> fields,
            Dictionary<string, IECInstance> writable = null)
        {
            var numeric = fields.Where(f => !f.IsText).ToList();
            if (numeric.Count > 0) VerifyUnits(numeric);
            var api = BMECApi.Instance;
            var utilities = DgnUtilities.GetInstance();
            var connection = utilities.GetDGNConnectionForPipelineManager()
                ?? throw new InvalidOperationException("未连接到管线管理器。");
            var targets = new List<PipeSyncTarget>();
            bool readOnly = api.IsActiveModelReadOnly() || api.isConnectedToiModelHub || api.DeferCommits
                || Session.Instance.GetActiveDgnModel().IsReadOnly || Session.Instance.GetActiveDgnFile().IsReadOnly;
            var active = NativeSupportElements.ActiveModelToken();
            foreach (var item in api.GetEverythingFromDgn(connection))
            {
                if (item?.ClassDefinition?.Name != Pipeline || utilities.IsECInstanceMarkedForDeletion(item)) continue;
                var target = new PipeSyncTarget { Id = item.InstanceId,
                    Number = SchemaUtilities.GetDisplayNameForECInstance(item, true) };
                targets.Add(target);
                if (utilities.IsECInstanceFromReferenceFile(item) || utilities.IsECInstanceReferencedOut(item))
                { target.IsReference = true; continue; }
                if (string.IsNullOrWhiteSpace(target.Id) || !api.GetElementRefInfo(out var model, out var element, out _, item)
                    || element == null || ((IntPtr)model).ToInt64() != active)
                { target.Block = "非活动或来源不明"; continue; }
                using (var owner = Element.GetFromElementRef((IntPtr)element))
                {
                    if (owner == null || !owner.IsValid || owner.IsEffectivelyLocked(true, true)
                        || readOnly || !api.IsInstanceModifiable(item))
                    { target.Block = "锁定或不可编辑"; continue; }
                }
                foreach (var field in fields)
                {
                    try
                    {
                        var value = item.GetPropertyValue(field.Key);
                        if (value == null || (!field.CompareOnly && value is IECCalculatedPropertyValue)) continue;
                        if (field.IsText) target.TextValues[field.Key] = value.IsNull ? null : value.StringValue;
                        else target.Values[field.Key] = value.IsNull ? (double?)null : value.DoubleValue;
                    }
                    catch (Exception) when (field.CompareOnly)
                    {
                        // A missing document link must not block unrelated pipeline changes.
                    }
                }
                writable?.Add(target.Id, item);
            }
            return targets;
        }

        internal static void Apply(string context, List<PipeSyncRow> rows)
        {
            if (!LicenseService.IsActivated || context != Context() || rows.Count == 0 || rows.Any(r => !r.Allowed))
                throw new InvalidOperationException("授权、活动模型或预览已变化，请重新检查。");
            var fields = rows.Select(r => r.Field).Distinct().ToList();
            var handles = new Dictionary<string, IECInstance>();
            PipeSyncPlan.Verify(rows, Read(fields, handles), false);
            var api = BMECApi.Instance;
            if (context != Context() || api.DeferCommits)
                throw new InvalidOperationException("模型或事务状态已变化，请重新检查。");
            var mark = PipeUndoScope.Begin();
            try
            {
                try
                {
                    using (var pending = new ChangeSet())
                    {
                        foreach (var group in rows.GroupBy(r => r.Id))
                        {
                            var instance = handles[group.Key];
                            foreach (var row in group)
                            {
                                var value = instance.GetPropertyValue(row.Field.Key);
                                if (row.Field.CompareOnly || value is IECCalculatedPropertyValue)
                                    throw new InvalidOperationException("不允许写入计算属性。");
                                if (row.Field.IsText) value.StringValue = row.Input;
                                else value.DoubleValue = row.Next.Value;
                            }
                            pending.Add(instance, ChangeSetElementState.Modified);
                        }
                        api.BMPersistenceService.CommitChangeSet(api.Connection, pending);
                    }
                }
                finally { PipeUndoScope.End(); }
                PipeSyncPlan.Verify(rows, Read(fields), true);
            }
            catch (Exception error)
            {
                try
                {
                    PipeUndoScope.Cancel(mark);
                    PipeSyncPlan.Verify(rows, Read(fields), false);
                }
                catch (Exception rollback)
                {
                    throw new InvalidOperationException(error.Message + " 无法确认撤销结果，请按备份核查。" + rollback.Message, error);
                }
                throw new InvalidOperationException("已撤销本次写入并核对原值。" + error.Message, error);
            }
        }
    }
}
