using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管线号台账解析（CSV）。支持带标题行的表格、GBK/UTF-8/UTF-16 文本、字段引号，
    /// 以及用"管线号 / 管线编号 / Line Number"等表头自动定位管线号列。
    /// </summary>
    internal static class PipeNumberTableParser
    {
        private static readonly string[] PipelineHeaderNames =
        {
            "管线号", "管线编号", "管道号", "管道编号", "管线号码",
            "LINENUMBER", "PIPENUMBER", "PIPENO"
        };

        private static readonly string[] PipelineHeaderContains =
        {
            "管线号", "管线编号", "管道号", "管道编号", "LINENUMBER", "PIPENUMBER"
        };

        internal static PipeNumberTable ParseCsv(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("管线表路径为空。", "path");

            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            string text = Decode(bytes);
            PipeNumberTable table = ParseText(text);
            table.FilePath = path;
            table.FileName = Path.GetFileName(path);
            return table;
        }

        internal static string Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                // 继续尝试中文编码。
            }

            try { return Encoding.GetEncoding("GB18030").GetString(bytes); }
            catch (Exception) { }
            try { return Encoding.GetEncoding(936).GetString(bytes); }
            catch (Exception) { }
            return Encoding.Default.GetString(bytes);
        }

        internal static PipeNumberTable ParseText(string text)
        {
            if (text == null) text = "";
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);

            var table = new PipeNumberTable();
            if (text.Trim().Length == 0)
            {
                table.Issues.Add("文件为空。");
                return table;
            }

            char delimiter = DetectDelimiter(text);
            table.Delimiter = delimiter;
            List<List<string>> rows = ParseRows(text, delimiter);

            int headerRow = -1;
            int numberColumn = -1;
            for (int row = 0; row < rows.Count; row++)
            {
                int column = FindHeaderColumn(rows[row], false);
                if (column >= 0)
                {
                    headerRow = row;
                    numberColumn = column;
                    break;
                }
            }
            if (headerRow < 0)
            {
                for (int row = 0; row < rows.Count; row++)
                {
                    if (CountNonEmpty(rows[row]) < 2) continue;
                    int column = FindHeaderColumn(rows[row], true);
                    if (column >= 0)
                    {
                        headerRow = row;
                        numberColumn = column;
                        break;
                    }
                }
            }
            if (headerRow < 0)
            {
                throw new InvalidOperationException(
                    "无法在管线表中找到“管线号”列。请确认表头包含：管线号、管线编号或 Line Number。");
            }

            table.HeaderRowIndex = headerRow;
            table.NumberColumnIndex = numberColumn;
            table.Headers.AddRange(rows[headerRow]);

            table.SequenceColumnIndex = FindColumn(table.Headers,
                new[] { "序号", "NO", "SN", "S/N" }, new string[0]);
            table.QuantityColumnIndex = FindColumn(table.Headers,
                new[] { "数量", "QTY", "QUANTITY" }, new[] { "数量" });
            table.PidColumnIndex = FindColumn(table.Headers,
                new[] { "所属P&ID图号", "P&ID图号", "PID图号", "图号" },
                new[] { "P&ID", "PID", "图号" });
            table.RemarkColumnIndex = FindColumn(table.Headers,
                new[] { "备注", "REMARK", "NOTE", "说明" }, new[] { "备注" });

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int dataIndex = 0;
            for (int row = headerRow + 1; row < rows.Count; row++)
            {
                List<string> cells = rows[row];
                if (AllEmpty(cells)) continue;
                dataIndex++;
                var record = new PipeNumberTableRow { DataIndex = dataIndex };
                for (int column = 0; column < cells.Count; column++)
                    record.Cells.Add(cells[column] ?? "");
                record.Number = numberColumn < record.Cells.Count
                    ? record.Cells[numberColumn].Trim()
                    : "";
                table.Rows.Add(record);

                if (record.Number.Length == 0)
                {
                    table.EmptyNumberRowCount++;
                    continue;
                }
                table.NumberRowCount++;
                string key = PipeNumberNumberKey.Of(record.Number);
                if (!seen.Add(key)) table.DuplicateNumberCount++;
            }

            int maxColumns = table.Headers.Count;
            foreach (PipeNumberTableRow row in table.Rows)
                if (row.Cells.Count > maxColumns) maxColumns = row.Cells.Count;
            while (table.Headers.Count < maxColumns)
            {
                table.Headers.Add("列" + (table.Headers.Count + 1)
                    .ToString(CultureInfo.InvariantCulture));
            }
            foreach (PipeNumberTableRow row in table.Rows)
                while (row.Cells.Count < maxColumns) row.Cells.Add("");
            table.UniqueNumberCount = seen.Count;

            if (table.Rows.Count == 0) table.Issues.Add("管线表没有数据行。");
            if (table.EmptyNumberRowCount > 0)
                table.Issues.Add("有 " + table.EmptyNumberRowCount.ToString(CultureInfo.InvariantCulture)
                    + " 行管线号为空，已跳过对比。");
            if (table.DuplicateNumberCount > 0)
                table.Issues.Add("表格中有 " + table.DuplicateNumberCount.ToString(CultureInfo.InvariantCulture)
                    + " 个重复管线号，按首次出现参与对比。");
            return table;
        }

        private static int FindHeaderColumn(List<string> cells, bool contains)
        {
            for (int column = 0; column < cells.Count; column++)
            {
                string normalized = NormalizeHeader(cells[column]);
                if (normalized.Length == 0) continue;
                if (!contains)
                {
                    for (int i = 0; i < PipelineHeaderNames.Length; i++)
                    {
                        if (string.Equals(normalized, PipelineHeaderNames[i],
                            StringComparison.Ordinal)) return column;
                    }
                }
                else
                {
                    for (int i = 0; i < PipelineHeaderContains.Length; i++)
                    {
                        if (normalized.IndexOf(PipelineHeaderContains[i],
                            StringComparison.Ordinal) >= 0) return column;
                    }
                }
            }
            return -1;
        }

        private static int FindColumn(List<string> headers, string[] exact, string[] contains)
        {
            var normalized = new List<string>();
            foreach (string header in headers) normalized.Add(NormalizeHeader(header));
            for (int column = 0; column < normalized.Count; column++)
            {
                for (int i = 0; i < exact.Length; i++)
                {
                    if (string.Equals(normalized[column], exact[i], StringComparison.Ordinal))
                        return column;
                }
            }
            for (int column = 0; column < normalized.Count; column++)
            {
                for (int i = 0; i < contains.Length; i++)
                {
                    if (contains[i].Length > 0
                        && normalized[column].IndexOf(contains[i], StringComparison.Ordinal) >= 0)
                        return column;
                }
            }
            return -1;
        }

        private static string NormalizeHeader(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var builder = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (char.IsWhiteSpace(c) || c == '_' || c == '-' || c == '.'
                    || c == '(' || c == ')' || c == '（' || c == '）') continue;
                builder.Append(char.ToUpperInvariant(c));
            }
            return builder.ToString();
        }

        private static char DetectDelimiter(string text)
        {
            int commas = 0, semicolons = 0, tabs = 0, lines = 0;
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < text.Length && text[i + 1] == '"') i++;
                    else inQuotes = !inQuotes;
                    continue;
                }
                if (inQuotes) continue;
                if (c == ',') commas++;
                else if (c == ';') semicolons++;
                else if (c == '\t') tabs++;
                else if (c == '\n')
                {
                    lines++;
                    if (lines >= 10) break;
                }
            }
            if (tabs > commas && tabs > semicolons) return '\t';
            if (semicolons > commas && semicolons >= tabs) return ';';
            return ',';
        }

        private static List<List<string>> ParseRows(string text, char delimiter)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i += 2;
                            continue;
                        }
                        inQuotes = false;
                        i++;
                        continue;
                    }
                    field.Append(c);
                    i++;
                    continue;
                }

                if (c == '"' && IsWhitespaceOnly(field))
                {
                    field.Length = 0;
                    inQuotes = true;
                    i++;
                    continue;
                }
                if (c == delimiter)
                {
                    row.Add(field.ToString().Trim());
                    field.Length = 0;
                    i++;
                    continue;
                }
                if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString().Trim());
                    field.Length = 0;
                    if (!AllEmpty(row)) rows.Add(row);
                    row = new List<string>();
                    i++;
                    continue;
                }
                field.Append(c);
                i++;
            }
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString().Trim());
                if (!AllEmpty(row)) rows.Add(row);
            }
            return rows;
        }

        private static bool AllEmpty(List<string> row)
        {
            if (row == null) return true;
            foreach (string cell in row)
                if (!string.IsNullOrWhiteSpace(cell)) return false;
            return true;
        }

        private static bool IsWhitespaceOnly(StringBuilder builder)
        {
            for (int i = 0; i < builder.Length; i++)
                if (!char.IsWhiteSpace(builder[i])) return false;
            return true;
        }

        private static int CountNonEmpty(List<string> row)
        {
            int count = 0;
            if (row == null) return 0;
            foreach (string cell in row)
                if (!string.IsNullOrWhiteSpace(cell)) count++;
            return count;
        }
    }
}
