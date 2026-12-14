using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Bentley.ECObjects.Instance;
using Bentley.ECObjects.Schema;
using Bentley.OpenPlant.Modeler.Api;

namespace SteelSectionProbe
{
    // Each native call runs exactly once. Only a transient result can retain its original grade.
    internal sealed class JointSpecProcessor : ISpecProcessor
    {
        internal readonly ISpecProcessor Original;
        internal bool Enabled;
        [ThreadStatic] private static int depth;

        internal JointSpecProcessor(ISpecProcessor original)
        {
            Original = original ?? throw new InvalidOperationException("OPM 等级查询服务尚未初始化");
        }

        private T Select<T>(string kind, IECClass one, List<IECClass> many, string spec,
            bool explicitSpec, Func<string,T> native)
        {
            if (!Enabled || depth != 0) return native(spec);
            depth++;
            try
            {
                string actual = spec;
                string[] names = Array.Empty<string>();
                try
                {
                    names = many != null ? many.Select(c => c.Name).ToArray()
                        : one == null ? Array.Empty<string>() : new[] { one.Name };
                    actual = JointSpecGuard.BeforeQuery(kind, names, spec, explicitSpec);
                }
                catch (Exception error) { JointSpecGuard.QueryError(error); }
                var result = native(actual);
                try
                {
                    if (Enabled && JointSpecGuard.CanTrace && names.Any(JointSpecRule.IsItem))
                    {
                        var rows = (object)result as ECInstanceList;
                        var changed = explicitSpec && !JointSpecRule.Same(spec, actual)
                            && JointSpecRule.Same(spec, "INSTR") && JointSpecGuard.CanPreserve(actual);
                        JointSpecGuard.Log("RETURN " + kind + " selected=" + actual +
                            " rows=" + (rows == null ? "none/count" : rows.Count.ToString()));
                        if (rows != null)
                            foreach (IECInstance row in rows)
                            {
                                if (row == null) continue;
                                Forget(row);
                                var candidate = new Selection(row, actual);
                                bool track = changed && names.Contains(candidate.Class) && candidate.Matches(row);
                                if (track) selections.Add(row, candidate);
                                JointSpecGuard.Log("RESULT " + JointSpecAudit.Describe(row) + " tracked=" + track);
                            }
                    }
                }
                catch (Exception error) { JointSpecGuard.QueryError(error); }
                return result;
            }
            finally { depth--; }
        }

        public int SelectSpec(IECInstance x, bool dialog, bool count) =>
            Select("instance-count", x?.ClassDefinition, null, null, false, s => Original.SelectSpec(x, dialog, count));
        public ECInstanceList SelectSpec(IECInstance x, bool dialog) =>
            Select("instance", x?.ClassDefinition, null, null, false, s => Original.SelectSpec(x, dialog));
        public ECInstanceList SelectSpec(List<IECClass> c, Hashtable where, string spec, bool dialog, string title, Hashtable settings) =>
            Select("list-settings", null, c, spec, true, s => Original.SelectSpec(c, where, s, dialog, title, settings));
        public ECInstanceList SelectSpec(List<IECClass> c, Hashtable where, string spec, bool dialog, string title) =>
            Select("list-filter", null, c, spec, true, s => Original.SelectSpec(c, where, s, dialog, title));
        public ECInstanceList SelectSpec(IECClass c, Hashtable where, string spec, bool dialog, string title) =>
            Select("filter", c, null, spec, true, s => Original.SelectSpec(c, where, s, dialog, title));
        public ECInstanceList SelectSpec(IECClass c, double size, string spec, bool dialog, string title) =>
            Select("size", c, null, spec, true, s => Original.SelectSpec(c, size, s, dialog, title));
        public ECInstanceList SelectSpec(List<IECClass> c, double size, string spec, bool dialog, IECInstance old) =>
            Select(old == null ? "list-size" : "existing", null, c, spec, old == null, s => Original.SelectSpec(c, size, s, dialog, old));
        public IECInstance UpdateInstanceFromSpec(IECInstance x) => Original.UpdateInstanceFromSpec(x);
        public string GetCurrentPreferenceValue(string name) => Original.GetCurrentPreferenceValue(name);
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IECInstance, Selection> selections =
            new System.Runtime.CompilerServices.ConditionalWeakTable<IECInstance, Selection>();

        internal void Forget(IECInstance x) => selections.Remove(x);

        private sealed class Selection
        {
            internal readonly string Class, Target;
            internal bool Restored;
            private readonly string code, id, source;
            private readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();

            internal Selection(IECInstance x, string target)
            {
                Class = x.ClassDefinition.Name;
                Target = target;
                source = x.InstanceId;
                id = JointSpecAudit.Read(x, "SPECID");
                code = JointSpecAudit.Read(x, "CODE");
            }

            // Before insertion OPM uses a catalogue row ID, e.g. A1B.mdb48.
            // Accept only the selected database and a strictly numeric row suffix.
            private bool IsQueryResult(string current)
            {
                if (string.IsNullOrEmpty(current) || current == "mechanical") return true;
                var prefix = Target + ".mdb";
                if (current != source || !current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || current.Length == prefix.Length) return false;
                for (int i = prefix.Length; i < current.Length; i++)
                    if (current[i] < '0' || current[i] > '9') return false;
                return true;
            }

            internal bool Matches(IECInstance x, bool after = false)
            {
                return IsQueryResult(x.InstanceId) &&
                    System.Diagnostics.Stopwatch.GetTimestamp() - started <= 5L * System.Diagnostics.Stopwatch.Frequency &&
                    JointSpecRule.IsItem(Class) && Class == x.ClassDefinition.Name &&
                    id.Length > 0 && id == JointSpecAudit.Read(x, "SPECID") &&
                    code.Length > 0 && code == JointSpecAudit.Read(x, "CODE") &&
                    JointSpecRule.Same(JointSpecAudit.Spec(x), after ? "INSTR" : Target);
            }
        }

        private void Fill(IECInstance x, string kind, Action native)
        {
            if (!Enabled || x == null || !JointSpecGuard.CanTrace) { native(); return; }
            Selection candidate = null;
            bool trace = false, preserve = false;
            try
            {
                trace = JointSpecRule.IsItem(x.ClassDefinition.Name);
                if (trace)
                {
                    JointSpecGuard.Log("PREF_BEFORE " + kind + " " + JointSpecAudit.Describe(x));
                    // JointConnection writes the requested spec between two template calls.
                    // Only accept an INSTR entry after a verified restore on this exact row.
                    preserve = selections.TryGetValue(x, out candidate)
                        && (candidate.Matches(x) || (candidate.Restored && candidate.Matches(x, true)))
                        && JointSpecGuard.CanPreserve(candidate.Target);
                }
            }
            catch (Exception error) { JointSpecGuard.QueryError(error); }
            try { native(); }
            catch { Forget(x); throw; }
            if (!trace) return;
            try
            {
                JointSpecGuard.Log("PREF_AFTER " + kind + " " + JointSpecAudit.Describe(x));
                if (preserve && Enabled && candidate.Matches(x, true) &&
                    selections.TryGetValue(x, out var current) && ReferenceEquals(candidate, current) &&
                    JointSpecGuard.CanPreserve(candidate.Target))
                {
                    // OPM fills the same object twice. Capture releases it at pre-G Added.
                    x["SPECIFICATION"].StringValue = candidate.Target;
                    if (!JointSpecRule.Same(JointSpecAudit.Spec(x), candidate.Target))
                        throw new InvalidOperationException("等级恢复后回读不符");
                    JointSpecGuard.Log("PREF_RESTORE " + JointSpecAudit.Describe(x) + " repeat=" + candidate.Restored);
                    candidate.Restored = true;
                }
            }
            catch (Exception error) { JointSpecGuard.QueryError(error); }
        }

        public void FillCurrentPreferences(IECInstance x, bool fields) =>
            Fill(x, "fields=" + fields, () => Original.FillCurrentPreferences(x, fields));
        public void FillCurrentPreferences(IECInstance x, IECInstance template) =>
            Fill(x, "template", () => Original.FillCurrentPreferences(x, template));
    }
}
