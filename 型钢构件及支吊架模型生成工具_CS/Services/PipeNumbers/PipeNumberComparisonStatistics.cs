using System;
using System.Collections.Generic;
using System.Globalization;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 由对比结果计算进度指标与按系列分组的缺口，供统计页签使用。纯逻辑。
    /// </summary>
    internal static class PipeNumberComparisonStatistics
    {
        internal static PipeComparisonStatistics Build(PipeNumberComparisonResult comparison)
        {
            if (comparison == null) throw new ArgumentNullException("comparison");

            var stats = new PipeComparisonStatistics
            {
                TableCount = comparison.TableUniqueNumberCount,
                ModelCount = comparison.ModelUniqueNumberCount,
                BothCount = comparison.BothCount,
                ModelOnlyCount = comparison.ModelOnlyCount,
                TableOnlyCount = comparison.TableOnlyCount,
                UnnumberedModelRowCount = comparison.UnnumberedModelRowCount,
                TableDataRowCount = comparison.TableDataRowCount,
                TableDuplicateNumberCount = comparison.TableDuplicateNumberCount,
                TableEmptyNumberRowCount = comparison.TableEmptyNumberRowCount,
                NetDifference = comparison.ModelUniqueNumberCount - comparison.TableUniqueNumberCount,
                MatchRate = comparison.TableUniqueNumberCount > 0
                    ? comparison.BothCount * 100.0 / comparison.TableUniqueNumberCount
                    : 0.0,
                ModelMatchRate = comparison.ModelUniqueNumberCount > 0
                    ? comparison.BothCount * 100.0 / comparison.ModelUniqueNumberCount
                    : 0.0
            };

            AddMetrics(stats, comparison);

            var groups = new Dictionary<string, PipeComparisonSeriesStat>(
                StringComparer.OrdinalIgnoreCase);
            if (comparison.Rows != null)
            {
                foreach (PipeNumberComparisonRow row in comparison.Rows)
                {
                    if (row == null) continue;
                    string series = ExtractSeries(row.Number);
                    PipeComparisonSeriesStat group;
                    if (!groups.TryGetValue(series, out group))
                    {
                        group = new PipeComparisonSeriesStat { Series = series };
                        groups.Add(series, group);
                    }
                    if (row.Kind == PipeNumberComparisonKind.Both)
                    {
                        group.TableCount++;
                        group.ModelCount++;
                        group.BothCount++;
                    }
                    else if (row.Kind == PipeNumberComparisonKind.ModelOnly)
                    {
                        group.ModelCount++;
                        group.ModelOnlyCount++;
                    }
                    else if (row.Kind == PipeNumberComparisonKind.TableOnly)
                    {
                        group.TableCount++;
                        group.TableOnlyCount++;
                    }
                }
            }

            foreach (PipeComparisonSeriesStat group in groups.Values)
            {
                group.MatchRateText = group.TableCount > 0
                    ? (group.BothCount * 100.0 / group.TableCount)
                        .ToString("0.0", CultureInfo.InvariantCulture) + "%"
                    : "—";
                stats.Series.Add(group);
            }
            stats.Series.Sort(CompareSeries);
            return stats;
        }

        internal static string ExtractSeries(string number)
        {
            string value = (number ?? "").Trim();
            if (value.Length == 0) return "（未编号）";
            string[] parts = value.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "其他";
            int take = Math.Min(3, parts.Length);
            return string.Join("-", parts, 0, take);
        }

        private static void AddMetrics(PipeComparisonStatistics stats,
            PipeNumberComparisonResult comparison)
        {
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "表格管线号",
                Value = stats.TableCount.ToString(CultureInfo.InvariantCulture),
                Note = "PID 清单中的唯一号"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型管线号",
                Value = stats.ModelCount.ToString(CultureInfo.InvariantCulture),
                Note = "活动 + 参考的唯一号"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "两边匹配",
                Value = stats.BothCount.ToString(CultureInfo.InvariantCulture),
                Note = "模型与表格都有的号"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "表格有，模型无",
                Value = stats.TableOnlyCount.ToString(CultureInfo.InvariantCulture),
                Note = "模型待补的号"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型有，表格无",
                Value = stats.ModelOnlyCount.ToString(CultureInfo.InvariantCulture),
                Note = "模型多出的号"
            });

            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型相对表格净差",
                Value = (stats.NetDifference > 0 ? "+" : "")
                    + stats.NetDifference.ToString(CultureInfo.InvariantCulture),
                Note = NetDifferenceNote(stats.NetDifference)
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "匹配率（匹配/表格）",
                Value = Percent(stats.MatchRate),
                Note = "表格覆盖率"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型匹配率（匹配/模型）",
                Value = Percent(stats.ModelMatchRate),
                Note = "模型有效匹配率"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型记录数",
                Value = comparison.ModelRowCount.ToString(CultureInfo.InvariantCulture),
                Note = "含同号多条记录"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "模型未编号",
                Value = stats.UnnumberedModelRowCount.ToString(CultureInfo.InvariantCulture),
                Note = "不参与对比"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "表格数据行",
                Value = stats.TableDataRowCount.ToString(CultureInfo.InvariantCulture),
                Note = "含空号行"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "表格重复号",
                Value = stats.TableDuplicateNumberCount.ToString(CultureInfo.InvariantCulture),
                Note = "按首次出现参与对比"
            });
            stats.Metrics.Add(new PipeComparisonStatItem
            {
                Metric = "表格空号行",
                Value = stats.TableEmptyNumberRowCount.ToString(CultureInfo.InvariantCulture),
                Note = "已跳过"
            });
        }

        private static string NetDifferenceNote(int difference)
        {
            if (difference < 0)
                return "模型比表格少 " + Math.Abs(difference).ToString(CultureInfo.InvariantCulture) + " 条";
            if (difference > 0)
                return "模型比表格多 " + difference.ToString(CultureInfo.InvariantCulture) + " 条";
            return "两边数量相等";
        }

        private static string Percent(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static int CompareSeries(PipeComparisonSeriesStat left,
            PipeComparisonSeriesStat right)
        {
            int compare = right.TableOnlyCount.CompareTo(left.TableOnlyCount);
            if (compare != 0) return compare;
            compare = right.ModelOnlyCount.CompareTo(left.ModelOnlyCount);
            if (compare != 0) return compare;
            compare = right.TableCount.CompareTo(left.TableCount);
            if (compare != 0) return compare;
            return StringComparer.OrdinalIgnoreCase.Compare(left.Series ?? "", right.Series ?? "");
        }
    }
}
