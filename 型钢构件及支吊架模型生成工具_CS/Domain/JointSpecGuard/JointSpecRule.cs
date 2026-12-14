using System;

namespace SteelSectionProbe
{
    internal static class JointSpecRule
    {
        internal static bool Same(string a, string b)
        {
            return !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // Unknown project specs are candidates for the audit only. Writes require explicit inclusion.
        internal static string Target(string left, string right)
        {
            if (Same(left, "INSTR") == Same(right, "INSTR")) return null;
            var pipe = Same(left, "INSTR") ? right : left;
            return string.IsNullOrWhiteSpace(pipe) ? null : pipe.Trim();
        }

        internal static bool IsFlangeJoint(string name, string type) =>
            name == "FLANGE_JOINT" || (name == "JOINT" && Same(type, "FLANGE_JOINT"));

        internal static bool IsItem(string name)
        {
            return name == "GASKET" || name == "BOLT" || name == "STUD_BOLT";
        }

        internal static string Check(string target, string[] classes, string[] specs)
        {
            if (string.IsNullOrWhiteSpace(target) || classes.Length != specs.Length) return "无法核对";
            int seals = 0, bolts = 0;
            bool mismatch = false;
            for (int i = 0; i < classes.Length; i++)
            {
                if (!IsItem(classes[i]) || string.IsNullOrWhiteSpace(specs[i])) return "未知连接件或等级";
                if (classes[i] == "GASKET") seals++; else bolts++;
                mismatch |= !Same(target, specs[i]);
            }
            if (seals != 1 || bolts != 1) return "非单垫片单螺栓组";
            return mismatch ? "等级不符" : "等级一致";
        }
    }
}
