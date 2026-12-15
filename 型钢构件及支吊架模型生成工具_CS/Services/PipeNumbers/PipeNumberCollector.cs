using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 把扫描到的来源树聚合成“来源 + 管道号”清单。
    /// <para>
    /// 纯逻辑：不引用任何 Bentley 类型，可直接被 Development/PipeNumbersCheck 离线运行。
    /// 规则：同号跨来源分行、不合并；元素只在（文件+模型，ElementId/EC 实例 ID）层去重；
    /// 参考附件最多展开 <see cref="MaxReferenceDepth"/> 层；用来源身份做 visited 防环。
    /// </para>
    /// </summary>
    internal sealed class PipeNumberCollector
    {
        /// <summary>参考附件最大递归层数：直接附件为第 1 层，最多到第 3 层。</summary>
        internal const int MaxReferenceDepth = 3;

        internal PipeNumberQueryResult Build(IEnumerable<PipeNumberSource> roots)
        {
            return Build(roots, MaxReferenceDepth);
        }

        /// <summary>
        /// 按指定参考层数上限构建。官方管线管理器模式传入 <see cref="int.MaxValue"/>，
        /// 因为它的 EC 连接本身已经按 OPM 的参考范围取回了全部来源。
        /// </summary>
        internal PipeNumberQueryResult Build(IEnumerable<PipeNumberSource> roots, int maxReferenceDepth)
        {
            var result = new PipeNumberQueryResult { ReadAt = DateTime.Now };
            if (roots == null) return result;

            var visitedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visitedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenElements = new HashSet<string>(StringComparer.Ordinal);
            var rows = new Dictionary<string, RowAccumulator>(StringComparer.Ordinal);

            foreach (PipeNumberSource root in roots)
            {
                if (root == null) continue;
                Walk(root, visitedSources, visitedFiles, seenElements, rows, result, maxReferenceDepth);
            }

            foreach (RowAccumulator accumulator in rows.Values)
                result.Rows.Add(accumulator.ToRow());

            result.Rows.Sort(CompareRows);
            result.ActiveRowCount = result.Rows.Count(
                row => row.SourceKind == PipeNumberSourceKind.Active);
            result.ReferencedRowCount = result.Rows.Count(
                row => row.SourceKind == PipeNumberSourceKind.Referenced);
            return result;
        }

        private static void Walk(PipeNumberSource source, HashSet<string> visitedSources,
            HashSet<string> visitedFiles, HashSet<string> seenElements,
            Dictionary<string, RowAccumulator> rows, PipeNumberQueryResult result,
            int maxReferenceDepth)
        {
            if (source == null) return;
            if (source.Depth > maxReferenceDepth) return;

            string identity = !string.IsNullOrEmpty(source.Identity)
                ? source.Identity
                : PipeNumberIdentity.ForSource(source.FileIdentity, source.FileName, source.ModelName);
            if (string.IsNullOrEmpty(identity)) identity = "source";

            if (!visitedSources.Add(identity)) return;

            if (source.Kind == PipeNumberSourceKind.Active && string.IsNullOrEmpty(result.ActiveFileName))
                result.ActiveFileName = source.FileName;

            if (source.IsMissing || !string.IsNullOrWhiteSpace(source.Issue))
            {
                result.Issues.Add(new PipeNumberIssue
                {
                    Message = string.IsNullOrWhiteSpace(source.Issue)
                        ? "来源不可用。"
                        : source.Issue,
                    ReferenceName = source.FileName,
                    ModelName = source.ModelName,
                    Depth = source.Depth,
                    SourceKind = source.Kind
                });
                // 缺失的参考文件没有模型可读；其他读取问题仍继续收集已得到的元素与下级附件。
                if (source.IsMissing) return;
            }

            if (source.Kind == PipeNumberSourceKind.Referenced && source.CountReferenceFile)
            {
                string fileId = !string.IsNullOrEmpty(source.FileIdentity)
                    ? source.FileIdentity
                    : (!string.IsNullOrEmpty(source.FileName) ? source.FileName : identity);
                if (visitedFiles.Add(fileId))
                    result.ReferenceFiles.Add(fileId);
            }

            if (source.Elements != null)
            {
                foreach (PipeNumberElement element in source.Elements)
                {
                    if (element == null) continue;

                    string itemKey = !string.IsNullOrEmpty(element.ItemKey)
                        ? element.ItemKey
                        : element.ElementId.ToString(CultureInfo.InvariantCulture);
                    string elementKey = identity + "\u0001" + itemKey;
                    if (!seenElements.Add(elementKey))
                    {
                        result.DuplicateElementCount++;
                        continue;
                    }

                    int weight = element.Count >= 0 ? element.Count : 1;
                    if (source.Kind == PipeNumberSourceKind.Active)
                        result.ActiveElementCount += weight;
                    else
                        result.ReferencedElementCount += weight;

                    string number = (element.Number ?? "").Trim();
                    bool unnumbered = number.Length == 0;
                    if (unnumbered) result.UnnumberedElementCount++;

                    string displayNumber = unnumbered ? PipeNumberText.Unnumbered : number;
                    string rowKey = identity + "\u0001" + (unnumbered ? "\u0000" : "N" + number);

                    RowAccumulator row;
                    if (!rows.TryGetValue(rowKey, out row))
                    {
                        row = new RowAccumulator
                        {
                            Number = displayNumber,
                            SourceIdentity = identity,
                            Source = source.Kind == PipeNumberSourceKind.Active
                                ? PipeNumberText.ActiveSource
                                : PipeNumberText.ReferencedSource,
                            SourceKind = source.Kind,
                            ReferenceName = source.Kind == PipeNumberSourceKind.Active
                                ? ""
                                : (source.FileName ?? ""),
                            ModelName = source.ModelName ?? "",
                            Depth = source.Depth,
                            IsUnnumbered = unnumbered
                        };
                        rows.Add(rowKey, row);
                    }
                    row.Add(element);
                }
            }

            if (source.Children != null)
            {
                foreach (PipeNumberSource child in source.Children)
                    Walk(child, visitedSources, visitedFiles, seenElements, rows, result, maxReferenceDepth);
            }
        }

        /// <summary>号（未编号最后）→ 来源（活动模型在前）→ 参考文件 → 模型 → 深度。</summary>
        private static int CompareRows(PipeNumberRow left, PipeNumberRow right)
        {
            int compare = left.IsUnnumbered.CompareTo(right.IsUnnumbered);
            if (compare != 0) return compare;

            compare = StringComparer.OrdinalIgnoreCase.Compare(left.Number ?? "", right.Number ?? "");
            if (compare != 0) return compare;

            compare = ((int)left.SourceKind).CompareTo((int)right.SourceKind);
            if (compare != 0) return compare;

            compare = StringComparer.OrdinalIgnoreCase.Compare(
                left.ReferenceName ?? "", right.ReferenceName ?? "");
            if (compare != 0) return compare;

            compare = StringComparer.OrdinalIgnoreCase.Compare(
                left.ModelName ?? "", right.ModelName ?? "");
            if (compare != 0) return compare;

            compare = left.Depth.CompareTo(right.Depth);
            if (compare != 0) return compare;

            return StringComparer.OrdinalIgnoreCase.Compare(
                left.SourceIdentity ?? "", right.SourceIdentity ?? "");
        }

        private sealed class RowAccumulator
        {
            internal string Number;
            internal string Source;
            internal PipeNumberSourceKind SourceKind;
            internal string ReferenceName;
            internal string ModelName;
            internal int Depth;
            internal string SourceIdentity;
            internal bool IsUnnumbered;
            internal int ElementCount;
            internal bool AnyReadOnly;
            internal bool AnyLocked;
            internal readonly HashSet<string> Warnings = new HashSet<string>(StringComparer.Ordinal);
            internal readonly HashSet<string> Notes = new HashSet<string>(StringComparer.Ordinal);

            internal void Add(PipeNumberElement element)
            {
                ElementCount += element.Count >= 0 ? element.Count : 1;
                if (element.IsReadOnly) AnyReadOnly = true;
                if (element.IsLocked) AnyLocked = true;
                string warning = (element.ReadWarning ?? "").Trim();
                if (warning.Length > 0) Warnings.Add(warning);
                string note = (element.StatusNote ?? "").Trim();
                if (note.Length > 0) Notes.Add(note);
            }

            internal PipeNumberRow ToRow()
            {
                return new PipeNumberRow
                {
                    Number = Number,
                    Source = Source,
                    SourceKind = SourceKind,
                    ReferenceName = ReferenceName,
                    ModelName = ModelName,
                    Depth = Depth,
                    Status = BuildStatus(),
                    ElementCount = ElementCount,
                    IsUnnumbered = IsUnnumbered,
                    SourceIdentity = SourceIdentity
                };
            }

            private string BuildStatus()
            {
                var parts = new List<string>();
                if (IsUnnumbered) parts.Add(PipeNumberText.MissingNumber);
                if (AnyReadOnly) parts.Add(PipeNumberText.ReadOnly);
                if (AnyLocked) parts.Add(PipeNumberText.Locked);
                if (Notes.Count > 0)
                    parts.AddRange(Notes.OrderBy(note => note, StringComparer.Ordinal));
                if (Warnings.Count > 0)
                {
                    var ordered = Warnings.OrderBy(warning => warning, StringComparer.Ordinal).ToList();
                    int shown = Math.Min(3, ordered.Count);
                    string joined = string.Join("；", ordered.Take(shown).ToArray());
                    if (ordered.Count > shown)
                        joined += string.Format(CultureInfo.InvariantCulture,
                            " 等 {0} 条", ordered.Count);
                    parts.Add(ordered.Count == 1
                        ? PipeNumberText.ReadWarningPrefix + joined
                        : string.Format(CultureInfo.InvariantCulture,
                            "读取告警 {0} 条：{1}", ordered.Count, joined));
                }
                if (parts.Count == 0) parts.Add(PipeNumberText.NormalStatus);
                return string.Join("；", parts.ToArray());
            }
        }
    }
}
