using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SteelSectionProbe.PipeNumbers
{
    internal enum PipeWriteMode { EmptyOnly, EmptyOrZero, Overwrite }

    internal sealed class PipeSyncField
    {
        internal readonly string Name, Key;
        internal readonly bool Pressure;
        internal bool CompareOnly => Key == "PID_DOC_NO";
        internal bool IsText => Key == "FROM_COMPONENT" || Key == "TO_COMPONENT" || CompareOnly;
        internal readonly int Column;
        internal readonly string Unit;
        internal PipeSyncField(string name, string key, bool pressure, int column, string unit)
        {
            Name = name;
            Key = key;
            Pressure = pressure;
            Column = column;
            Unit = unit;
        }

        internal void Validate(string header)
        {
            string label = Regex.Replace(header.ToUpperInvariant(), @"[\s（）()]", "");
            string property = PipeTableHeaders.Property(header);
            if ((property != null && property != Name) || label.Contains("公称压力"))
                throw new InvalidOperationException(Name + " 与所选表头不符，请重新指定列。");
            if (IsText)
            {
                if (PipeTableHeaders.Quantity(header) != null)
                    throw new InvalidOperationException(Name + " 不能选用压力或温度列。");
                return;
            }
            if (Pressure)
            {
                string symbol = Unit == "bar(G)" ? "BAR" : Unit == "MPa(G)" ? "MPA" : Unit == "kPa(G)" ? "KPA" : null;
                if (symbol == null || Regex.IsMatch(label, @"绝压|绝对|ABS|PAA|BARA|MBAR|PSI|KG|℃|°C|温度|TEMPERATURE|兆帕|千帕|真空|负压差") ||
                    Regex.Matches(label, @"BAR|[MK]?PA").Cast<Match>().Any(m => m.Value != symbol))
                    throw new InvalidOperationException(Name + " 请核对表压单位，仅支持 kPa(G)、MPa(G)、bar(G)。不支持绝压。");
            }
            else if (Unit != "℃" || Regex.IsMatch(label, @"℉|°F|华氏|开尔文|压力|PRESSURE|BAR|PA\b")
                || Regex.IsMatch(header, @"[（(]\s*[KkFf]\s*[）)]"))
                throw new InvalidOperationException(Name + " 仅支持摄氏度。");
        }
    }

    internal sealed class PipeSyncTarget
    {
        internal string Number, Id, Block;
        internal bool IsReference;
        internal readonly Dictionary<string, string> TextValues = new Dictionary<string, string>();
        internal readonly Dictionary<string, double?> Values = new Dictionary<string, double?>();
    }

    internal sealed class PipeSyncRow
    {
        internal PipeSyncField Field;
        internal string Id;
        public string Number { get; internal set; }
        public string GroupKey => PipeNumberNumberKey.Of(Number);
        public string Property => Field.Name;
        public string Unit => Field.IsText ? "—" : Field.Pressure ? "kPa(G)" : "℃";
        public string Input { get; internal set; }
        public double? Old { get; internal set; }
        public double? Next { get; internal set; }
        internal string OldText;
        public object OldValue => Field.IsText ? (object)OldText : Old;
        public object NextValue => Field.CompareOnly ? null : Field.IsText ? (Allowed || Status == "已回读核对" ? (object)Input : null) : Next;
        internal bool HasOriginal => Field.IsText ? !string.IsNullOrWhiteSpace(OldText) : Old.HasValue;
        public string Status { get; internal set; }
        public bool Allowed => !Field.CompareOnly && (Status == "待补充" || Status == "待更新");
    }

    internal static class PipeSyncPlan
    {
        internal static void Verify(IEnumerable<PipeSyncRow> rows, IEnumerable<PipeSyncTarget> targets, bool saved)
        {
            var model = targets.ToLookup(t => PipeNumberNumberKey.Of(t.Number));
            foreach (var row in rows)
            {
                var matches = model[PipeNumberNumberKey.Of(row.Number)];
                var target = matches.FirstOrDefault();
                if (matches.Count() != 1 || target.Id != row.Id || target.IsReference || !string.IsNullOrEmpty(target.Block)
                    || !MatchesValue(target, row, saved))
                    throw new InvalidOperationException(row.Number + " " + row.Property + " 实例或数值核验失败，请重新预览。");
            }
        }

        private static bool MatchesValue(PipeSyncTarget target, PipeSyncRow row, bool saved)
        {
            if (row.Field.IsText)
                return target.TextValues.TryGetValue(row.Field.Key, out var text)
                    && text == (saved ? row.Input : row.OldText);
            return target.Values.TryGetValue(row.Field.Key, out var value)
                && value == (saved ? row.Next : row.Old);
        }

        internal static List<PipeSyncRow> Build(PipeNumberTable table, List<PipeSyncField> fields,
            IEnumerable<PipeSyncTarget> targets, PipeWriteMode mode)
        {
            return BuildPreview(table, fields, targets, mode, out _);
        }

        internal static List<PipeSyncRow> BuildPreview(PipeNumberTable table, List<PipeSyncField> fields,
            IEnumerable<PipeSyncTarget> targets, PipeWriteMode mode, out int skippedReferences)
        {
            skippedReferences = 0;
            if (fields.Count == 0) throw new InvalidOperationException("请指定至少一个属性列。");
            if (fields.Select(f => f.Column).Distinct().Count() != fields.Count ||
                fields.Any(f => f.Column == table.NumberColumnIndex))
                throw new InvalidOperationException("管线号和各属性必须使用不同列。");
            foreach (var field in fields) field.Validate(table.Headers[field.Column]);
            var model = targets.ToLookup(t => PipeNumberNumberKey.Of(t.Number));
            var source = table.Rows.ToLookup(r => PipeNumberNumberKey.Of(r.Number));
            var rows = new List<PipeSyncRow>();
            foreach (var group in source)
            {
                if (group.Key.Length == 0) continue;
                var matches = model[group.Key].ToList();
                if (matches.Count == 0) continue;
                // Keep a mixed active/reference collision blocked by the normal duplicate check.
                if (matches.All(t => t.IsReference))
                {
                    skippedReferences++;
                    continue;
                }
                bool repeated = group.Count() > 1;
                var target = matches.Count == 1 ? matches[0] : null;
                foreach (var record in group)
                foreach (var field in fields)
                {
                    var row = new PipeSyncRow { Number = record.Number, Field = field, Id = target?.Id,
                        Input = table.Cell(record, field.Column).Trim() };
                    rows.Add(row);
                    if (repeated) row.Status = "表格重号";
                    else if (matches.Count > 1) row.Status = "模型重号";
                    else if (!string.IsNullOrEmpty(target.Block)) row.Status = target.Block;
                    else if (field.IsText)
                    {
                        if (!target.TextValues.TryGetValue(field.Key, out row.OldText)) row.Status = "属性不可用";
                        else if (row.Input.Length == 0) row.Status = "空白跳过";
                        else if (row.Input == row.OldText) row.Status = "一致";
                        else if (field.CompareOnly) row.Status = "计算属性·只读";
                        else if (!row.HasOriginal) row.Status = "待补充";
                        else row.Status = mode == PipeWriteMode.Overwrite ? "待更新" : "保留原值";
                    }
                    else if (!target.Values.TryGetValue(field.Key, out var old)) row.Status = "属性不可用";
                    else
                    {
                        row.Old = old;
                        if (row.Input.Length == 0) { row.Status = "空白跳过"; continue; }
                        if (!double.TryParse(row.Input, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                            || double.IsNaN(value) || double.IsInfinity(value)
                            || (!field.Pressure && value < -273.15))
                        { row.Status = "数值无效"; continue; }
                        if (field.Unit == "MPa(G)") value *= 1000;
                        else if (field.Unit == "bar(G)") value *= 100;
                        if (double.IsInfinity(value)) { row.Status = "数值无效"; continue; }
                        row.Next = value;
                        row.Status = !old.HasValue ? "待补充" : old.Value == value ? "一致"
                            : mode == PipeWriteMode.Overwrite || (mode == PipeWriteMode.EmptyOrZero && old.Value == 0)
                                ? "待更新" : "保留原值";
                    }
                }
            }
            return rows;
        }
    }
}
