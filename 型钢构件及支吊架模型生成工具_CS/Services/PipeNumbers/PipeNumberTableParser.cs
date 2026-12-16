using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管线号台账解析。支持 CSV/TXT 与 Excel（.xlsx/.xlsm），自动识别文本编码、
    /// 标题行、管线号列（表头名称或样值特征）；找不到时交给界面人工指定列。
    /// </summary>
    internal static class PipeNumberTableParser
    {
        private static readonly string[] PipelineHeaderNames =
        {
            "管线号", "管线编号", "管道号", "管道编号", "管线号码",
            "LINENUMBER", "LINENO", "LINEIDENTIFICATION", "PIPENUMBER", "PIPENO"
        };

        private static readonly string[] PipelineHeaderContains =
        {
            "管线号", "管线编号", "管道号", "管道编号", "LINENUMBER", "PIPENUMBER"
        };

        private static readonly XNamespace MainNs =
            "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace OfficeRelNs =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRelNs =
            "http://schemas.openxmlformats.org/package/2006/relationships";

        internal static PipeNumberTable ParseFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("管线表路径为空。", "path");
            string extension = Path.GetExtension(path);
            extension = string.IsNullOrEmpty(extension) ? "" : extension.ToLowerInvariant();
            if (extension == ".xlsx" || extension == ".xlsm")
            {
                try
                {
                    return ParseXlsx(path);
                }
                catch (InvalidOperationException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("无法读取 Excel 文件：" + ex.Message, ex);
                }
            }
            if (extension == ".xls")
            {
                throw new InvalidOperationException(
                    "暂不支持旧版 .xls 格式，请在 Excel 中另存为 .xlsx 或 CSV 后再导入。");
            }
            return ParseCsv(path);
        }

        internal static PipeNumberTable ParseCsv(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("管线表路径为空。", "path");
            string text = Decode(ReadSharedBytes(path));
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
            if (text.Trim().Length == 0)
            {
                var empty = new PipeNumberTable();
                empty.Issues.Add("文件为空。");
                return empty;
            }

            char delimiter = DetectDelimiter(text);
            var table = BuildTable(ParseRows(text, delimiter), delimiter, null);
            return table;
        }

        internal static PipeNumberTable ParseXlsx(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("管线表路径为空。", "path");

            byte[] bytes = ReadSharedBytes(path);
            var tables = new List<PipeNumberTable>();
            using (var memory = new MemoryStream(bytes))
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Read, false))
            {
                List<string> sharedStrings = ReadSharedStrings(zip);
                foreach (SheetEntry sheet in ReadSheetEntries(zip))
                {
                    List<List<string>> rows = ReadSheetRows(zip, sheet.EntryPath, sharedStrings, out var numbers);
                    if (rows.Count == 0) continue;
                    PipeTableHeaders.Flatten(rows, numbers);
                    var parsed = BuildTable(rows, '\t', sheet.Name);
                    int first = parsed.HeaderRowIndex + 1;
                    if (first < numbers.Count) parsed.FirstDataRow = numbers[first];
                    tables.Add(parsed);
                }
            }

            if (tables.Count == 0)
            {
                var empty = new PipeNumberTable
                {
                    FilePath = path,
                    FileName = Path.GetFileName(path)
                };
                empty.Issues.Add("Excel 文件中没有可读取的工作表数据。");
                return empty;
            }

            PipeNumberTable best = null;
            int bestScore = -1;
            foreach (PipeNumberTable table in tables)
            {
                table.FilePath = path;
                table.FileName = Path.GetFileName(path);
                int score = table.NeedsColumnSelection
                    ? PreviewScore(table)
                    : 1000000 + table.NumberRowCount * 100 + table.Rows.Count;
                if (score > bestScore)
                {
                    best = table;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>人工指定管线号列，随后重算空号/重复/问题。</summary>
        internal static void ApplyNumberColumn(PipeNumberTable table, int column)
        {
            if (table == null) throw new ArgumentNullException("table");
            if (column < 0 || column >= table.ColumnCount)
                throw new ArgumentOutOfRangeException("column");
            table.NumberColumnIndex = column;
            table.NeedsColumnSelection = false;
            table.NumberColumnManual = true;
            RebuildNumberStats(table);
        }

        internal static PipeNumberTable BuildTable(List<List<string>> sourceRows,
            char delimiter, string sheetName)
        {
            var rows = new List<List<string>>();
            if (sourceRows != null)
            {
                foreach (List<string> source in sourceRows)
                {
                    if (source == null) continue;
                    var row = new List<string>();
                    bool any = false;
                    foreach (string cell in source)
                    {
                        string value = (cell ?? "").Trim();
                        row.Add(value);
                        if (value.Length > 0) any = true;
                    }
                    if (any) rows.Add(row);
                }
            }

            var table = new PipeNumberTable { Delimiter = delimiter, SheetName = sheetName };
            if (rows.Count == 0)
            {
                table.Issues.Add("表格为空或没有可用的列。");
                return table;
            }

            int headerRow = -1;
            int numberColumn = -1;
            for (int row = 0; row < rows.Count; row++)
            {
                if (CountNonEmpty(rows[row]) < 2) continue;
                int column = FindHeaderColumn(rows[row], false);
                if (column >= 0) { headerRow = row; numberColumn = column; break; }
            }
            if (headerRow < 0)
            {
                for (int row = 0; row < rows.Count; row++)
                {
                    int column = FindHeaderColumn(rows[row], false);
                    if (column >= 0) { headerRow = row; numberColumn = column; break; }
                }
            }
            if (headerRow < 0)
            {
                for (int row = 0; row < rows.Count; row++)
                {
                    if (CountNonEmpty(rows[row]) < 2) continue;
                    int column = FindHeaderColumn(rows[row], true);
                    if (column >= 0) { headerRow = row; numberColumn = column; break; }
                }
            }
            if (headerRow < 0)
            {
                int candidate = FindFallbackHeaderCandidate(rows);
                int afterCandidate = DetectPipelineColumn(rows, candidate + 1);
                int includingCandidate = DetectPipelineColumn(rows, candidate);
                if (afterCandidate >= 0)
                {
                    string candidateValue = CellAt(rows[candidate], afterCandidate);
                    if (!IsPipelineLike(candidateValue))
                    {
                        headerRow = candidate;
                        numberColumn = afterCandidate;
                    }
                    else
                    {
                        headerRow = -1;
                        numberColumn = includingCandidate >= 0 ? includingCandidate : afterCandidate;
                    }
                }
                else if (includingCandidate >= 0)
                {
                    headerRow = -1;
                    numberColumn = includingCandidate;
                }
                else
                {
                    headerRow = candidate;
                    numberColumn = -1;
                }
            }

            var dataRows = new List<List<string>>();
            if (headerRow >= 0)
            {
                table.HeaderRowIndex = headerRow;
                table.Headers.AddRange(rows[headerRow]);
                for (int row = headerRow + 1; row < rows.Count; row++)
                    dataRows.Add(rows[row]);
            }
            else
            {
                table.HeaderRowIndex = -1;
                dataRows.AddRange(rows);
            }

            int maxColumns = table.Headers.Count;
            foreach (List<string> row in dataRows)
                if (row.Count > maxColumns) maxColumns = row.Count;

            while (table.Headers.Count < maxColumns)
                table.Headers.Add("列" + (table.Headers.Count + 1).ToString(CultureInfo.InvariantCulture));

            int dataIndex = 0;
            foreach (List<string> row in dataRows)
            {
                dataIndex++;
                var record = new PipeNumberTableRow { DataIndex = dataIndex };
                for (int column = 0; column < row.Count; column++)
                    record.Cells.Add(row[column]);
                while (record.Cells.Count < maxColumns) record.Cells.Add("");
                table.Rows.Add(record);
            }

            table.NumberColumnIndex = numberColumn;
            table.NeedsColumnSelection = numberColumn < 0;
            if (headerRow >= 0)
            {
                table.SequenceColumnIndex = FindColumn(table.Headers,
                    new[] { "序号", "NO", "SN", "S/N" }, new string[0]);
                table.QuantityColumnIndex = FindColumn(table.Headers,
                    new[] { "数量", "QTY", "QUANTITY" }, new[] { "数量" });
                table.PidColumnIndex = FindColumn(table.Headers,
                    new[] { "所属P&ID图号", "P&ID图号", "PID图号", "图号" },
                    new[] { "P&ID", "PID", "图号" });
                table.RemarkColumnIndex = FindColumn(table.Headers,
                    new[] { "备注", "REMARK", "NOTE", "说明" }, new[] { "备注" });
            }

            RebuildNumberStats(table);
            return table;
        }

        private static void RebuildNumberStats(PipeNumberTable table)
        {
            table.NumberRowCount = 0;
            table.UniqueNumberCount = 0;
            table.DuplicateNumberCount = 0;
            table.EmptyNumberRowCount = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (table.NumberColumnIndex >= 0 && table.NumberColumnIndex < table.ColumnCount)
            {
                foreach (PipeNumberTableRow row in table.Rows)
                {
                    string number = table.Cell(row, table.NumberColumnIndex).Trim();
                    row.Number = number;
                    if (number.Length == 0)
                    {
                        table.EmptyNumberRowCount++;
                        continue;
                    }
                    table.NumberRowCount++;
                    if (!seen.Add(PipeNumberNumberKey.Of(number)))
                        table.DuplicateNumberCount++;
                }
            }
            else
            {
                foreach (PipeNumberTableRow row in table.Rows) row.Number = "";
            }
            table.UniqueNumberCount = seen.Count;

            table.Issues.Clear();
            if (table.ColumnCount == 0)
            {
                table.Issues.Add("表格为空或没有可用的列。");
                return;
            }
            if (table.NeedsColumnSelection)
            {
                table.Issues.Add("未能自动识别管线号列，请手动指定。");
                return;
            }
            if (table.Rows.Count == 0) table.Issues.Add("管线表没有数据行。");
            if (table.EmptyNumberRowCount > 0)
                table.Issues.Add("有 " + table.EmptyNumberRowCount.ToString(CultureInfo.InvariantCulture)
                    + " 行管线号为空，已跳过对比。");
            if (table.DuplicateNumberCount > 0)
                table.Issues.Add("表格中有 " + table.DuplicateNumberCount.ToString(CultureInfo.InvariantCulture)
                    + " 个重复管线号，按首次出现参与对比。");
        }

        private static byte[] ReadSharedBytes(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private static int PreviewScore(PipeNumberTable table)
        {
            int count = 0;
            foreach (string header in table.Headers)
                if (!string.IsNullOrWhiteSpace(header)) count++;
            foreach (PipeNumberTableRow row in table.Rows)
                foreach (string cell in row.Cells)
                    if (!string.IsNullOrWhiteSpace(cell)) count++;
            return count;
        }

        private static int FindFallbackHeaderCandidate(List<List<string>> rows)
        {
            for (int row = 0; row < rows.Count; row++)
                if (CountNonEmpty(rows[row]) >= 2) return row;
            for (int row = 0; row + 1 < rows.Count; row++)
                if (RowHasPipelineLike(rows[row + 1])) return row;
            for (int row = 0; row < rows.Count; row++)
                if (!AllEmpty(rows[row])) return row;
            return -1;
        }

        private static bool RowHasPipelineLike(List<string> row)
        {
            if (row == null) return false;
            foreach (string cell in row)
                if (IsPipelineLike((cell ?? "").Trim())) return true;
            return false;
        }

        private static int DetectPipelineColumn(List<List<string>> rows, int startRow)
        {
            if (startRow < 0) startRow = 0;
            if (startRow >= rows.Count) return -1;
            int maxColumns = 0;
            for (int row = startRow; row < rows.Count; row++)
                if (rows[row].Count > maxColumns) maxColumns = rows[row].Count;

            int bestColumn = -1;
            int bestHits = 0;
            double bestRatio = 0;
            for (int column = 0; column < maxColumns; column++)
            {
                int nonEmpty = 0;
                int hits = 0;
                for (int row = startRow; row < rows.Count; row++)
                {
                    string value = CellAt(rows[row], column);
                    if (value.Length == 0) continue;
                    nonEmpty++;
                    if (IsPipelineLike(value)) hits++;
                }
                if (hits == 0) continue;
                double ratio = nonEmpty > 0 ? (double)hits / nonEmpty : 0;
                bool confident = nonEmpty >= 2
                    ? hits >= 2 && ratio >= 0.6
                    : hits == 1;
                if (!confident) continue;
                if (hits > bestHits || (hits == bestHits && ratio > bestRatio))
                {
                    bestColumn = column;
                    bestHits = hits;
                    bestRatio = ratio;
                }
            }
            return bestColumn;
        }

        private static bool IsPipelineLike(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string text = value.Trim();
            if (text.Length < 5 || text.Length > 80) return false;
            string lower = text.ToLowerInvariant();
            if (lower.EndsWith(".dgn", StringComparison.Ordinal)
                || lower.EndsWith(".dwg", StringComparison.Ordinal)
                || lower.EndsWith(".xlsx", StringComparison.Ordinal)
                || lower.EndsWith(".csv", StringComparison.Ordinal)
                || lower.EndsWith(".pdf", StringComparison.Ordinal)) return false;

            bool hasLetter = false;
            bool hasDigit = false;
            bool hasSeparator = false;
            foreach (char c in text)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) hasLetter = true;
                else if (c >= '0' && c <= '9') hasDigit = true;
                else if (c == '-' || c == '_' || c == '/' || c == '.') hasSeparator = true;
                else return false;
            }
            return hasLetter && hasDigit && hasSeparator;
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

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var result = new List<string>();
            XDocument document = LoadXml(zip, "xl/sharedStrings.xml");
            if (document == null) return result;
            foreach (XElement item in document.Descendants(MainNs + "si"))
            {
                var builder = new StringBuilder();
                foreach (XElement text in item.Descendants(MainNs + "t"))
                    builder.Append(text.Value);
                result.Add(builder.ToString());
            }
            return result;
        }

        private static List<SheetEntry> ReadSheetEntries(ZipArchive zip)
        {
            var entries = new List<SheetEntry>();
            XDocument workbook = LoadXml(zip, "xl/workbook.xml");
            if (workbook == null) return entries;
            XDocument relationships = LoadXml(zip, "xl/_rels/workbook.xml.rels");
            var targets = new Dictionary<string, string>(StringComparer.Ordinal);
            if (relationships != null)
            {
                foreach (XElement relationship in relationships.Descendants(PackageRelNs + "Relationship"))
                {
                    string id = (string)relationship.Attribute("Id");
                    string target = (string)relationship.Attribute("Target");
                    if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                        targets[id] = target;
                }
            }

            foreach (XElement sheet in workbook.Descendants(MainNs + "sheet"))
            {
                string id = (string)sheet.Attribute(OfficeRelNs + "id");
                string target;
                if (string.IsNullOrEmpty(id) || !targets.TryGetValue(id, out target)) continue;
                entries.Add(new SheetEntry
                {
                    Name = (string)sheet.Attribute("name") ?? "",
                    EntryPath = ResolveZipEntryPath("xl", target)
                });
            }
            return entries;
        }

        private static List<List<string>> ReadSheetRows(ZipArchive zip, string entryPath,
            List<string> sharedStrings, out List<int> numbers)
        {
            numbers = new List<int>();
            var rows = new List<List<string>>();
            XDocument sheet = LoadXml(zip, entryPath);
            if (sheet == null) return rows;
            var groups = new Dictionary<int, List<(int Left, int Right)>>();
            foreach (var merge in sheet.Descendants(MainNs + "mergeCell"))
            {
                string[] span = ((string)merge.Attribute("ref") ?? "").Split(':');
                if (span.Length != 2) continue;
                int left = GetColumnIndex(span[0]), right = GetColumnIndex(span[1]);
                if (left < 0 || right <= left || right >= 16384 ||
                    !int.TryParse(System.Text.RegularExpressions.Regex.Replace(span[0], "^[A-Za-z]+", ""), out int row)) continue;
                if (!groups.TryGetValue(row, out var spans)) groups[row] = spans = new List<(int Left, int Right)>();
                spans.Add((left, right));
            }
            int physical = 0;
            foreach (XElement rowElement in sheet.Descendants(MainNs + "row"))
            {
                physical = (int?)rowElement.Attribute("r") ?? physical + 1;
                var cells = new List<string>();
                int nextColumn = 0;
                foreach (XElement cell in rowElement.Elements(MainNs + "c"))
                {
                    int column = GetColumnIndex((string)cell.Attribute("r"));
                    if (column < 0) column = nextColumn;
                    while (cells.Count < column) cells.Add("");
                    string value = ReadCellValue(cell, sharedStrings);
                    if (cells.Count == column) cells.Add(value);
                    else cells[column] = value;
                    nextColumn = column + 1;
                }
                if (AllEmpty(cells)) continue;
                if (rows.Count < 60 && groups.TryGetValue(physical, out var ranges) && PipeTableHeaders.NumberColumn(cells) >= 0)
                {
                    foreach (var span in ranges)
                    {
                        string label = CellAt(cells, span.Left);
                        if (PipeTableHeaders.Quantity(label) == null) continue;
                        while (cells.Count <= span.Right) cells.Add("");
                        for (int c = span.Left + 1; c <= span.Right; c++)
                            if (string.IsNullOrWhiteSpace(cells[c])) cells[c] = label;
                    }
                }
                numbers.Add(physical);
                rows.Add(cells);
            }
            return rows;
        }

        private static string ReadCellValue(XElement cell, List<string> sharedStrings)
        {
            string type = (string)cell.Attribute("t") ?? "";
            if (type == "s")
            {
                XElement value = cell.Element(MainNs + "v");
                int index;
                if (value != null && int.TryParse(value.Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out index)
                    && index >= 0 && index < sharedStrings.Count)
                    return sharedStrings[index] ?? "";
                return "";
            }
            if (type == "inlineStr")
            {
                XElement inline = cell.Element(MainNs + "is");
                if (inline == null) return "";
                var builder = new StringBuilder();
                foreach (XElement text in inline.Descendants(MainNs + "t"))
                    builder.Append(text.Value);
                return builder.ToString();
            }
            XElement valueElement = cell.Element(MainNs + "v");
            return valueElement != null ? (valueElement.Value ?? "") : "";
        }

        private static int GetColumnIndex(string reference)
        {
            if (string.IsNullOrEmpty(reference)) return -1;
            int index = 0;
            bool any = false;
            foreach (char c in reference)
            {
                if (c >= 'A' && c <= 'Z')
                {
                    index = index * 26 + (c - 'A' + 1);
                    any = true;
                }
                else if (c >= 'a' && c <= 'z')
                {
                    index = index * 26 + (c - 'a' + 1);
                    any = true;
                }
                else break;
            }
            return any ? index - 1 : -1;
        }

        private static XDocument LoadXml(ZipArchive zip, string entryName)
        {
            ZipArchiveEntry entry = zip.GetEntry(entryName);
            if (entry == null) return null;
            using (Stream stream = entry.Open())
                return XDocument.Load(stream);
        }

        private static string ResolveZipEntryPath(string baseDirectory, string target)
        {
            string path = (target ?? "").Replace('\\', '/');
            string combined = path.StartsWith("/", StringComparison.Ordinal)
                ? path.TrimStart('/')
                : (baseDirectory ?? "").TrimEnd('/') + "/" + path;
            var parts = new List<string>();
            foreach (string part in combined.Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..")
                {
                    if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(part);
            }
            return string.Join("/", parts.ToArray());
        }

        private static string CellAt(List<string> row, int column)
        {
            if (row == null || column < 0 || column >= row.Count) return "";
            return (row[column] ?? "").Trim();
        }

        private static bool AllEmpty(List<string> row)
        {
            if (row == null) return true;
            foreach (string cell in row)
                if (!string.IsNullOrWhiteSpace(cell)) return false;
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

        private static bool IsWhitespaceOnly(StringBuilder builder)
        {
            for (int i = 0; i < builder.Length; i++)
                if (!char.IsWhiteSpace(builder[i])) return false;
            return true;
        }

        private sealed class SheetEntry
        {
            internal string Name { get; set; }
            internal string EntryPath { get; set; }
        }
    }
}
