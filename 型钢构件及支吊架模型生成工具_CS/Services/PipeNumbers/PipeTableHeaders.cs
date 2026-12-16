using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SteelSectionProbe.PipeNumbers
{
    internal static class PipeTableHeaders
    {
        internal static string Letter(int index)
        {
            string result = "";
            for (int i = index + 1; i > 0; i = (i - 1) / 26)
                result = (char)('A' + (i - 1) % 26) + result;
            return result;
        }

        private static string Compact(string text) =>
            Regex.Replace(text ?? "", @"[\s._（）()\-]", "").ToUpperInvariant();

        internal static string Quantity(string text)
        {
            string s = Compact(text);
            bool p = s.Contains("压力") || s.Contains("PRESSURE")
                || Regex.IsMatch(text ?? "", @"(?i)press");
            bool t = s.Contains("温度") || s.Contains("TEMPERATURE");
            return p == t ? null : p ? "压力" : "温度";
        }

        private static string Condition(string text)
        {
            string s = Compact(text);
            if (s.Contains("最大") || s.Contains("MAX")) return "最大";
            if (s.Contains("最小") || s.Contains("MINIMUM")) return "最小";
            if (s.Contains("试验") || s.Contains("TEST")) return "试验";
            if (s.Contains("设计") || s.Contains("DESIGN") || s.StartsWith("DES") || s.EndsWith("DES")) return "设计";
            if (s.Contains("正常") || s.Contains("操作") || s.Contains("NORMAL") || s.Contains("OPERATING")
                || s.StartsWith("NOR") || s.EndsWith("NOR")) return "操作";
            return null;
        }

        internal static string Property(string text)
        {
            string label = Compact(text);
            if (Regex.IsMatch(label, "^(FROM|FROM起点|起点|起点FROM|FROMCOMPONENT)$")) return "起点";
            if (Regex.IsMatch(label, "^(TO|TO终点|终点|终点TO|TOCOMPONENT)$")) return "终点";
            if (Regex.IsMatch(label, "^(所属)?P&?ID(DOC)?(NO|NUMBER)?(P&?ID)?(图号|号)?$")) return "PID图号";
            string quantity = Quantity(text), condition = Condition(text);
            return quantity == null || condition == null ? null : condition + quantity;
        }

        internal static string SuggestedUnit(string text)
        {
            string s = Compact(text);
            if (Regex.IsMatch(s, "绝压|绝对|ABS|BARA|PAA|MBAR")) return null;
            if (s.Contains("BARG")) return "bar(G)";
            if (s.Contains("MPAG")) return "MPa(G)";
            if (s.Contains("KPAG")) return "kPa(G)";
            return null;
        }

        internal static int UniqueColumn(IList<string> headers, string property)
        {
            var matches = Enumerable.Range(0, headers.Count).Where(i => Property(headers[i]) == property).ToList();
            return matches.Count == 1 ? matches[0] : -1;
        }

        internal static int NumberColumn(List<string> cells) => cells.FindIndex(h => Regex.IsMatch(Compact(h),
            "^(管道编号|管线编号|管线号|管道号|LINENUMBER|LINENO|LINEIDENTIFICATION|PIPENO|PIPENUMBER)$"));

        // Flatten only recognised parent/child groups. Never propagate merged values into data rows.
        internal static void Flatten(List<List<string>> rows, List<int> numbers)
        {
            for (int top = 0; top < Math.Min(rows.Count - 1, 60); top++)
            {
                var parent = rows[top];
                int number = NumberColumn(parent);
                if (number < 0 || !parent.Any(h => Quantity(h) != null)) continue;
                var headers = new List<string>(parent);
                int last = top;
                for (int r = top + 1; r < Math.Min(top + 7, rows.Count); r++)
                {
                    var child = rows[r];
                    if (number < child.Count && !string.IsNullOrWhiteSpace(child[number])) break;
                    bool found = false;
                    for (int c = 0; c < child.Count; c++)
                    {
                        if (string.IsNullOrWhiteSpace(child[c])) continue;
                        while (headers.Count <= c) headers.Add("");
                        string group = c < parent.Count ? parent[c] : "";
                        string condition = Condition(child[c]);
                        if (Property(group) == "试验压力")
                        {
                            // In a Pressure Test group only Press is a value. Medium and Leak Test are not.
                            headers[c] = Quantity(child[c]) == "压力" ? group + " / " + child[c] : child[c];
                            found = true;
                        }
                        else if (Quantity(group) != null && condition != null)
                        {
                            headers[c] = group + " / " + child[c];
                            found = true;
                        }
                        else if (headers[c].Length == 0 || Compact(headers[c]).Contains("LINEIDENTIFICATION"))
                            headers[c] = child[c];
                    }
                    if (found) last = r;
                }
                if (last == top) continue;
                rows[top] = headers;
                rows.RemoveRange(top + 1, last - top);
                numbers.RemoveRange(top + 1, last - top);
                return;
            }
        }
    }
}
