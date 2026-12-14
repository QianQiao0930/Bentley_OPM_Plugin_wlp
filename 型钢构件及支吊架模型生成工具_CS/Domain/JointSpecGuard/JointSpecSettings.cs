using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelSectionProbe
{
    internal sealed class JointSpecSettings
    {
        internal string Instrument;
        internal string[] Pipes = Array.Empty<string>();
        internal string[] Gaskets = Array.Empty<string>();
        internal string[] Bolts = Array.Empty<string>();

        internal static bool Has(string[] list, string item) => Array.Exists(list, x => JointSpecRule.Same(x, item));

        internal void Validate(string[] catalog, bool enable)
        {
            if (!Has(catalog, Instrument)) throw new InvalidOperationException("请选择仪表等级。");
            if (Has(Pipes, Instrument) || Pipes.Any(p => !Has(catalog, p)))
                throw new InvalidOperationException("管道等级与仪表等级冲突或已失效，请刷新。");
            if (Gaskets.Concat(Bolts).Any(p => !Has(Pipes, p)))
                throw new InvalidOperationException("请先指定管道等级，再勾选配件。");
            if (enable && Gaskets.Length + Bolts.Length == 0)
                throw new InvalidOperationException("请至少勾选一个管道等级的垫片或螺栓。");
        }

        internal string[] For(string[] classes)
        {
            if (classes.Length == 0) return Array.Empty<string>();
            if (classes.All(c => c == "GASKET")) return Gaskets;
            if (classes.All(c => c == "BOLT" || c == "STUD_BOLT")) return Bolts;
            return Gaskets.Intersect(Bolts, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
}
