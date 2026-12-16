using System;
using System.Collections.Generic;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>从管线表读取的一行原始数据（列顺序与 PipeNumberTable.Headers 一致）。</summary>
    internal sealed class PipeNumberTableRow
    {
        internal int DataIndex { get; set; }
        internal string Number { get; set; }
        internal List<string> Cells { get; private set; }

        internal PipeNumberTableRow()
        {
            Cells = new List<string>();
        }
    }

    /// <summary>解析后的管线表。</summary>
    internal sealed class PipeNumberTable
    {
        internal PipeNumberTable()
        {
            Headers = new List<string>();
            Rows = new List<PipeNumberTableRow>();
            Issues = new List<string>();
            NumberColumnIndex = -1;
            SequenceColumnIndex = -1;
            QuantityColumnIndex = -1;
            PidColumnIndex = -1;
            RemarkColumnIndex = -1;
        }

        internal string FilePath { get; set; }
        internal string FileName { get; set; }
        internal string SheetName { get; set; }
        internal char Delimiter { get; set; }
        internal int FirstDataRow { get; set; }
        internal int HeaderRowIndex { get; set; }
        internal int NumberColumnIndex { get; set; }
        internal bool NeedsColumnSelection { get; set; }
        internal bool NumberColumnManual { get; set; }
        internal int SequenceColumnIndex { get; set; }
        internal int QuantityColumnIndex { get; set; }
        internal int PidColumnIndex { get; set; }
        internal int RemarkColumnIndex { get; set; }
        internal List<string> Headers { get; private set; }
        internal List<PipeNumberTableRow> Rows { get; private set; }
        internal List<string> Issues { get; private set; }
        internal int ColumnCount { get { return Headers.Count; } }
        internal int DataRowCount { get { return Rows.Count; } }
        internal int NumberRowCount { get; set; }
        internal int UniqueNumberCount { get; set; }
        internal int DuplicateNumberCount { get; set; }
        internal int EmptyNumberRowCount { get; set; }

        internal string Cell(PipeNumberTableRow row, int column)
        {
            if (row == null || column < 0 || row.Cells == null || column >= row.Cells.Count)
                return "";
            return row.Cells[column] ?? "";
        }

        /// <summary>列出可作为管线号列的候选列及示例值，供人工指定。</summary>
        internal List<PipeNumberColumnOption> GetColumnOptions()
        {
            var options = new List<PipeNumberColumnOption>();
            for (int column = 0; column < Headers.Count; column++)
            {
                string header = (Headers[column] ?? "").Trim();
                var samples = new List<string>();
                foreach (PipeNumberTableRow row in Rows)
                {
                    string value = Cell(row, column).Trim();
                    if (value.Length == 0) continue;
                    samples.Add(value);
                    if (samples.Count >= 3) break;
                }
                if (header.Length == 0 && samples.Count == 0) continue;
                options.Add(new PipeNumberColumnOption
                {
                    ColumnIndex = column,
                    ColumnLabel = "第 " + (column + 1).ToString() + " 列",
                    Header = header.Length == 0 ? "（无表头）" : header,
                    Samples = samples.Count == 0 ? "（无示例值）" : string.Join("  |  ", samples.ToArray())
                });
            }
            return options;
        }
    }

    /// <summary>人工指定管线号列时的候选项。</summary>
    internal sealed class PipeNumberColumnOption
    {
        public int ColumnIndex { get; set; }
        public string ColumnLabel { get; set; }
        public string Header { get; set; }
        public string Samples { get; set; }
    }

    internal enum PipeNumberComparisonKind
    {
        ModelOnly = 0,
        TableOnly = 1,
        Both = 2
    }

    /// <summary>
    /// 一个管线号的对比结果。行按管线号唯一：模型里同名多条时在行内汇总，
    /// 表格里同号多行时也在行内说明；明细见导出。
    /// </summary>
    internal sealed class PipeNumberComparisonRow
    {
        public string Number { get; set; }
        public string Comparison { get; set; }
        public string ComparisonKey { get; set; }
        public string Source { get; set; }
        public string ReferenceName { get; set; }
        public string ModelName { get; set; }
        public string Depth { get; set; }
        public string ModelStatus { get; set; }
        public int ModelElementCount { get; set; }
        public int ModelRowCount { get; set; }
        public string TableSequence { get; set; }
        public string TableQuantity { get; set; }
        public string TablePid { get; set; }
        public string TableRemark { get; set; }
        public string TableOther { get; set; }
        public string Note { get; set; }
        public string ModelDetail { get; set; }
        public int TableRowCount { get; set; }

        internal PipeNumberComparisonKind Kind { get; set; }
        internal List<PipeNumberRow> ModelRows { get; set; }
        internal PipeNumberTableRow TableRow { get; set; }
    }

    internal sealed class PipeNumberComparisonResult
    {
        internal PipeNumberComparisonResult()
        {
            Rows = new List<PipeNumberComparisonRow>();
            Issues = new List<string>();
            ComparedAt = DateTime.Now;
        }

        internal List<PipeNumberComparisonRow> Rows { get; private set; }
        internal List<string> Issues { get; private set; }
        internal string TableFileName { get; set; }
        internal string TableFilePath { get; set; }
        internal DateTime ComparedAt { get; set; }
        internal int ModelUniqueNumberCount { get; set; }
        internal int TableUniqueNumberCount { get; set; }
        internal int BothCount { get; set; }
        internal int ModelOnlyCount { get; set; }
        internal int TableOnlyCount { get; set; }
        internal int ModelRowCount { get; set; }
        internal int UnnumberedModelRowCount { get; set; }
        internal int TableDataRowCount { get; set; }
        internal int TableNumberRowCount { get; set; }
        internal int TableDuplicateNumberCount { get; set; }
        internal int TableEmptyNumberRowCount { get; set; }
        internal PipeNumberTable Table { get; set; }
        internal PipeNumberQueryResult ModelResult { get; set; }
    }
}
