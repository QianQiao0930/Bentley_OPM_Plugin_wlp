using System;
using System.Collections.Generic;
using System.Globalization;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 模型逻辑管线号与外部管线表的对比。纯逻辑，按管线号忽略大小写/首尾空白匹配。
    /// 模型未编号记录不参与对比，但会在汇总里计数。
    /// </summary>
    internal static class PipeNumberComparisonService
    {
        internal static PipeNumberComparisonResult Compare(PipeNumberQueryResult model,
            PipeNumberTable table)
        {
            if (model == null) throw new ArgumentNullException("model");
            if (table == null) throw new ArgumentNullException("table");

            var result = new PipeNumberComparisonResult
            {
                ComparedAt = DateTime.Now,
                Table = table,
                ModelResult = model,
                TableFileName = table.FileName ?? "",
                TableFilePath = table.FilePath ?? "",
                TableDataRowCount = table.DataRowCount,
                TableNumberRowCount = table.NumberRowCount,
                TableDuplicateNumberCount = table.DuplicateNumberCount,
                TableEmptyNumberRowCount = table.EmptyNumberRowCount
            };

            var modelGroups = new Dictionary<string, List<PipeNumberRow>>(
                StringComparer.OrdinalIgnoreCase);
            int modelNumberRows = 0;
            if (model.Rows != null)
            {
                foreach (PipeNumberRow row in model.Rows)
                {
                    if (row == null) continue;
                    if (row.IsUnnumbered)
                    {
                        result.UnnumberedModelRowCount++;
                        continue;
                    }
                    string key = PipeNumberNumberKey.Of(row.Number);
                    if (key.Length == 0)
                    {
                        result.UnnumberedModelRowCount++;
                        continue;
                    }
                    modelNumberRows++;
                    List<PipeNumberRow> list;
                    if (!modelGroups.TryGetValue(key, out list))
                    {
                        list = new List<PipeNumberRow>();
                        modelGroups.Add(key, list);
                    }
                    list.Add(row);
                }
            }
            result.ModelRowCount = modelNumberRows;
            result.ModelUniqueNumberCount = modelGroups.Count;

            var tableGroups = new Dictionary<string, List<PipeNumberTableRow>>(
                StringComparer.OrdinalIgnoreCase);
            if (table.Rows != null)
            {
                foreach (PipeNumberTableRow row in table.Rows)
                {
                    if (row == null) continue;
                    string key = PipeNumberNumberKey.Of(row.Number);
                    if (key.Length == 0) continue;
                    List<PipeNumberTableRow> list;
                    if (!tableGroups.TryGetValue(key, out list))
                    {
                        list = new List<PipeNumberTableRow>();
                        tableGroups.Add(key, list);
                    }
                    list.Add(row);
                }
            }
            result.TableUniqueNumberCount = tableGroups.Count;

            var keys = new HashSet<string>(modelGroups.Keys, StringComparer.OrdinalIgnoreCase);
            keys.UnionWith(tableGroups.Keys);
            foreach (string key in keys)
            {
                List<PipeNumberRow> modelRows;
                List<PipeNumberTableRow> tableRows;
                bool inModel = modelGroups.TryGetValue(key, out modelRows) && modelRows.Count > 0;
                bool inTable = tableGroups.TryGetValue(key, out tableRows) && tableRows.Count > 0;

                var row = new PipeNumberComparisonRow
                {
                    Number = inModel
                        ? (modelRows[0].Number ?? "").Trim()
                        : (tableRows[0].Number ?? "").Trim(),
                    Source = "—",
                    ReferenceName = "—",
                    ModelName = "—",
                    Depth = "—",
                    ModelStatus = "—",
                    TableSequence = "—",
                    TableQuantity = "—",
                    TablePid = "—",
                    TableRemark = "—",
                    TableOther = "—",
                    Note = "",
                    ModelDetail = "—",
                    ModelRows = inModel ? modelRows : new List<PipeNumberRow>()
                };

                if (inModel && inTable)
                {
                    row.Kind = PipeNumberComparisonKind.Both;
                    row.Comparison = "匹配";
                    row.ComparisonKey = "Both";
                    result.BothCount++;
                }
                else if (inModel)
                {
                    row.Kind = PipeNumberComparisonKind.ModelOnly;
                    row.Comparison = "模型有，表格无";
                    row.ComparisonKey = "ModelOnly";
                    result.ModelOnlyCount++;
                }
                else
                {
                    row.Kind = PipeNumberComparisonKind.TableOnly;
                    row.Comparison = "表格有，模型无";
                    row.ComparisonKey = "TableOnly";
                    result.TableOnlyCount++;
                }

                if (inModel)
                {
                    row.ModelRowCount = modelRows.Count;
                    row.ModelElementCount = SumElementCount(modelRows);

                    var values = new List<string>();
                    foreach (PipeNumberRow modelRow in modelRows) values.Add(modelRow.Source);
                    row.Source = OrDash(JoinDistinct(values));

                    values.Clear();
                    foreach (PipeNumberRow modelRow in modelRows) values.Add(modelRow.ReferenceName);
                    row.ReferenceName = OrDash(JoinDistinct(values));

                    values.Clear();
                    foreach (PipeNumberRow modelRow in modelRows) values.Add(modelRow.ModelName);
                    row.ModelName = OrDash(JoinDistinct(values));

                    values.Clear();
                    foreach (PipeNumberRow modelRow in modelRows)
                        values.Add(modelRow.Depth.ToString(CultureInfo.InvariantCulture));
                    row.Depth = OrDash(JoinDistinct(values));

                    values.Clear();
                    foreach (PipeNumberRow modelRow in modelRows) values.Add(modelRow.Status);
                    row.ModelStatus = OrDash(JoinDistinct(values));

                    row.ModelDetail = OrDash(BuildModelDetail(modelRows));
                }

                if (inTable)
                {
                    row.TableRowCount = tableRows.Count;
                    PipeNumberTableRow first = tableRows[0];
                    row.TableRow = first;
                    row.TableSequence = table.SequenceColumnIndex >= 0
                        ? OrDash(table.Cell(first, table.SequenceColumnIndex))
                        : first.DataIndex.ToString(CultureInfo.InvariantCulture);
                    row.TableQuantity = OrDash(table.Cell(first, table.QuantityColumnIndex));
                    row.TablePid = OrDash(table.Cell(first, table.PidColumnIndex));
                    row.TableRemark = OrDash(table.Cell(first, table.RemarkColumnIndex));
                    row.TableOther = OrDash(BuildOther(table, first));
                }

                var notes = new List<string>();
                if (inModel && modelRows.Count > 1)
                    notes.Add("模型有 " + modelRows.Count.ToString(CultureInfo.InvariantCulture)
                        + " 条同名管线");
                if (inTable && tableRows.Count > 1)
                    notes.Add("表格有 " + tableRows.Count.ToString(CultureInfo.InvariantCulture)
                        + " 行同号");
                row.Note = string.Join("；", notes.ToArray());
                result.Rows.Add(row);
            }

            result.Rows.Sort(CompareRows);
            if (table.Issues != null)
            {
                foreach (string issue in table.Issues)
                    if (!string.IsNullOrWhiteSpace(issue)) result.Issues.Add(issue);
            }
            return result;
        }

        internal static string OrDash(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();
        }

        private static string JoinDistinct(List<string> values)
        {
            if (values == null) return "";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (string value in values)
            {
                string trimmed = (value ?? "").Trim();
                if (trimmed.Length == 0) continue;
                if (seen.Add(trimmed)) list.Add(trimmed);
            }
            return list.Count == 0 ? "" : string.Join("；", list.ToArray());
        }

        private static int SumElementCount(List<PipeNumberRow> rows)
        {
            int total = 0;
            foreach (PipeNumberRow row in rows)
            {
                if (row == null) continue;
                total += row.ElementCount;
            }
            return total;
        }

        private static string BuildModelDetail(List<PipeNumberRow> rows)
        {
            var parts = new List<string>();
            foreach (PipeNumberRow row in rows)
            {
                if (row == null) continue;
                string detail = row.Source ?? "";
                if (!string.IsNullOrEmpty(row.ReferenceName)) detail += " / " + row.ReferenceName;
                if (!string.IsNullOrEmpty(row.ModelName)) detail += " / " + row.ModelName;
                detail += "（构件 " + row.ElementCount.ToString(CultureInfo.InvariantCulture)
                    + "，深度 " + row.Depth.ToString(CultureInfo.InvariantCulture)
                    + "，状态 " + (row.Status ?? "") + "）";
                parts.Add(detail);
            }
            return string.Join("；", parts.ToArray());
        }

        private static string BuildOther(PipeNumberTable table, PipeNumberTableRow row)
        {
            if (table == null || row == null) return "";
            var parts = new List<string>();
            for (int column = 0; column < table.Headers.Count; column++)
            {
                if (column == table.NumberColumnIndex || column == table.SequenceColumnIndex
                    || column == table.QuantityColumnIndex || column == table.PidColumnIndex
                    || column == table.RemarkColumnIndex) continue;
                string value = (table.Cell(row, column) ?? "").Trim();
                if (value.Length == 0) continue;
                string header = (table.Headers[column] ?? "").Trim();
                if (header.Length == 0)
                    header = "列" + (column + 1).ToString(CultureInfo.InvariantCulture);
                parts.Add(header + "=" + value);
            }
            return string.Join("；", parts.ToArray());
        }

        private static int CompareRows(PipeNumberComparisonRow left, PipeNumberComparisonRow right)
        {
            int compare = ((int)left.Kind).CompareTo((int)right.Kind);
            if (compare != 0) return compare;
            return StringComparer.OrdinalIgnoreCase.Compare(left.Number ?? "", right.Number ?? "");
        }
    }
}
