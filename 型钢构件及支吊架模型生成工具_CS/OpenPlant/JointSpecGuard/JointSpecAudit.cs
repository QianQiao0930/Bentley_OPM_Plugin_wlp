using System;
using System.Linq;
using Bentley.ECObjects.Instance;
using Bentley.OpenPlant.Modeler.Api;
using Bentley.OpenPlantModeler.SDK.Utilities;

namespace SteelSectionProbe
{
    internal static class JointSpecAudit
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
            Name(x) + "/" + Read(x, "TYPE") + "/" + x.InstanceId + "/" + Spec(x) + "/" + Read(x, "CODE") + "/" + Read(x, "SYS_ID") +
            " SPECID=" + Read(x, "SPECID") + " ref=" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x);

        internal static IECInstance Load(string id)
        {
            var instance = DgnUtilities.GetInstanceByInstanceId(id);
            if (instance == null || instance.InstanceId != id) throw new InvalidOperationException("无法回读实例 " + id);
            return instance;
        }

        private static bool CheckItems(IECInstance joint, string target)
        {
            var items = BMECApi.Instance.GetSealAndFastenersForJoint(joint).Cast<IECInstance>().ToArray();
            var selected = items.Where(x => JointSpecGuard.Covers(Name(x), target)).ToArray();
            var result = JointSpecGuard.CheckSelected(target, selected.Select(Name).ToArray(), selected.Select(Spec).ToArray());
            JointSpecGuard.Log("joint=" + joint.InstanceId + " target=" + target + " " + result + " " +
                string.Join(" ", items.Select(Describe)));
            return result == "等级一致" || result == "等级不符";
        }

        internal static bool Inspect(IECInstance joint)
        {
            var api = BMECApi.Instance;
            if (!Flange(joint)) return true;
            var ports = api.GetRelatedPortsForJoint(joint).Cast<IECInstance>().ToArray();
            if (ports.Length != 2) throw new InvalidOperationException("连接端口数 " + ports.Length);
            var owners = ports.Select(p => api.GetPortOwnerComponent(p)).ToArray();
            JointSpecGuard.Log("ends=" + string.Join(" ", owners.Select(Describe)));
            var target = JointSpecRule.Target(Spec(owners[0]), Spec(owners[1]), JointSpecGuard.Instrument);
            if (target == null) return true;
            return CheckItems(joint, target);
        }
    }
}
