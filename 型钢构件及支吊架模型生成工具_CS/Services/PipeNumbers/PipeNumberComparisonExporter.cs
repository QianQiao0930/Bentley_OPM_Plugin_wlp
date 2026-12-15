using System;
using System.Collections.Generic;
using System.Globalization;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 把管线号对比结果导出为 xlsx。复用仓库现有的 Excel 包写入器。
    /// 分类明细分工作表列出，便于直接在 Excel 中筛选。
    /// </summary>
    internal static class PipeNumberComparisonExporter
    {
        internal static void WriteExcel(string path, PipeNumberComparisonResult comparison)
        {
            if (comparison == null) throw new ArgumentNullException("comparison");
            SteelSectionProbe.SupportStatisticsExporter.WriteWorkbook(path, BuildSheets(comparison));
        }

        private static List<KeyValuePair<string, List<object[]>>> BuildSheets(
            PipeNumberComparisonResult comparison)
        {
            var sheets = new List<KeyValuePair<string, List<object[]>>>();
            sheets.Add(new KeyValuePair<string, List<object[]>>("对比汇总", BuildSummary(comparison)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("对比结果", BuildComparisonSheet(comparison, null)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("模型有表格无",
                BuildComparisonSheet(comparison, PipeNumberComparisonKind.ModelOnly)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("表格有模型无",
                BuildComparisonSheet(comparison, PipeNumberComparisonKind.TableOnly)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("匹配",
                BuildComparisonSheet(comparison, PipeNumberComparisonKind.Both)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("原始表格", BuildRawTable(comparison.Table)));
            sheets.Add(new KeyValuePair<string, List<object[]>>("模型管线", BuildModelSheet(comparison.ModelResult)));
            return sheets;
        }

        private static List<object[]> BuildSummary(PipeNumberComparisonResult comparison)
        {
            var rows = new List<object[]>
            {
                new object[] { "项目", "值" },
                new object[] { "对比时间", comparison.ComparedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) },
                new object[] { "模型管线号数", comparison.ModelUniqueNumberCount },
                new object[] { "表格管线号数", comparison.TableUniqueNumberCount },
                new object[] { "两边都有", comparison.BothCount },
                new object[] { "模型有，表格无", comparison.ModelOnlyCount },
                new object[] { "表格有，模型无", comparison.TableOnlyCount },
                new object[] { "模型记录数", comparison.ModelRowCount },
                new object[] { "模型未编号记录", comparison.UnnumberedModelRowCount },
                new object[] { "表格数据行数", comparison.TableDataRowCount },
                new object[] { "表格有号行数", comparison.TableNumberRowCount },
                new object[] { "表格重复号数", comparison.TableDuplicateNumberCount },
                new object[] { "表格空号行数", comparison.TableEmptyNumberRowCount },
                new object[] { "表格文件", comparison.TableFileName ?? "" },
                new object[] { "表格路径", comparison.TableFilePath ?? "" }
            };
            if (comparison.Table != null && comparison.Table.NumberColumnIndex >= 0
                && comparison.Table.NumberColumnIndex < comparison.Table.Headers.Count)
            {
                string column = (comparison.Table.Headers[comparison.Table.NumberColumnIndex] ?? "").Trim();
                if (column.Length == 0)
                    column = "第 " + (comparison.Table.NumberColumnIndex + 1)
                        .ToString(CultureInfo.InvariantCulture) + " 列";
                if (comparison.Table.NumberColumnManual) column += "（人工指定）";
                rows.Add(new object[] { "管线号列", column });
            }
            if (comparison.Table != null && !string.IsNullOrEmpty(comparison.Table.SheetName))
                rows.Add(new object[] { "表格工作表", comparison.Table.SheetName });
            if (comparison.Issues != null && comparison.Issues.Count > 0)
            {
                rows.Add(new object[0]);
                rows.Add(new object[] { "问题", "" });
                foreach (string issue in comparison.Issues)
                    rows.Add(new object[] { issue ?? "" });
            }
            return rows;
        }

        private static List<object[]> BuildComparisonSheet(PipeNumberComparisonResult comparison,
            PipeNumberComparisonKind? filter)
        {
            var rows = new List<object[]>
            {
                new object[]
                {
                    "管线号", "对比结果", "模型来源", "参考文件", "模型", "深度", "模型状态",
                    "模型构件数", "模型记录数", "表格序号", "表格数量", "所属P&ID图号",
                    "表格备注", "表格其他列", "说明", "模型明细"
                }
            };
            if (comparison.Rows == null) return rows;
            foreach (PipeNumberComparisonRow row in comparison.Rows)
            {
                if (row == null) continue;
                if (filter.HasValue && row.Kind != filter.Value) continue;
                rows.Add(new object[]
                {
                    row.Number ?? "", ComparisonCell(row), row.Source ?? "", row.ReferenceName ?? "",
                    row.ModelName ?? "", row.Depth ?? "", row.ModelStatus ?? "",
                    row.ModelElementCount, row.ModelRowCount, row.TableSequence ?? "",
                    row.TableQuantity ?? "", row.TablePid ?? "", row.TableRemark ?? "",
                    row.TableOther ?? "", row.Note ?? "", row.ModelDetail ?? ""
                });
            }
            return rows;
        }

        private static object ComparisonCell(PipeNumberComparisonRow row)
        {
            int style = row.Kind == PipeNumberComparisonKind.Both
                ? 2
                : (row.Kind == PipeNumberComparisonKind.ModelOnly ? 3 : 4);
            return new SteelSectionProbe.SupportStatisticsExporter.StyledCell(
                row.Comparison ?? "", style);
        }

        private static List<object[]> BuildRawTable(PipeNumberTable table)
        {
            var rows = new List<object[]>();
            if (table == null) return rows;
            var header = new object[Math.Max(1, table.ColumnCount)];
            for (int column = 0; column < header.Length; column++)
                header[column] = column < table.Headers.Count ? (table.Headers[column] ?? "") : "";
            rows.Add(header);
            foreach (PipeNumberTableRow row in table.Rows)
            {
                if (row == null) continue;
                var cells = new object[header.Length];
                for (int column = 0; column < cells.Length; column++)
                    cells[column] = column < row.Cells.Count ? (row.Cells[column] ?? "") : "";
                rows.Add(cells);
            }
            return rows;
        }

        private static List<object[]> BuildModelSheet(PipeNumberQueryResult model)
        {
            var rows = new List<object[]>
            {
                new object[] { "管线号", "来源", "参考文件", "模型", "深度", "状态", "构件数" }
            };
            if (model == null || model.Rows == null) return rows;
            foreach (PipeNumberRow row in model.Rows)
            {
                if (row == null) continue;
                rows.Add(new object[]
                {
                    row.Number ?? "", row.Source ?? "", row.ReferenceName ?? "", row.ModelName ?? "",
                    row.Depth, row.Status ?? "", row.ElementCount
                });
            }
            return rows;
        }
    }
}
