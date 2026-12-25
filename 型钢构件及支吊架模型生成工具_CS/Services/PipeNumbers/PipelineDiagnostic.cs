using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SteelSectionProbe.PipeNumbers
{
    internal sealed class PipelineDiagnostic
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string GuidText { get; set; }
        public string InstanceId { get; set; }
        public string Origin { get; set; }
        public string File { get; set; }
        public string Model { get; set; }
        public int Components { get; set; }
        public string Warning { get; set; }
        public string Status { get; private set; }
        public bool Collision { get; private set; }
        public bool Issue => Status != "正常";

        internal static void Analyze(List<PipelineDiagnostic> rows)
        {
            // Match Dictionary<string,...> exactly, including empty strings and case.
            var keys = rows.Where(r => r.GuidText != null).ToLookup(r => r.GuidText, StringComparer.Ordinal);
            var ids = rows.ToLookup(r => r.InstanceId, StringComparer.Ordinal);
            var names = rows.ToLookup(r => r.Name, StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var issues = new List<string>();
                var group = keys[row.GuidText];
                row.Collision = group.Skip(1).Any();
                if (row.Collision)
                {
                    string kind = group.Any(r => string.IsNullOrWhiteSpace(r.InstanceId))
                        ? "实例待核实"
                        : group.Any(r => r.InstanceId != row.InstanceId) ? "不同实例 ID" : "同一 ID 重复出现";
                    issues.Add("GUID 重复（" + kind + "）");
                }
                if (string.IsNullOrWhiteSpace(row.GuidText)) issues.Add("GUID 空或不可用");
                if (string.IsNullOrWhiteSpace(row.InstanceId)) issues.Add("实例 ID 缺失");
                else if (ids[row.InstanceId].Skip(1).Any()) issues.Add("实例 ID 重复");
                if (string.IsNullOrWhiteSpace(row.Name)) issues.Add("名称为空");
                else if (names[row.Name].Skip(1).Any()) issues.Add("名称重复");
                if (!string.IsNullOrEmpty(row.Warning)) issues.Add(row.Warning);
                row.Status = issues.Count == 0 ? "正常" : string.Join("；", issues);
            }
        }

        internal bool Matches(string query) => Fields().Any(s =>
            s != null && s.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);

        private string[] Fields() => new[] { Index.ToString(), Status, Name, GuidText,
            InstanceId, Origin, File, Model, Components.ToString() };

        private static string Quote(string value)
        {
            string s = value ?? "";
            if ("=+-@".Contains(s.TrimStart().FirstOrDefault())) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        internal static string Report(IEnumerable<PipelineDiagnostic> rows, string activeFile)
        {
            var csv = new StringBuilder("序号,诊断,管线名称,GUID,ECInstanceId,来源,文件,模型,组件数,扫描文件\r\n");
            foreach (var row in rows)
                csv.AppendLine(string.Join(",", row.Fields().Concat(new[] { activeFile }).Select(Quote)));
            return csv.ToString();
        }
    }
}
