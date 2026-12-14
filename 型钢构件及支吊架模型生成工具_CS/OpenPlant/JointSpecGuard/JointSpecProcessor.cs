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
                            && JointSpecRule.Same(spec, JointSpecGuard.Instrument) && JointSpecGuard.CanPreserve(actual);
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

        private readonly List<WeakReference<IECInstance>> watched = new List<WeakReference<IECInstance>>();
        private bool filling, restoring;

        internal void Forget(IECInstance x)
        {
            if (selections.Remove(x)) x.ECPropertyValueChanged -= Changed;
        }

        internal bool HasPendingListeners => watched.Count != 0;

        internal void Cleanup(bool all)
        {
            for (int i = watched.Count - 1; i >= 0; i--)
            {
                if (watched[i].TryGetTarget(out var row) && selections.TryGetValue(row, out var candidate))
                {
                    if (!all && !candidate.Expired) continue;
                    Forget(row);
                }
                watched.RemoveAt(i);
            }
        }

        private void Watch(IECInstance x, Selection candidate)
        {
            if (!candidate.Watched)
            {
                watched.Add(new WeakReference<IECInstance>(x));
                candidate.Watched = true;
            }
            // Some native preference calls reset the instance event list.
            x.ECPropertyValueChanged -= Changed;
            x.ECPropertyValueChanged += Changed;
            JointSpecGuard.Log("WATCH_SPEC " + JointSpecAudit.Describe(x));
        }

        private void Changed(object sender, ECPropertyValueChangedEventArgs args)
        {
            if (!Enabled || restoring || filling || !JointSpecGuard.CanTrace) return;
            try
            {
                var property = args?.PropertyValue;
                if (property?.AccessString != "SPECIFICATION") return;
                var row = property.Instance;
                if (row == null || !selections.TryGetValue(row, out var candidate)) return;
                JointSpecGuard.Log("SPEC_CHANGED " + JointSpecAudit.Describe(row));
                if (!candidate.Matches(row, true) || !JointSpecGuard.CanPreserve(candidate.Target)) return;
                restoring = true;
                try
                {
                    property.StringValue = candidate.Target;
                    if (!JointSpecRule.Same(JointSpecAudit.Spec(row), candidate.Target))
                        throw new InvalidOperationException("临时实例等级恢复失败");
                    JointSpecGuard.Log("LATE_RESTORE " + JointSpecAudit.Describe(row));
                }
                finally { restoring = false; }
            }
            catch (Exception error) { JointSpecGuard.QueryError(error); }
        }

        private sealed class Selection
        {
            internal readonly string Class, Target;
            internal bool Restored, Watched;
            internal bool Expired => System.Diagnostics.Stopwatch.GetTimestamp() - started > 5L * System.Diagnostics.Stopwatch.Frequency;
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
                    !Expired &&
                    JointSpecRule.IsItem(Class) && Class == x.ClassDefinition.Name &&
                    id.Length > 0 && id == JointSpecAudit.Read(x, "SPECID") &&
                    code.Length > 0 && code == JointSpecAudit.Read(x, "CODE") &&
                    JointSpecRule.Same(JointSpecAudit.Spec(x), after ? JointSpecGuard.Instrument : Target);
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
                    // Only accept an instrument grade after a verified restore on this exact row.
                    preserve = selections.TryGetValue(x, out candidate)
                        && (candidate.Matches(x) || (candidate.Restored && candidate.Matches(x, true)))
                        && JointSpecGuard.CanPreserve(candidate.Target);
                }
            }
            catch (Exception error) { JointSpecGuard.QueryError(error); }
            var previous = filling;
            filling = true;
            try { native(); }
            catch { Forget(x); throw; }
            finally { filling = previous; }
            if (!trace) return;
            try
            {
                JointSpecGuard.Log("PREF_AFTER " + kind + " " + JointSpecAudit.Describe(x));
                if (preserve && Enabled && candidate.Matches(x, true) &&
                    selections.TryGetValue(x, out var current) && ReferenceEquals(candidate, current) &&
                    JointSpecGuard.CanPreserve(candidate.Target))
                {
                    // OPM fills the same object twice. Capture releases it at pre-G Added.
                    restoring = true;
                    try { x["SPECIFICATION"].StringValue = candidate.Target; }
                    finally { restoring = false; }
                    if (!JointSpecRule.Same(JointSpecAudit.Spec(x), candidate.Target))
                        throw new InvalidOperationException("等级恢复后回读不符");
                    JointSpecGuard.Log("PREF_RESTORE " + JointSpecAudit.Describe(x) + " repeat=" + candidate.Restored);
                    candidate.Restored = true;
                }
                if (preserve && Enabled && candidate.Matches(x) && JointSpecGuard.CanPreserve(candidate.Target)
                    && selections.TryGetValue(x, out var live) && ReferenceEquals(live, candidate))
                    Watch(x, candidate);
            }
            catch (Exception error) { JointSpecGuard.QueryError(error); }
        }

        public void FillCurrentPreferences(IECInstance x, bool fields) =>
            Fill(x, "fields=" + fields, () => Original.FillCurrentPreferences(x, fields));
        public void FillCurrentPreferences(IECInstance x, IECInstance template) =>
            Fill(x, "template", () => Original.FillCurrentPreferences(x, template));
    }
}
