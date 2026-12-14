using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Bentley.ECObjects.Instance;
using Bentley.ECObjects.Schema;
using Bentley.OpenPlant.Modeler.Api;

namespace SteelSectionProbe
{
    // Decorate the native processor. Never edit EC instances or retry a native call.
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
                try
                {
                    var names = many != null ? many.Select(c => c.Name).ToArray()
                        : one == null ? Array.Empty<string>() : new[] { one.Name };
                    actual = JointSpecGuard.BeforeQuery(kind, names, spec, explicitSpec);
                }
                catch (Exception error) { JointSpecGuard.QueryError(error); }
                return native(actual);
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
        public void FillCurrentPreferences(IECInstance x, bool fields) => Original.FillCurrentPreferences(x, fields);
        public void FillCurrentPreferences(IECInstance x, IECInstance template) => Original.FillCurrentPreferences(x, template);
    }
}
