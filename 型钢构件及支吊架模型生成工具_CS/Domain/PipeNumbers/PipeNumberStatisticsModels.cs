using System.Collections.Generic;
using System.Globalization;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>统计页签“指标明细”的一行。</summary>
    internal sealed class PipeComparisonStatItem
    {
        public string Metric { get; set; }
        public string Value { get; set; }
        public string Note { get; set; }
    }

    /// <summary>按管线号前缀分组后的进度统计。</summary>
    internal sealed class PipeComparisonSeriesStat
    {
        public string Series { get; set; }
        public int TableCount { get; set; }
        public int ModelCount { get; set; }
        public int BothCount { get; set; }
        public int ModelOnlyCount { get; set; }
        public int TableOnlyCount { get; set; }
        public string MatchRateText { get; set; }
        public bool HasTableOnly { get { return TableOnlyCount > 0; } }
        public bool HasModelOnly { get { return ModelOnlyCount > 0; } }
        public string GapText
        {
            get
            {
                if (TableOnlyCount > 0 && ModelOnlyCount > 0)
                {
                    return "表格差 " + TableOnlyCount.ToString(CultureInfo.InvariantCulture)
                        + " 条，模型多 " + ModelOnlyCount.ToString(CultureInfo.InvariantCulture) + " 条";
                }
                if (TableOnlyCount > 0)
                    return "表格还差 " + TableOnlyCount.ToString(CultureInfo.InvariantCulture) + " 条";
                if (ModelOnlyCount > 0)
                    return "模型多出 " + ModelOnlyCount.ToString(CultureInfo.InvariantCulture) + " 条";
                return "已对齐";
            }
        }
    }

    /// <summary>当前模型与管线表的总体进度统计。</summary>
    internal sealed class PipeComparisonStatistics
    {
        internal PipeComparisonStatistics()
        {
            Metrics = new List<PipeComparisonStatItem>();
            Series = new List<PipeComparisonSeriesStat>();
        }

        internal int TableCount { get; set; }
        internal int ModelCount { get; set; }
        internal int BothCount { get; set; }
        internal int ModelOnlyCount { get; set; }
        internal int TableOnlyCount { get; set; }
        internal int UnnumberedModelRowCount { get; set; }
        internal int TableDataRowCount { get; set; }
        internal int TableDuplicateNumberCount { get; set; }
        internal int TableEmptyNumberRowCount { get; set; }
        internal int NetDifference { get; set; }
        internal double MatchRate { get; set; }
        internal double ModelMatchRate { get; set; }
        /// <summary>统一比例的分母：已匹配、模型待补、模型多出的不重复并集。</summary>
        internal int UnionCount { get; set; }
        internal double BothShare { get; set; }
        internal double TableOnlyShare { get; set; }
        internal double ModelOnlyShare { get; set; }
        /// <summary>按十分位最大余数法分配的统一比例文字，非空时合计为 100.0%。</summary>
        internal string BothShareText { get; set; }
        internal string TableOnlyShareText { get; set; }
        internal string ModelOnlyShareText { get; set; }
        internal List<PipeComparisonStatItem> Metrics { get; private set; }
        internal List<PipeComparisonSeriesStat> Series { get; private set; }
    }
}
