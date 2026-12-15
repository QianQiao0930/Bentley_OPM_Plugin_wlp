using System;
using System.Collections.Generic;
using System.Globalization;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>管道号来自活动模型还是 DGN 参考附件。</summary>
    internal enum PipeNumberSourceKind
    {
        Active = 0,
        Referenced = 1
    }

    /// <summary>管道号清单的固定文案（Domain 与 UI 共用，避免各处各写一份）。</summary>
    internal static class PipeNumberText
    {
        internal const string ActiveSource = "活动模型";
        internal const string ReferencedSource = "参考文件";
        internal const string Unnumbered = "（未编号）";
        internal const string NormalStatus = "正常";
        internal const string MissingNumber = "缺少 Line Number";
        internal const string ReadOnly = "只读";
        internal const string Locked = "锁定";
        internal const string ReadWarningPrefix = "读取告警：";
    }

    /// <summary>管道号清单里的一根管道构件（纯数据）。</summary>
    internal sealed class PipeNumberElement
    {
        internal ulong ElementId { get; set; }
        /// <summary>EC 实例 ID；官方管线对象用它做唯一键，ElementId 对这类对象不适用。</summary>
        internal string ItemKey { get; set; }
        internal string Number { get; set; }
        internal string ClassName { get; set; }
        internal string InstanceId { get; set; }
        /// <summary>该行计入的构件数量。普通管道元件为 1；逻辑管线为其关系的构件数。</summary>
        internal int Count { get; set; } = 1;
        internal string ReadWarning { get; set; }
        internal string StatusNote { get; set; }
        internal bool IsReadOnly { get; set; }
        internal bool IsLocked { get; set; }
    }

    /// <summary>
    /// 扫描树中的一个来源：活动模型，或某个参考文件中的一个模型。
    /// <para>
    /// <see cref="Identity"/> 是“文件 + 模型”的身份，用于 visited 防环与去重；
    /// <see cref="FileIdentity"/> 是文件身份，用于统计“引用文件”数量。
    /// </para>
    /// </summary>
    internal sealed class PipeNumberSource
    {
        internal string Identity { get; set; }
        internal string FileIdentity { get; set; }
        internal string FileName { get; set; }
        internal string ModelName { get; set; }
        internal PipeNumberSourceKind Kind { get; set; }
        internal int Depth { get; set; }
        internal string Issue { get; set; }
        internal bool IsMissing { get; set; }
        /// <summary>是否把该来源的文件计入“引用文件”统计（被引用但位于活动文件的对象不计）。</summary>
        internal bool CountReferenceFile { get; set; } = true;
        internal List<PipeNumberElement> Elements { get; private set; }
        internal List<PipeNumberSource> Children { get; private set; }

        internal PipeNumberSource()
        {
            Elements = new List<PipeNumberElement>();
            Children = new List<PipeNumberSource>();
        }
    }

    /// <summary>
    /// 清单的一行：同一来源（活动模型 / 同一个参考文件和模型）内同一管道号聚合成一行。
    /// 同号跨来源不合并。属性为 public 供 WPF DataGrid 绑定（类型本身仍为 internal）。
    /// </summary>
    internal sealed class PipeNumberRow
    {
        public string Number { get; set; }
        public string Source { get; set; }
        public string ReferenceName { get; set; }
        public string ModelName { get; set; }
        public int Depth { get; set; }
        public string Status { get; set; }
        public int ElementCount { get; set; }

        /// <summary>参考文件列：活动模型没有参考文件，显示占位符。</summary>
        public string ReferenceDisplay
        {
            get { return string.IsNullOrEmpty(ReferenceName) ? "—" : ReferenceName; }
        }

        internal PipeNumberSourceKind SourceKind { get; set; }
        internal bool IsUnnumbered { get; set; }
        internal string SourceIdentity { get; set; }
    }

    /// <summary>扫描/读取过程中的一个问题（缺失参考文件、模型打不开、EC 读取失败等）。</summary>
    internal sealed class PipeNumberIssue
    {
        internal string Message { get; set; }
        internal string ReferenceName { get; set; }
        internal string ModelName { get; set; }
        internal int Depth { get; set; }
        internal PipeNumberSourceKind SourceKind { get; set; }
    }

    /// <summary>一次管道号扫描的结果。</summary>
    internal sealed class PipeNumberQueryResult
    {
        internal PipeNumberQueryResult()
        {
            Rows = new List<PipeNumberRow>();
            Issues = new List<PipeNumberIssue>();
            ReferenceFiles = new List<string>();
        }

        internal List<PipeNumberRow> Rows { get; private set; }
        internal List<PipeNumberIssue> Issues { get; private set; }

        /// <summary>成功扫描过的参考文件身份（按文件去重）。</summary>
        internal List<string> ReferenceFiles { get; private set; }

        internal string ActiveFileName { get; set; }
        internal DateTime ReadAt { get; set; }
        internal int ActiveRowCount { get; set; }
        internal int ReferencedRowCount { get; set; }
        internal int ActiveElementCount { get; set; }
        internal int ReferencedElementCount { get; set; }
        internal int UnnumberedElementCount { get; set; }
        internal int DuplicateElementCount { get; set; }

        internal int ReferenceFileCount { get { return ReferenceFiles.Count; } }
        internal int TotalRowCount { get { return Rows.Count; } }
        internal int TotalElementCount { get { return ActiveElementCount + ReferencedElementCount; } }
    }

    /// <summary>来源身份的规范拼法（文件 + 模型），扫描器与纯收集器共用。</summary>
    internal static class PipeNumberIdentity
    {
        internal static string ForSource(string fileIdentity, string fileName, string modelName)
        {
            string file = !string.IsNullOrEmpty(fileIdentity) ? fileIdentity : (fileName ?? "");
            return file + "\u0001" + (modelName ?? "");
        }

        internal static string ForElement(string sourceIdentity, ulong elementId)
        {
            return (sourceIdentity ?? "") + "\u0001"
                + elementId.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>管线号匹配键：去首尾空白并忽略大小写。</summary>
    internal static class PipeNumberNumberKey
    {
        internal static string Of(string number)
        {
            if (string.IsNullOrEmpty(number)) return "";
            return number.Trim().ToUpperInvariant();
        }
    }
}
