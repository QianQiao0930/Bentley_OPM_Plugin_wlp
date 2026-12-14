using System;
using System.Linq;
using Bentley.DgnPlatformNET;
using Bentley.ECObjects.Instance;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;
using Bentley.OpenPlantModeler.SDK.Utilities;
using SteelSectionProbe.PipeAlignment;

namespace SteelSectionProbe
{
    internal static class JointSpecUpdate
    {
        internal static string Name(IECInstance x) => x.ClassDefinition.Name;
        internal static string Read(IECInstance x, string property)
        {
            try { return x[property]?.XmlStringValue?.Trim() ?? ""; }
            catch (Exception) { return ""; }
        }
        internal static bool Flange(IECInstance x) => JointSpecRule.IsFlangeJoint(Name(x), Read(x, "TYPE"));
        internal static string Spec(IECInstance x) => Read(x, "SPECIFICATION");
        internal static string Describe(IECInstance x) =>
            Name(x) + "/" + Read(x, "TYPE") + "/" + x.InstanceId + "/" + Spec(x) + "/" + Read(x, "CODE") + "/" + Read(x, "SYS_ID");

        internal static IECInstance Load(string id)
        {
            var instance = DgnUtilities.GetInstanceByInstanceId(id);
            if (instance == null || instance.InstanceId != id) throw new InvalidOperationException("无法回读实例 " + id);
            return instance;
        }

        private static string CheckItems(IECInstance joint, string target, out IECInstance[] items)
        {
            items = BMECApi.Instance.GetSealAndFastenersForJoint(joint).Cast<IECInstance>().ToArray();
            var result = JointSpecRule.Check(target, items.Select(Name).ToArray(), items.Select(Spec).ToArray());
            JointSpecGuard.Log("joint=" + joint.InstanceId + " target=" + target + " " + result + " " +
                string.Join(" ", items.Select(Describe)));
            return result;
        }

        internal static void Inspect(IECInstance joint, string[] allowed)
        {
            var api = BMECApi.Instance;
            if (!Flange(joint)) return;
            var ports = api.GetRelatedPortsForJoint(joint).Cast<IECInstance>().ToArray();
            if (ports.Length != 2) throw new InvalidOperationException("连接端口数 " + ports.Length);
            var owners = ports.Select(p => api.GetPortOwnerComponent(p)).ToArray();
            JointSpecGuard.Log("ends=" + string.Join(" ", owners.Select(Describe)));
            var target = JointSpecRule.Target(Spec(owners[0]), Spec(owners[1]));
            if (target == null) return;
            IECInstance[] items;
            var result = CheckItems(joint, target, out items);
            if (allowed.Length == 0 || result == "等级一致") return;
            if (!allowed.Any(s => JointSpecRule.Same(s, target)) || result != "等级不符")
                throw new InvalidOperationException("目标等级未获启用或连接件不完整 " + target + " " + result);
            int pipe = JointSpecRule.Same(target, Spec(owners[0])) ? 0 : 1;
            if (!Name(owners[pipe]).EndsWith("FLANGE", StringComparison.Ordinal))
                throw new InvalidOperationException("管道侧不是法兰，跳过更新");
            if (items.Any(x => string.IsNullOrEmpty(x.InstanceId)) || owners.Any(x => string.IsNullOrEmpty(x.InstanceId))
                || ports.Any(x => string.IsNullOrEmpty(x.InstanceId)) || ports[0].InstanceId == ports[1].InstanceId)
                throw new InvalidOperationException("缺少可核对的实例标识");
            Update(joint.InstanceId, target, owners, ports, pipe);
        }

        private static unsafe void Update(string id, string target, IECInstance[] owners, IECInstance[] ports, int pipe)
        {
            var model = Session.Instance.GetActiveDgnModel();
            var api = BMECApi.Instance;
            if (model.IsReadOnly || Session.Instance.GetActiveDgnFile().IsReadOnly || api.DeferCommits ||
                TransactionManager.IsUndoInProgress || !LicenseService.IsActivated)
                throw new InvalidOperationException("当前模型或事务状态禁止更新");
            using (var a = new BMECObject(owners[pipe]))
            using (var b = new BMECObject(owners[1 - pipe]))
            {
                var active = (IntPtr)DgnModelRef.GetNativeDgnModelRefP(model, false);
                if (active == IntPtr.Zero || a.IsReadOnly || b.IsReadOnly || (IntPtr)a.get_ModelRef() != active || (IntPtr)b.get_ModelRef() != active)
                    throw new InvalidOperationException("跳过只读或参考模型连接");
                var pa = a.Ports.Single(p => p.Instance?.InstanceId == ports[pipe].InstanceId);
                var pb = b.Ports.Single(p => p.Instance?.InstanceId == ports[1 - pipe].InstanceId);
                var originalSpecs = owners.Select(Spec).ToArray();
                var originalIds = ports.Select(p => p.InstanceId).OrderBy(x => x).ToArray();
                var mark = PipeUndoScope.Begin();
                try
                {
                    try
                    {
                        var utility = new FastenerPlacementUtility();
                        utility.Init(a, b, pa, pb);
                        utility.PlaceUpdateFasteners(target, false);
                    }
                    finally { PipeUndoScope.End(); }
                    var current = Load(id);
                    var now = api.GetRelatedPortsForJoint(current).Cast<IECInstance>().Select(p => p.InstanceId).OrderBy(x => x);
                    IECInstance[] changed;
                    if (!Flange(current) || !originalIds.SequenceEqual(now)
                        || !originalSpecs.SequenceEqual(owners.Select(x => Spec(Load(x.InstanceId))))
                        || CheckItems(current, target, out changed) != "等级一致")
                        throw new InvalidOperationException("连接或等级回读不符");
                    JointSpecGuard.Log("已更新并核对等级 " + id);
                }
                catch (Exception error)
                {
                    try { PipeUndoScope.Cancel(mark); }
                    catch (Exception rollback) { throw new InvalidOperationException("回退失败，请检查模型 " + rollback.Message, error); }
                    throw new InvalidOperationException("已回退本次更新 " + error.Message, error);
                }
            }
        }
    }
}
