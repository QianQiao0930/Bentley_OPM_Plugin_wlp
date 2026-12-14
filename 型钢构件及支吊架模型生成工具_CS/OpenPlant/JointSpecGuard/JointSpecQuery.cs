using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Bentley.DgnPlatformNET;
using Bentley.ECObjects.Instance;
using Bentley.OpenPlant.Modeler.Api;
using static SteelSectionProbe.JointSpecAudit;

namespace SteelSectionProbe
{
    internal static partial class JointSpecGuard
    {
        private static JointSpecProcessor processor;

        internal static bool CanTrace => !busy && timer != null && timer.Dispatcher.CheckAccess();

        internal static bool CanPreserve(string target) =>
            CanTrace && allowed.Any(s => JointSpecRule.Same(s, target)) && Context() == model &&
            !TransactionManager.IsUndoInProgress && LicenseService.IsActivated &&
            ReferenceEquals(api.SpecProcessor, processor);

        internal static void QueryError(Exception error)
        {
            if (timer == null || !timer.Dispatcher.CheckAccess()) return;
            allowed = Array.Empty<string>();
            Log("QUERY_BYPASS " + error.Message);
            timer.Start();
        }

        // OPM 2024 does not pass the mating ports to ISpecProcessor. Read only the
        // current fastener utility, never reuse a last-picked flange across queries.
        private static object Field(FastenerPlacementUtility utility, string name) =>
            utility == null ? null : typeof(FastenerPlacementUtility)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(utility);

        private static bool Temporary(IECInstance x) =>
            x != null && (string.IsNullOrEmpty(x.InstanceId) || x.InstanceId == "mechanical");

        private static bool Matches(IECInstance x, IECInstance other) =>
            x != null && other != null && (ReferenceEquals(x, other) ||
                (!Temporary(x) && x.InstanceId == other.InstanceId));

        private static bool NewPair(IECInstance a, IECInstance b, IECInstance pa, IECInstance pb)
        {
            if (a == null || b == null || pa == null || pb == null) return false;
            if (Temporary(a) && Temporary(b)) return false;
            if (Temporary(a) || Temporary(b))
            {
                var tool = api.CurrentPlacementTool;
                var moving = tool?.ECObject?.Instance;
                var fixedEnd = tool?.ConnectingObject?.Instance;
                return (Matches(a, moving) && Matches(b, fixedEnd)) ||
                       (Matches(b, moving) && Matches(a, fixedEnd));
            }
            // OPM may take longer than the audit timer to query the second item.
            // Require both port relationships and a fresh, uncompleted joint ID.
            if (Temporary(pa) || Temporary(pb) || pa.InstanceId == pb.InstanceId) return false;
            var joint = api.GetRelatedJointForPort(pa);
            if (joint == null || !Flange(joint) || string.IsNullOrEmpty(joint.InstanceId) ||
                !newJoints.TryGetValue(joint.InstanceId, out var added) ||
                Stopwatch.GetTimestamp() - added > 5L * Stopwatch.Frequency) return false;
            return Matches(joint, api.GetRelatedJointForPort(pb)) &&
                Matches(a, api.GetPortOwnerComponent(pa)) && Matches(b, api.GetPortOwnerComponent(pb));
        }

        internal static string BeforeQuery(string kind, string[] classes, string spec, bool explicitSpec)
        {
            if (!CanTrace || allowed.Length == 0 || !classes.Any(JointSpecRule.IsItem)) return spec;
            if (TransactionManager.IsUndoInProgress) { ResetPending(); return spec; }
            timer.Start();
            var label = "QUERY " + kind + " classes=" + string.Join(",", classes) + " requested=" + (spec ?? "<none>");
            if (Context() != model || !LicenseService.IsActivated)
            {
                allowed = Array.Empty<string>();
                pending.Clear();
                Log(label + " BYPASS context");
                return spec;
            }
            var calls = new StackTrace(false).GetFrames()?.Select(f => f.GetMethod())
                .Where(m => m != null && (m.DeclaringType == typeof(FastenerPlacementUtility)
                    || m.DeclaringType?.FullName == "Bentley.OpenPlant.Modeler.Api.JointConnection"))
                .Select(m => m.Name).ToArray() ?? Array.Empty<string>();
            var utility = api.FastenerPlacementUtil;
            var a = (Field(utility, "_toConnectComp") as BMECObject)?.Instance;
            var b = (Field(utility, "_connectingComp") as BMECObject)?.Instance;
            var pa = (Field(utility, "_toConnectPort") as Bentley.Building.Mechanical.Components.Port)?.Instance;
            var pb = (Field(utility, "_connectingPort") as Bentley.Building.Mechanical.Components.Port)?.Instance;
            var left = a == null ? "" : Spec(a);
            var right = b == null ? "" : Spec(b);
            var leftClass = a == null ? "" : Name(a);
            var rightClass = b == null ? "" : Name(b);
            var endA = Read(pa, "END_PREPARATION");
            var endB = Read(pb, "END_PREPARATION");
            var pair = NewPair(a, b, pa, pb);
            var eligible = explicitSpec && pair && calls.Length > 0 &&
                JointSpecRule.Same(endA, "FLANGED") && JointSpecRule.Same(endB, "FLANGED");
            var selected = JointSpecRule.Choose(spec, classes, settings.For(classes), left, right, leftClass, rightClass, eligible && allowed.Length > 0, Instrument);
            if (selected != spec) LastQuery = string.Join(" / ", classes) + " → " + selected;
            Log(label + " active=" + api.CurrentSpecName + " via=" + string.Join("/", calls) +
                " ends=" + leftClass + "/" + left + "/" + endA + "," + rightClass + "/" + right + "/" + endB +
                " ids=" + a?.InstanceId + "," + b?.InstanceId + " newPair=" + pair + " eligible=" + eligible + " selected=" + selected +
                (selected == spec ? " PASS" : " OVERRIDE"));
            return selected;
        }
    }
}
