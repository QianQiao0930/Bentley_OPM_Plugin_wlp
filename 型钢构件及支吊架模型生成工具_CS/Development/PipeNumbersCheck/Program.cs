using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SteelSectionProbe.PipeNumbers;

namespace SteelSectionProbe.PipeNumbersCheck
{
    /// <summary>
    /// 管道号清单纯逻辑离线检查：活动模型 / 参考文件 / 嵌套 / 缺失 / 同号跨源 / 去重 / 排序 / 状态。
    /// 不触碰 Bentley 类型，可在没有 OpenPlant 的机器上运行。
    /// </summary>
    internal static class Program
    {
        private static int Main()
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); }
            catch (Exception) { }

            List<TestCase> cases = BuildCases();
            int passed = 0;
            foreach (TestCase testCase in cases)
            {
                try
                {
                    testCase.Body();
                    passed++;
                    Console.WriteLine("PASS " + testCase.Name);
                }
            catch (Exception error)
            {
                Console.WriteLine("FAIL " + testCase.Name + " — " + error.Message);
            }
            }

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "共 {0} 条，通过 {1} 条。", cases.Count, passed));
            return passed == cases.Count ? 0 : 1;
        }

        private static List<TestCase> BuildCases()
        {
            var cases = new List<TestCase>();

            cases.Add(new TestCase("诊断保留重复行，区分重复 ID 和不同 ID", delegate
            {
                var rows = new List<PipelineDiagnostic>
                {
                    new PipelineDiagnostic { GuidText = "A", InstanceId = "1", Name = "X" },
                    new PipelineDiagnostic { GuidText = "A", InstanceId = "2", Name = "Y" },
                    new PipelineDiagnostic { GuidText = "a", InstanceId = "3", Name = "X" },
                    new PipelineDiagnostic { GuidText = "", InstanceId = "4", Name = "Z" },
                    new PipelineDiagnostic { GuidText = "", InstanceId = "4", Name = "Z" },
                    new PipelineDiagnostic { Warning = "读取失败" },
                    new PipelineDiagnostic { Name = "=1,2" }
                };
                PipelineDiagnostic.Analyze(rows);
                AssertEqual(4, rows.Count(r => r.Collision), "重复条数");
                Assert(rows[0].Matches("不同实例 ID") && rows[3].Matches("同一 ID"), "重复类型");
                Assert(rows[2].Status == "名称重复" && rows[5].Matches("读取失败"), "重名与缺失");
                Assert(PipelineDiagnostic.Report(rows, "test").Contains("\"'=1,2\""), "CSV 转义");
            }));
            cases.Add(new TestCase("T01 活动模型按号聚合、空管号归入未编号", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-100"));
                root.Elements.Add(Element(2, "L-100"));
                root.Elements.Add(Element(3, "L-200"));
                root.Elements.Add(Element(4, ""));

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(3, result.Rows.Count, "行数");
                AssertEqual(3, result.ActiveRowCount, "活动行数");
                AssertEqual(0, result.ReferencedRowCount, "引用行数");
                AssertEqual(0, result.ReferenceFileCount, "引用文件数");
                AssertEqual(4, result.ActiveElementCount, "活动构件数");
                AssertEqual(0, result.ReferencedElementCount, "引用构件数");
                AssertEqual(1, result.UnnumberedElementCount, "未编号构件数");

                PipeNumberRow numbered = Find(result, "L-100", PipeNumberSourceKind.Active);
                AssertEqual(2, numbered.ElementCount, "L-100 构件数");
                AssertEqual("活动模型", numbered.Source, "来源");
                AssertEqual("", numbered.ReferenceName, "活动行参考文件");
                AssertEqual("—", numbered.ReferenceDisplay, "活动行参考文件占位");
                AssertEqual(0, numbered.Depth, "活动行深度");
                AssertEqual("正常", numbered.Status, "状态");
                AssertEqual("", Find(result, "L-200", PipeNumberSourceKind.Active).ReferenceName,
                    "活动行不应带参考文件名");

                PipeNumberRow unnumbered = Find(result, PipeNumberText.Unnumbered, PipeNumberSourceKind.Active);
                AssertEqual(1, unnumbered.ElementCount, "未编号构件数");
                Assert(unnumbered.Status.IndexOf(PipeNumberText.MissingNumber,
                    StringComparison.Ordinal) >= 0, "未编号状态应包含缺少 Line Number");
                AssertEqual("L-100", result.Rows[0].Number, "首行");
                AssertEqual("L-200", result.Rows[1].Number, "次行");
                AssertEqual(PipeNumberText.Unnumbered, result.Rows[2].Number, "未编号应排最后");
            }));

            cases.Add(new TestCase("T02 同号跨来源分行、不合并", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-100"));
                PipeNumberSource refA = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refA.Elements.Add(Element(1, "L-100"));
                PipeNumberSource refB = Source("B.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refB.Elements.Add(Element(1, "L-100"));
                root.Children.Add(refA);
                root.Children.Add(refB);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(3, result.Rows.Count, "同号三行");
                AssertEqual(1, result.ActiveRowCount, "活动行数");
                AssertEqual(2, result.ReferencedRowCount, "引用行数");
                AssertEqual(2, result.ReferenceFileCount, "引用文件数");
                AssertEqual(3, result.TotalElementCount, "总构件数");

                AssertEqual(PipeNumberSourceKind.Active, result.Rows[0].SourceKind, "活动行在前");
                AssertEqual(PipeNumberSourceKind.Referenced, result.Rows[1].SourceKind, "引用行");
                AssertEqual("A.dgn", result.Rows[1].ReferenceName, "引用文件 A");
                AssertEqual("B.dgn", result.Rows[2].ReferenceName, "引用文件 B");
                foreach (PipeNumberRow row in result.Rows)
                {
                    AssertEqual("L-100", row.Number, "行管道号");
                    AssertEqual(1, row.ElementCount, "每行一个构件");
                }
            }));

            cases.Add(new TestCase("T03 参考附件最多递归 3 层", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberSource d1 = Source("D1.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                d1.Elements.Add(Element(1, "D-1"));
                PipeNumberSource d2 = Source("D2.dgn", "Default", PipeNumberSourceKind.Referenced, 2);
                d2.Elements.Add(Element(1, "D-2"));
                PipeNumberSource d3 = Source("D3.dgn", "Default", PipeNumberSourceKind.Referenced, 3);
                d3.Elements.Add(Element(1, "D-3"));
                PipeNumberSource d4 = Source("D4.dgn", "Default", PipeNumberSourceKind.Referenced, 4);
                d4.Elements.Add(Element(1, "D-4"));
                root.Children.Add(d1);
                d1.Children.Add(d2);
                d2.Children.Add(d3);
                d3.Children.Add(d4);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(3, result.Rows.Count, "只统计 1～3 层");
                AssertEqual(3, result.ReferencedRowCount, "引用行数");
                AssertEqual(3, result.ReferenceFileCount, "引用文件数");
                AssertEqual(3, result.ReferencedElementCount, "引用构件数");
                Assert(result.Rows.Any(row => row.Number == "D-1" && row.Depth == 1), "第 1 层");
                Assert(result.Rows.Any(row => row.Number == "D-2" && row.Depth == 2), "第 2 层");
                Assert(result.Rows.Any(row => row.Number == "D-3" && row.Depth == 3), "第 3 层");
                Assert(!result.Rows.Any(row => row.Number == "D-4"), "第 4 层不应统计");
            }));

            cases.Add(new TestCase("T04 缺失参考文件记录问题且不阻断其他来源", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-1"));
                PipeNumberSource missing = Source("Missing.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                missing.IsMissing = true;
                missing.Issue = "参考文件缺失：Missing.dgn / Default";
                PipeNumberSource good = Source("Good.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                good.Elements.Add(Element(1, "L-2"));
                root.Children.Add(missing);
                root.Children.Add(good);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(2, result.Rows.Count, "活动与正常参考仍应出现");
                AssertEqual(1, result.Issues.Count, "问题条数");
                Assert(result.Issues[0].Message.IndexOf("参考文件缺失", StringComparison.Ordinal) >= 0,
                    "问题文案");
                AssertEqual("Missing.dgn", result.Issues[0].ReferenceName, "问题参考文件");
                AssertEqual(1, result.Issues[0].Depth, "问题深度");
                AssertEqual(1, result.ReferenceFileCount, "缺失文件不计入已扫描引用文件");
                AssertEqual(1, result.ReferencedRowCount, "引用行数");
                AssertEqual(2, result.TotalElementCount, "总构件数");
            }));

            cases.Add(new TestCase("T05 元素在（来源+ElementId）层去重，重复来源只扫一次", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberSource refFile = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refFile.Elements.Add(Element(10, "L-1"));
                refFile.Elements.Add(Element(10, "L-1"));
                refFile.Elements.Add(Element(11, "L-2"));
                PipeNumberSource sameAgain = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                sameAgain.Elements.Add(Element(12, "L-3"));
                root.Children.Add(refFile);
                root.Children.Add(sameAgain);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(2, result.Rows.Count, "重复元素不额外成行");
                AssertEqual(2, result.ReferencedElementCount, "唯一引用构件数");
                AssertEqual(1, result.DuplicateElementCount, "元素去重计数");
                AssertEqual(1, result.ReferenceFileCount, "重复来源只计一次");
                AssertEqual(1, Find(result, "L-1", PipeNumberSourceKind.Referenced).ElementCount, "L-1 只计一次");
                Assert(!result.Rows.Any(row => row.Number == "L-3"), "重复来源不应再次扫描");
            }));

            cases.Add(new TestCase("T06 同一文件不同模型分行，引用文件按文件去重", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberSource modelA = Source("A.dgn", "ModelA", PipeNumberSourceKind.Referenced, 1);
                modelA.Elements.Add(Element(1, "L-1"));
                PipeNumberSource modelB = Source("A.dgn", "ModelB", PipeNumberSourceKind.Referenced, 1);
                modelB.Elements.Add(Element(1, "L-1"));
                root.Children.Add(modelA);
                root.Children.Add(modelB);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(2, result.ReferencedRowCount, "不同模型分行");
                AssertEqual(1, result.ReferenceFileCount, "引用文件按文件去重");
                AssertEqual(2, result.ReferencedElementCount, "两个模型各一个构件");
                Assert(result.Rows.Any(row => row.Number == "L-1" && row.ModelName == "ModelA"), "模型 A");
                Assert(result.Rows.Any(row => row.Number == "L-1" && row.ModelName == "ModelB"), "模型 B");
            }));

            cases.Add(new TestCase("T07 状态聚合：只读、锁定、读取告警", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-1", true, false, null));
                root.Elements.Add(Element(2, "L-1", false, true, "属性读取失败"));
                root.Elements.Add(Element(3, "L-1", false, false, "单位未标定"));
                PipeNumberSource normal = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                normal.Elements.Add(Element(9, "L-2"));
                root.Children.Add(normal);

                PipeNumberQueryResult result = Collect(root);
                PipeNumberRow row = Find(result, "L-1", PipeNumberSourceKind.Active);
                Assert(row.Status.IndexOf(PipeNumberText.ReadOnly, StringComparison.Ordinal) >= 0, "应含只读");
                Assert(row.Status.IndexOf(PipeNumberText.Locked, StringComparison.Ordinal) >= 0, "应含锁定");
                Assert(row.Status.IndexOf("读取告警 2 条", StringComparison.Ordinal) >= 0, "应含告警条数");
                Assert(row.Status.IndexOf("属性读取失败", StringComparison.Ordinal) >= 0, "应含首条告警");
                Assert(row.Status.IndexOf("单位未标定", StringComparison.Ordinal) >= 0, "应含第二条告警");
                AssertEqual("正常", Find(result, "L-2", PipeNumberSourceKind.Referenced).Status, "正常状态");
            }));

            cases.Add(new TestCase("T08 排序：号 → 来源 → 参考文件", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-200"));
                root.Elements.Add(Element(2, "L-100"));
                PipeNumberSource refB = Source("B.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refB.Elements.Add(Element(1, "L-100"));
                PipeNumberSource refA = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refA.Elements.Add(Element(1, "L-100"));
                root.Children.Add(refB);
                root.Children.Add(refA);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(4, result.Rows.Count, "行数");
                AssertEqual("L-100", result.Rows[0].Number, "1 号");
                AssertEqual(PipeNumberSourceKind.Active, result.Rows[0].SourceKind, "1 来源");
                AssertEqual("L-100", result.Rows[1].Number, "2 号");
                AssertEqual("A.dgn", result.Rows[1].ReferenceName, "2 参考文件");
                AssertEqual("L-100", result.Rows[2].Number, "3 号");
                AssertEqual("B.dgn", result.Rows[2].ReferenceName, "3 参考文件");
                AssertEqual("L-200", result.Rows[3].Number, "4 号");
                AssertEqual(PipeNumberSourceKind.Active, result.Rows[3].SourceKind, "4 来源");
            }));

            cases.Add(new TestCase("T09 空输入返回空结果", delegate
            {
                PipeNumberQueryResult empty = new PipeNumberCollector().Build(new PipeNumberSource[0]);
                AssertEqual(0, empty.Rows.Count, "空输入行数");
                AssertEqual(0, empty.Issues.Count, "空输入问题数");
                AssertEqual(0, empty.ReferenceFileCount, "空输入引用文件数");

                PipeNumberQueryResult nullInput = new PipeNumberCollector().Build(null);
                AssertEqual(0, nullInput.Rows.Count, "null 输入行数");
            }));

            cases.Add(new TestCase("T10 未编号跨来源分行且排在最后", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, ""));
                root.Elements.Add(Element(2, "L-1"));
                PipeNumberSource refFile = Source("A.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                refFile.Elements.Add(Element(1, " "));
                root.Children.Add(refFile);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(3, result.Rows.Count, "两行未编号 + 一行编号");
                AssertEqual(2, result.UnnumberedElementCount, "未编号构件数");
                AssertEqual("L-1", result.Rows[0].Number, "编号行在前");
                AssertEqual(PipeNumberText.Unnumbered, result.Rows[1].Number, "活动未编号");
                AssertEqual(PipeNumberText.Unnumbered, result.Rows[2].Number, "引用未编号");
                AssertEqual(PipeNumberSourceKind.Active, result.Rows[1].SourceKind, "未编号排序 1");
                AssertEqual(PipeNumberSourceKind.Referenced, result.Rows[2].SourceKind, "未编号排序 2");
            }));

            cases.Add(new TestCase("T11 引用回指活动文件时按来源身份去重（防环）", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                root.Elements.Add(Element(1, "L-1"));
                PipeNumberSource self = Source("Plant.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                self.Elements.Add(Element(2, "L-2"));
                root.Children.Add(self);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(1, result.ActiveRowCount, "只保留活动行");
                AssertEqual(0, result.ReferencedRowCount, "回指不应再成引用行");
                AssertEqual(0, result.ReferenceFileCount, "回指不计引用文件");
                AssertEqual(1, result.TotalElementCount, "总构件数");
            }));

            cases.Add(new TestCase("T12 读取问题但未标记缺失时仍收集其已读元素", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberSource partial = Source("Partial.dgn", "Default", PipeNumberSourceKind.Referenced, 1);
                partial.Issue = "读取参考模型失败：模拟";
                partial.Elements.Add(Element(1, "L-1"));
                root.Children.Add(partial);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(1, result.Issues.Count, "问题条数");
                AssertEqual(1, result.ReferencedRowCount, "已读元素仍成行");
                AssertEqual(1, result.ReferenceFileCount, "已打开的引用文件计数");
            }));

            cases.Add(new TestCase("T13 逻辑管线：构件数按 Count 汇总、ItemKey 去重、状态备注", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberElement pipeline = Element(0, "L-100");
                pipeline.ItemKey = "pipeline-instance-1";
                pipeline.Count = 5;
                pipeline.StatusNote = "被其他文件引用";
                root.Elements.Add(pipeline);

                PipeNumberElement duplicate = Element(0, "L-100");
                duplicate.ItemKey = "pipeline-instance-1";
                duplicate.Count = 9;
                root.Elements.Add(duplicate);

                PipeNumberQueryResult result = Collect(root);
                AssertEqual(1, result.Rows.Count, "一个管线一行");
                AssertEqual(5, result.Rows[0].ElementCount, "构件数取 Count 而不是条目数");
                AssertEqual(5, result.ActiveElementCount, "活动构件数按 Count 汇总");
                AssertEqual(1, result.DuplicateElementCount, "相同 ItemKey 去重");
                Assert(result.Rows[0].Status.IndexOf("被其他文件引用", StringComparison.Ordinal) >= 0,
                    "状态应带备注");
            }));

            cases.Add(new TestCase("T14 引用但位于活动文件的对象不计引用文件", delegate
            {
                PipeNumberSource referencedOut = Source("Plant.dgn", "Default",
                    PipeNumberSourceKind.Referenced, 0);
                referencedOut.CountReferenceFile = false;
                PipeNumberElement pipeline = Element(0, "L-200");
                pipeline.ItemKey = "pipeline-instance-2";
                pipeline.Count = 0;
                referencedOut.Elements.Add(pipeline);

                PipeNumberQueryResult result = Collect(referencedOut);
                AssertEqual(1, result.ReferencedRowCount, "引用行仍计入");
                AssertEqual(0, result.ReferenceFileCount, "活动文件不冒充引用文件");
                AssertEqual(0, result.Rows[0].ElementCount, "Count 0 保留为 0");
                AssertEqual(0, result.ReferencedElementCount, "0 个构件不加计数");
            }));

            cases.Add(new TestCase("T15 官方管线模式可包含超过 3 层的参考结果", delegate
            {
                PipeNumberSource root = Source("Plant.dgn", "Default", PipeNumberSourceKind.Active, 0);
                PipeNumberSource d4 = Source("Deep.dgn", "Default", PipeNumberSourceKind.Referenced, 4);
                d4.Elements.Add(Element(1, "D-4"));
                root.Children.Add(d4);

                PipeNumberQueryResult limited = Collect(root);
                AssertEqual(0, limited.Rows.Count, "默认 3 层上限仍生效");

                PipeNumberQueryResult all = new PipeNumberCollector().Build(
                    new List<PipeNumberSource> { root }, int.MaxValue);
                AssertEqual(1, all.Rows.Count, "官方模式不截断 4 层来源");
                AssertEqual(4, all.Rows[0].Depth, "保留实际深度");
            }));

            cases.Add(new TestCase("T16 解析带标题行的管线表并定位管线号/数量/P&ID列", delegate
            {
                const string csv =
                    "\"管线号统计\", , , , \r\n"
                    + "\"序号\",\"管线号\",\"数量\",\"所属P&ID图号\",\"备注\"\r\n"
                    + "\"1\",\"4008-HV-CWR-0001-A1B-80-NI\",\"1\", , \r\n"
                    + "\"2\",\"4008-HV-CWR-0002-A1B-80-NI\",\"2\", , \"备注一\"\r\n";
                PipeNumberTable table = PipeNumberTableParser.ParseText(csv);
                AssertEqual(2, table.DataRowCount, "数据行数");
                AssertEqual(5, table.ColumnCount, "列数");
                AssertEqual(1, table.NumberColumnIndex, "管线号列");
                AssertEqual(0, table.SequenceColumnIndex, "序号列");
                AssertEqual(2, table.QuantityColumnIndex, "数量列");
                AssertEqual(3, table.PidColumnIndex, "P&ID列");
                AssertEqual(4, table.RemarkColumnIndex, "备注列");
                AssertEqual("4008-HV-CWR-0001-A1B-80-NI", table.Rows[0].Number, "首行管线号");
                AssertEqual("2", table.Cell(table.Rows[1], 2), "数量");
                AssertEqual("备注一", table.Cell(table.Rows[1], 4), "备注");
                AssertEqual(2, table.UniqueNumberCount, "唯一号数");
                AssertEqual(0, table.DuplicateNumberCount, "重复号数");
                AssertEqual(0, table.Issues.Count, "问题数");
            }));

            cases.Add(new TestCase("T17 引号内逗号、重复号、空号行", delegate
            {
                const string csv = "管线号,数量\n\"A,1\",1\nA,2\n,B\nA,3\n";
                PipeNumberTable table = PipeNumberTableParser.ParseText(csv);
                AssertEqual(4, table.DataRowCount, "数据行数");
                AssertEqual("A,1", table.Rows[0].Number, "引号内逗号");
                AssertEqual(2, table.UniqueNumberCount, "唯一号数");
                AssertEqual(1, table.DuplicateNumberCount, "重复号数");
                AssertEqual(1, table.EmptyNumberRowCount, "空号行数");
                AssertEqual(3, table.NumberRowCount, "有号行数");
                Assert(table.Issues.Any(issue => issue.IndexOf("重复", StringComparison.Ordinal) >= 0),
                    "应提示重复号");
                Assert(table.Issues.Any(issue => issue.IndexOf("为空", StringComparison.Ordinal) >= 0),
                    "应提示空号");
            }));

            cases.Add(new TestCase("T18 管线表对比：模型有/表格有/匹配及汇总", delegate
            {
                var model = new PipeNumberQueryResult();
                model.Rows.Add(ModelRow("L-100", "活动模型", "", "Plant.dgn", 0, 2));
                model.Rows.Add(ModelRow("L-100", "参考文件", "A.dgn", "Default", 1, 1));
                model.Rows.Add(ModelRow("L-200", "活动模型", "", "Plant.dgn", 0, 3));
                model.Rows.Add(ModelRow("L-300", "参考文件", "B.dgn", "ModelB", 2, 1));
                model.Rows.Add(ModelRow("（未编号）", "活动模型", "", "Plant.dgn", 0, 1, true));

                PipeNumberTable table = PipeNumberTableParser.ParseText(
                    "序号,管线号,数量,所属P&ID图号,备注\n"
                    + "1,L-100,1,P1,R1\n"
                    + "2,L-300,2,,\n"
                    + "3,L-400,1,,\n"
                    + "4,L-400,1,,\n");
                PipeNumberComparisonResult result = PipeNumberComparisonService.Compare(model, table);

                AssertEqual(3, result.ModelUniqueNumberCount, "模型唯一号数");
                AssertEqual(3, result.TableUniqueNumberCount, "表格唯一号数");
                AssertEqual(4, result.ModelRowCount, "模型有号记录数");
                AssertEqual(1, result.UnnumberedModelRowCount, "模型未编号记录数");
                AssertEqual(2, result.BothCount, "匹配数");
                AssertEqual(1, result.ModelOnlyCount, "模型多数");
                AssertEqual(1, result.TableOnlyCount, "表格多数");
                AssertEqual(4, result.TableDataRowCount, "表格数据行");
                AssertEqual(4, result.TableNumberRowCount, "表格有号行");
                AssertEqual(1, result.TableDuplicateNumberCount, "表格重复号");
                AssertEqual(1, result.Issues.Count, "表格问题条数");
                AssertEqual(4, result.Rows.Count, "对比行数");

                AssertEqual(PipeNumberComparisonKind.ModelOnly, result.Rows[0].Kind, "差异优先：模型多在前");
                AssertEqual("L-200", result.Rows[0].Number, "首行");
                AssertEqual(PipeNumberComparisonKind.TableOnly, result.Rows[1].Kind, "表格多其次");
                AssertEqual("L-400", result.Rows[1].Number, "次行");

                PipeNumberComparisonRow both = FindComparison(result, "L-100");
                AssertEqual("匹配", both.Comparison, "L-100 对比结果");
                AssertEqual("活动模型；参考文件", both.Source, "L-100 模型来源");
                AssertEqual("A.dgn", both.ReferenceName, "L-100 参考文件");
                AssertEqual("Plant.dgn；Default", both.ModelName, "L-100 模型");
                AssertEqual("0；1", both.Depth, "L-100 深度");
                AssertEqual(2, both.ModelRowCount, "L-100 模型记录数");
                AssertEqual(3, both.ModelElementCount, "L-100 模型构件数");
                AssertEqual("1", both.TableQuantity, "L-100 表格数量");
                AssertEqual("P1", both.TablePid, "L-100 P&ID");
                AssertEqual("R1", both.TableRemark, "L-100 备注");
                Assert(both.Note.IndexOf("模型有 2 条同名管线", StringComparison.Ordinal) >= 0,
                    "L-100 同名提示");

                PipeNumberComparisonRow tableOnly = FindComparison(result, "L-400");
                AssertEqual("表格有，模型无", tableOnly.Comparison, "L-400 对比结果");
                AssertEqual("—", tableOnly.Source, "L-400 模型来源");
                AssertEqual(0, tableOnly.ModelRowCount, "L-400 模型记录数");
                AssertEqual(0, tableOnly.ModelElementCount, "L-400 模型构件数");
                AssertEqual(2, tableOnly.TableRowCount, "L-400 表格行数");
                Assert(tableOnly.Note.IndexOf("表格有 2 行同号", StringComparison.Ordinal) >= 0,
                    "L-400 同号提示");

                PipeNumberComparisonRow modelOnly = FindComparison(result, "L-200");
                AssertEqual("模型有，表格无", modelOnly.Comparison, "L-200 对比结果");
                AssertEqual("—", modelOnly.TableQuantity, "L-200 无表格数量");
                AssertEqual("—", modelOnly.TablePid, "L-200 无表格 P&ID");
            }));

            cases.Add(new TestCase("T19 CSV 文件读取、BOM 与表头定位", delegate
            {
                // 使用测试程序集所在目录，避免宿主沙箱限制系统临时目录写入。
                string path = Path.Combine(AppContext.BaseDirectory,
                    "pipe-numbers-check-" + Guid.NewGuid().ToString("N") + ".csv");
                try
                {
                    string csv = "\uFEFF序号,管线号,数量\n1,UT-001,1\n2,UT-002,2\n";
                    File.WriteAllText(path, csv, new UTF8Encoding(false));
                    PipeNumberTable table = PipeNumberTableParser.ParseCsv(path);
                    AssertEqual(2, table.DataRowCount, "数据行数");
                    AssertEqual("UT-001", table.Rows[0].Number, "首行管线号");
                    AssertEqual("UT-002", table.Rows[1].Number, "次行管线号");
                    AssertEqual(Path.GetFileName(path), table.FileName, "文件名");
                    AssertEqual(path, table.FilePath, "文件路径");
                }
                finally
                {
                    if (File.Exists(path)) File.Delete(path);
                }
            }));

            cases.Add(new TestCase("T20 找不到管线号列时进入人工指定列", delegate
            {
                PipeNumberTable table = PipeNumberTableParser.ParseText("a,b\n1,2\n");
                Assert(table.NeedsColumnSelection, "应标记需要人工指定列");
                AssertEqual(2, table.ColumnCount, "候选列数");
                AssertEqual(1, table.DataRowCount, "数据行数");
                AssertEqual(-1, table.NumberColumnIndex, "尚未指定管线号列");
                Assert(table.Issues.Any(issue => issue.IndexOf("手动", StringComparison.Ordinal) >= 0),
                    "应提示手动指定");

                List<PipeNumberColumnOption> options = table.GetColumnOptions();
                AssertEqual(2, options.Count, "候选项数");
                AssertEqual(0, options[0].ColumnIndex, "首列索引");
                AssertEqual("a", options[0].Header, "首列表头");
                AssertEqual("1", options[0].Samples, "首列示例");

                PipeNumberTableParser.ApplyNumberColumn(table, 1);
                Assert(!table.NeedsColumnSelection, "指定列后应结束人工状态");
                Assert(table.NumberColumnManual, "应标记为人工指定");
                AssertEqual(1, table.UniqueNumberCount, "指定列后的唯一号数");
                AssertEqual("2", table.Rows[0].Number, "指定列后的管线号");
                AssertEqual(0, table.Issues.Count, "指定列后问题应清除");
            }));

            cases.Add(new TestCase("T21 单列管线号表与空模型", delegate
            {
                PipeNumberTable table = PipeNumberTableParser.ParseText("管线号\nL-1\nL-2\n");
                AssertEqual(2, table.UniqueNumberCount, "单列表唯一号数");
                AssertEqual("L-1", table.Rows[0].Number, "单列表首行");

                var result = PipeNumberComparisonService.Compare(
                    new PipeNumberQueryResult(), table);
                AssertEqual(2, result.TableOnlyCount, "表格多数");
                AssertEqual(0, result.BothCount, "匹配数");
                AssertEqual(0, result.ModelOnlyCount, "模型多数");
                AssertEqual(2, result.Rows.Count, "对比行数");
                AssertEqual("表格有，模型无", result.Rows[0].Comparison, "结果");
            }));

            cases.Add(new TestCase("T22 Excel：多工作表选择、共享字符串与标题行", delegate
            {
                string path = Path.Combine(AppContext.BaseDirectory,
                    "pipe-numbers-check-" + Guid.NewGuid().ToString("N") + ".xlsx");
                try
                {
                    CreateTestXlsx(path);
                    PipeNumberTable table = PipeNumberTableParser.ParseXlsx(path);
                    AssertEqual("管线表", table.SheetName, "选择的工作表");
                    AssertEqual(2, table.DataRowCount, "xlsx 数据行数");
                    AssertEqual(1, table.NumberColumnIndex, "xlsx 管线号列");
                    AssertEqual(0, table.SequenceColumnIndex, "xlsx 序号列");
                    AssertEqual(2, table.QuantityColumnIndex, "xlsx 数量列");
                    AssertEqual(2, table.UniqueNumberCount, "xlsx 唯一号数");
                    AssertEqual("UT-001", table.Rows[0].Number, "xlsx 首行管线号");
                    AssertEqual("UT-002", table.Rows[1].Number, "xlsx 次行管线号");
                    AssertEqual("1", table.Cell(table.Rows[0], 2), "xlsx 数量");
                    AssertEqual(Path.GetFileName(path), table.FileName, "xlsx 文件名");
                }
                finally
                {
                    if (File.Exists(path)) File.Delete(path);
                }
            }));

            cases.Add(new TestCase("T23 无表头/未知表头时按样值自动找列", delegate
            {
                PipeNumberTable unknownHeader = PipeNumberTableParser.ParseText(
                    "代号,数量\nABC-001,1\nABC-002,2\n");
                Assert(!unknownHeader.NeedsColumnSelection, "未知表头应能按样值自动定位");
                AssertEqual(0, unknownHeader.NumberColumnIndex, "未知表头的管线号列");
                AssertEqual("代号", unknownHeader.Headers[0], "保留原表头");
                AssertEqual(1, unknownHeader.QuantityColumnIndex, "数量列");
                AssertEqual(2, unknownHeader.UniqueNumberCount, "未知表头唯一号数");

                PipeNumberTable headerless = PipeNumberTableParser.ParseText(
                    "ABC-001\nABC-002\n");
                Assert(!headerless.NeedsColumnSelection, "无表头应能按样值自动定位");
                AssertEqual(0, headerless.NumberColumnIndex, "无表头管线号列");
                AssertEqual(2, headerless.DataRowCount, "无表头数据行数");
                AssertEqual("列1", headerless.Headers[0], "无表头合成列名");

                PipeNumberTable titled = PipeNumberTableParser.ParseText(
                    "管线号统计\nPIPE\nABC-001\nABC-002\n");
                Assert(!titled.NeedsColumnSelection, "单列标题行+未知表头应定位");
                AssertEqual(1, titled.HeaderRowIndex, "跳过标题行后取未知表头行");
                AssertEqual("PIPE", titled.Headers[0], "保留未知表头");
                AssertEqual(2, titled.DataRowCount, "标题行和表头行不作为数据");
                AssertEqual("ABC-001", titled.Rows[0].Number, "单列首个数据");
            }));

            cases.Add(new TestCase("T24 统计：进度、净差、匹配率与系列分组", delegate
            {
                var model = new PipeNumberQueryResult();
                model.Rows.Add(ModelRow("4008-HV-CWR-0014", "活动模型", "", "Plant.dgn", 0, 2));
                model.Rows.Add(ModelRow("4008-HV-CWR-0016", "活动模型", "", "Plant.dgn", 0, 3));
                model.Rows.Add(ModelRow("4008-HV-CWS-0001", "参考文件", "A.dgn", "Default", 1, 1));
                model.Rows.Add(ModelRow("MODEL-EXTRA-001", "活动模型", "", "Plant.dgn", 0, 4));

                PipeNumberTable table = PipeNumberTableParser.ParseText(
                    "管线号\n4008-HV-CWR-0014\n4008-HV-CWR-0016\n"
                    + "4008-HV-CWS-0001\n4008-HV-CWR-0020\n4008-HV-CWR-0021\n");
                PipeNumberComparisonResult result = PipeNumberComparisonService.Compare(model, table);
                PipeComparisonStatistics stats = PipeNumberComparisonStatistics.Build(result);

                AssertEqual(5, stats.TableCount, "表格数");
                AssertEqual(4, stats.ModelCount, "模型数");
                AssertEqual(3, stats.BothCount, "匹配数");
                AssertEqual(1, stats.ModelOnlyCount, "模型多数");
                AssertEqual(2, stats.TableOnlyCount, "表格多数");
                AssertEqual(-1, stats.NetDifference, "模型相对表格净差");
                AssertEqual(60.0, Math.Round(stats.MatchRate, 1), "表格覆盖率");
                AssertEqual(75.0, Math.Round(stats.ModelMatchRate, 1), "模型匹配率");
                AssertEqual(6, stats.UnionCount, "统一圆饼分母取已匹配+模型待补+模型多出");
                AssertNear(0.5, stats.BothShare, "匹配占并集比例");
                AssertNear(1.0 / 3.0, stats.TableOnlyShare, "模型待补占并集比例");
                AssertNear(1.0 / 6.0, stats.ModelOnlyShare, "模型多出占并集比例");
                AssertNear(1.0, stats.BothShare + stats.TableOnlyShare + stats.ModelOnlyShare,
                    "三类统一比例合计为 100%");
                AssertEqual("50.0%", stats.BothShareText, "匹配圆饼百分比");
                AssertEqual("33.3%", stats.TableOnlyShareText, "模型待补圆饼百分比");
                AssertEqual("16.7%", stats.ModelOnlyShareText, "模型多出圆饼百分比");
                Assert(stats.Metrics.Any(item => item.Metric == "模型相对表格净差"
                    && item.Value == "-1"), "净差指标");
                Assert(stats.Metrics.Any(item => item.Metric == "匹配率（匹配/表格）"
                    && item.Value == "60.0%"), "匹配率指标");

                AssertEqual(3, stats.Series.Count, "系列数");
                AssertEqual("4008-HV-CWR", stats.Series[0].Series, "缺口最大的系列排第一");
                AssertEqual(4, stats.Series[0].TableCount, "CWR 表格数");
                AssertEqual(2, stats.Series[0].ModelCount, "CWR 模型数");
                AssertEqual(2, stats.Series[0].BothCount, "CWR 匹配数");
                AssertEqual(2, stats.Series[0].TableOnlyCount, "CWR 表格多数");
                AssertEqual("50.0%", stats.Series[0].MatchRateText, "CWR 匹配率");
                AssertEqual("表格还差 2 条", stats.Series[0].GapText, "CWR 缺口说明");
                PipeComparisonSeriesStat extra = stats.Series.First(
                    item => item.Series == "MODEL-EXTRA-001");
                AssertEqual(1, extra.ModelOnlyCount, "模型独有系列");
                AssertEqual(0, extra.TableCount, "模型独有系列表格数");
                AssertEqual("—", extra.MatchRateText, "无表格时匹配率");
                AssertEqual("模型多出 1 条", extra.GapText, "模型独有缺口说明");
                PipeComparisonSeriesStat aligned = stats.Series.First(
                    item => item.Series == "4008-HV-CWS");
                AssertEqual("已对齐", aligned.GapText, "对齐系列说明");
            }));

            cases.Add(new TestCase("T25 统一圆饼比例：并集分母、空数据与单类满圆", delegate
            {
                PipeComparisonStatistics empty = PipeNumberComparisonStatistics.Build(
                    new PipeNumberComparisonResult());
                AssertEqual(0, empty.UnionCount, "空数据并集数");
                AssertNear(0.0, empty.BothShare, "空数据匹配比例");
                AssertNear(0.0, empty.TableOnlyShare, "空数据模型待补比例");
                AssertNear(0.0, empty.ModelOnlyShare, "空数据模型多出比例");
                AssertEqual("0.0%", empty.BothShareText, "空数据圆饼文字");

                // 仅全部匹配：三类计数来自同一并集，单一绿色类别占满整圆。
                var bothOnly = new PipeNumberComparisonResult
                {
                    BothCount = 3,
                    TableUniqueNumberCount = 3,
                    ModelUniqueNumberCount = 3
                };
                PipeComparisonStatistics both = PipeNumberComparisonStatistics.Build(bothOnly);
                AssertEqual(3, both.UnionCount, "全匹配并集数");
                AssertNear(1.0, both.BothShare, "全匹配占满圆");
                AssertNear(0.0, both.TableOnlyShare + both.ModelOnlyShare, "无其他类别");
                AssertEqual("100.0%", both.BothShareText, "全匹配占满圆文字");
                AssertEqual("0.0%", both.TableOnlyShareText, "全匹配无待补文字");
                AssertEqual("0.0%", both.ModelOnlyShareText, "全匹配无多出文字");

                // 仅模型待补：分母不是表格数以外的另一个比例尺，整圆仍是蓝色一类。
                var tableOnly = new PipeNumberComparisonResult
                {
                    TableOnlyCount = 2,
                    TableUniqueNumberCount = 2
                };
                PipeComparisonStatistics pending = PipeNumberComparisonStatistics.Build(tableOnly);
                AssertEqual(2, pending.UnionCount, "仅模型待补并集数");
                AssertNear(1.0, pending.TableOnlyShare, "蓝类占满圆");
                AssertNear(0.0, pending.BothShare + pending.ModelOnlyShare, "无匹配或模型多出");

                var modelOnly = new PipeNumberComparisonResult
                {
                    ModelOnlyCount = 4,
                    ModelUniqueNumberCount = 4
                };
                PipeComparisonStatistics extra = PipeNumberComparisonStatistics.Build(modelOnly);
                AssertEqual(4, extra.UnionCount, "仅模型多出并集数");
                AssertNear(1.0, extra.ModelOnlyShare, "橙类占满圆");
                AssertNear(0.0, extra.BothShare + extra.TableOnlyShare, "无匹配或模型待补");

                // 42/74、25/74、7/74 独立四舍五入会显示 56.8%+33.8%+9.5%=100.1%；
                // 同饼显示用整数余数分配为 56.7%+33.8%+9.5%=100.0%，且不改变原始份额。
                var uneven = new PipeNumberComparisonResult
                {
                    BothCount = 42,
                    TableOnlyCount = 25,
                    ModelOnlyCount = 7,
                    TableUniqueNumberCount = 67,
                    ModelUniqueNumberCount = 49
                };
                PipeComparisonStatistics rounded = PipeNumberComparisonStatistics.Build(uneven);
                AssertEqual(74, rounded.UnionCount, "非整除并集分母");
                AssertEqual("56.7%", rounded.BothShareText, "非整除匹配百分比");
                AssertEqual("33.8%", rounded.TableOnlyShareText, "非整除待补百分比");
                AssertEqual("9.5%", rounded.ModelOnlyShareText, "非整除多出百分比");
            }));

            var pressure = new PipeSyncField("操作压力", "P", true, 1, "MPa(G)");
            var temperature = new PipeSyncField("操作温度", "T", false, 2, "℃");
            var fields = new List<PipeSyncField> { pressure, temperature };
            cases.Add(new TestCase("同步：表压换算、零值保护、只补空值、覆盖", delegate
            {
                var table = PipeNumberTableParser.ParseText("管线号,操作压力(MPa),操作温度\nL-100,0.6,80");
                var target = new PipeSyncTarget { Number = " l-100 ", Id = "A" };
                target.Values["P"] = null;
                target.Values["T"] = 0;
                var rows = PipeSyncPlan.Build(table, fields, new[] { target }, PipeWriteMode.EmptyOnly);
                Assert(rows[0].Allowed && rows[0].Next == 600 && !rows[1].Allowed, "仅补空值");
                rows = PipeSyncPlan.Build(table, fields, new[] { target }, PipeWriteMode.Overwrite);
                Assert(rows[1].Allowed && rows[1].Next == 80, "覆盖已有值");
                PipeSyncPlan.Verify(rows, new[] { target }, false);
                target.Values["P"] = 600;
                target.Values["T"] = 80;
                PipeSyncPlan.Verify(rows, new[] { target }, true);
                ExpectBlocked(() => PipeSyncPlan.Verify(rows, new[] { target }, false));
                target.Id = "B";
                ExpectBlocked(() => PipeSyncPlan.Verify(rows, new[] { target }, true));
            }));
            cases.Add(new TestCase("同步：重号、参考、缺失、空白和非法输入均不可写", delegate
            {
                var table = PipeNumberTableParser.ParseText("管线号,压力,温度\nL-1,1,80\nl-1,2,70\nL-2,1,50\nL-3,1,60\nL-4,,NaN\nL-5,1,60\nL-6,3bar,-300");
                var targets = new List<PipeSyncTarget>();
                foreach (var n in new[] { 1, 2, 2, 3, 4, 6 })
                {
                    var target = new PipeSyncTarget { Number = "L-" + n, Id = targets.Count.ToString(), Block = n == 3 ? "参考" : null };
                    target.Values["P"] = target.Values["T"] = null;
                    targets.Add(target);
                }
                var rows = PipeSyncPlan.Build(table, fields, targets, PipeWriteMode.Overwrite);
                Assert(rows.Count == 12 && !rows.Any(r => r.Allowed || r.Number == "L-5"), "不应产生写入");
                foreach (string status in new[] { "表格重号", "模型重号", "参考", "空白跳过", "数值无效" })
                    Assert(rows.Any(r => r.Status == status), status);
            }));
            cases.Add(new TestCase("同步：拒绝绝压、混用单位、重复映射", delegate
            {
                ExpectBlocked(() => pressure.Validate("操作压力 MPa(a)"));
                ExpectBlocked(() => pressure.Validate("压力 kPa"));
                ExpectBlocked(() => temperature.Validate("操作温度 °F"));
                var table = PipeNumberTableParser.ParseText("管线号,压力\nL-1,1");
                ExpectBlocked(() => PipeSyncPlan.Build(table, new List<PipeSyncField>{pressure, pressure}, new PipeSyncTarget[0], PipeWriteMode.Overwrite));
            }));
            cases.Add(new TestCase("Excel：合并双语表头、筛选行、正常值与设计值、Barg 换算", delegate
            {
                string path = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N") + ".xlsx");
                try
                {
                    CreateTestXlsx(path);
                    using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                    {
                        zip.GetEntry("xl/worksheets/sheet2.xml").Delete();
                        AddZipEntry(zip, "xl/worksheets/sheet2.xml",
                            "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>"
                            + "<row r='1'><c r='A1' t='str'><v>项目标题</v></c></row>"
                            + "<row r='3'><c r='A3' t='str'><v>管道编号</v></c><c r='C3' t='str'><v>Line Identification管道编号</v></c>"
                            + "<c r='O3' t='str'><v>Pressure 压力 BArg</v></c><c r='R3' t='str'><v>Temperature 温度 ℃</v></c>"
                            + "<c r='Z3' t='str'><v>Pressure Test 现场试验</v></c></row>"
                            + "<row r='4'><c r='F4' t='str'><v>Pipe No.</v></c>"
                            + "<c r='O4' t='str'><v>Max. 最大</v></c><c r='P4' t='str'><v>Nor. 正常</v></c><c r='Q4' t='str'><v>Des. 设计</v></c>"
                            + "<c r='R4' t='str'><v>Max.</v></c><c r='S4' t='str'><v>Nor.</v></c><c r='T4' t='str'><v>Des.</v></c>"
                            + "<c r='Z4' t='str'><v>Medium 介质</v></c><c r='AA4' t='str'><v>Press 压力 (Barg)</v></c>"
                            + "<c r='AB4' t='str'><v>Leak.Test 是否泄漏试验</v></c></row>"
                            + "<row r='7'><c r='A7'/><c r='T7'/></row>"
                            + "<row r='8'><c r='A8' t='str'><v>4008-HV-CWR-0014-A1B-150-NI</v></c>"
                            + "<c r='F8'><v>14</v></c><c r='O8'><v>3.6</v></c><c r='P8'><v>3</v></c>"
                            + "<c r='Q8'><v>4.5</v></c><c r='S8'><v>45</v></c><c r='T8'><v>46</v></c>"
                            + "<c r='AA8'><f>1.5*Q8</f><v>6.75</v></c></row>"
                            + "</sheetData><mergeCells><mergeCell ref='A3:A6'/><mergeCell ref='C3:H3'/>"
                            + "<mergeCell ref='O3:Q3'/><mergeCell ref='R3:T3'/><mergeCell ref='Z3:AB3'/></mergeCells></worksheet>");
                    }
                    var table = PipeNumberTableParser.ParseXlsx(path);
                    AssertEqual(8, table.FirstDataRow, "首行");
                    AssertEqual(0, table.NumberColumnIndex, "完整编号 A 列");
                    AssertEqual(1, table.DataRowCount, "子表头不计入数据");
                    AssertEqual("4008-HV-CWR-0014-A1B-150-NI", table.Rows[0].Number, "完整编号");
                    var properties = new[] { "操作压力", "设计压力", "操作温度", "设计温度", "试验压力" };
                    var expected = new[] { 15, 16, 18, 19, 26 };
                    var mapped = new List<PipeSyncField>();
                    var target = new PipeSyncTarget { Number = table.Rows[0].Number, Id = "demo" };
                    for (int i = 0; i < properties.Length; i++)
                    {
                        int column = PipeTableHeaders.UniqueColumn(table.Headers, properties[i]);
                        AssertEqual(expected[i], column, properties[i]);
                        bool isPressure = properties[i].EndsWith("压力");
                        string unit = isPressure ? PipeTableHeaders.SuggestedUnit(table.Headers[column]) : "℃";
                        mapped.Add(new PipeSyncField(properties[i], properties[i], isPressure, column, unit));
                        target.Values[properties[i]] = null;
                    }
                    var plan = PipeSyncPlan.Build(table, mapped, new[] { target }, PipeWriteMode.EmptyOnly);
                    Assert(plan.Select(r => r.Next.Value).SequenceEqual(new double[] { 300, 450, 45, 46, 675 }), "核对转换结果");
                    ExpectBlocked(() => mapped[0].Validate(table.Headers[14]));
                }
                finally { if (File.Exists(path)) File.Delete(path); }
            }));
            cases.Add(new TestCase("单位：bar 需确认表压、拒绝绝压和错配、重名不自动选", delegate
            {
                var bar = new PipeSyncField("操作压力", "P", true, 1, "bar(G)");
                bar.Validate("操作压力 BAr");
                Assert(PipeTableHeaders.SuggestedUnit("压力 BAR") == null, "bar 未注明表压");
                AssertEqual("bar(G)", PipeTableHeaders.SuggestedUnit("压力 Bar (g)"), "表压");
                ExpectBlocked(() => bar.Validate("操作压力 bar(a)"));
                ExpectBlocked(() => bar.Validate("操作压力 mbar"));
                ExpectBlocked(() => pressure.Validate("操作压力 barg"));
                AssertEqual(-1, PipeTableHeaders.UniqueColumn(new[]{"操作压力","正常压力"}, "操作压力"), "歧义列");
            }));
            cases.Add(new TestCase("同步：补零模式保护非零与文字，最大压力独立换算，图号只读", delegate
            {
                var table = PipeNumberTableParser.ParseText("管线号,最大压力 Barg,操作压力 Barg,From 起点,To 终点,P&ID No. P&ID号\nL-100,3.6,3,EQ-01,EQ-02,PID-01");
                var selected = new List<PipeSyncField> {
                    new PipeSyncField("最大压力","MAXIMUM_PRESSURE",true,1,"bar(G)"),
                    new PipeSyncField("操作压力","NORMAL_OPERATING_PRESSURE",true,2,"bar(G)"),
                    new PipeSyncField("起点","FROM_COMPONENT",false,3,"—"),
                    new PipeSyncField("终点","TO_COMPONENT",false,4,"—"),
                    new PipeSyncField("PID图号","PID_DOC_NO",false,5,"—")
                };
                foreach (var f in selected)
                    AssertEqual(f.Column, PipeTableHeaders.UniqueColumn(table.Headers, f.Name), f.Name);
                var t = new PipeSyncTarget { Id = "one", Number = "L-100" };
                t.Values["MAXIMUM_PRESSURE"] = 0;
                t.Values["NORMAL_OPERATING_PRESSURE"] = 22;
                t.TextValues["FROM_COMPONENT"] = null;
                t.TextValues["TO_COMPONENT"] = "0";
                t.TextValues["PID_DOC_NO"] = "PID_DOC_NO";
                var rows = PipeSyncPlan.Build(table, selected, new[]{t}, PipeWriteMode.EmptyOrZero);
                Assert(rows[0].Next == 360 && rows[0].Allowed && !rows[1].Allowed, "只补数值零");
                Assert(rows[2].Allowed && (string)rows[2].NextValue == "EQ-01" && !rows[3].Allowed, "填空、保留文字 0");
                Assert(!rows[4].Allowed && rows[4].NextValue == null, "PID 只读");
                var writes = rows.Where(r => r.Allowed).ToList();
                PipeSyncPlan.Verify(writes, new[]{t}, false);
                t.Values["MAXIMUM_PRESSURE"] = 360;
                t.TextValues["FROM_COMPONENT"] = "EQ-01";
                PipeSyncPlan.Verify(writes, new[]{t}, true);
                t.TextValues["FROM_COMPONENT"] = "changed";
                ExpectBlocked(() => PipeSyncPlan.Verify(writes, new[]{t}, true));
                rows = PipeSyncPlan.Build(table, selected, new[]{t}, PipeWriteMode.Overwrite);
                Assert(rows[2].Allowed && rows[3].Allowed && !rows[4].Allowed, "覆盖不写 PID");
            }));
            cases.Add(new TestCase("同步：只跳过参考管线，混合同号保持锁定，全部参考不生成明细", delegate
            {
                var table = PipeNumberTableParser.ParseText("管线号,操作压力(MPa),操作温度\nL-100,0.6,80\nL-200,0.4,30");
                var active = new PipeSyncTarget { Number = "L-100", Id = "A" };
                active.Values["P"] = active.Values["T"] = null;
                var reference = new PipeSyncTarget { Number = " l-200 ", Id = "R", IsReference = true };
                var targets = new List<PipeSyncTarget> { active, reference };
                var rows = PipeSyncPlan.BuildPreview(table, fields, targets, PipeWriteMode.Overwrite, out int skipped);
                Assert(skipped == 1 && rows.Count == 2 && rows.All(r => r.GroupKey == "L-100" && r.Allowed), "按管线跳过");
                active.IsReference = true;
                ExpectBlocked(() => PipeSyncPlan.Verify(rows, targets, false));
                rows = PipeSyncPlan.BuildPreview(table, fields, targets, PipeWriteMode.Overwrite, out skipped);
                Assert(skipped == 2 && rows.Count == 0, "全部参考");
                active.IsReference = false;
                targets.Add(new PipeSyncTarget { Number = "L-100", Id = "R2", IsReference = true });
                rows = PipeSyncPlan.BuildPreview(table, fields, targets, PipeWriteMode.Overwrite, out skipped);
                Assert(skipped == 1 && rows.Count == 2 && rows.All(r => !r.Allowed && r.Status == "模型重号"), "混合重号");
            }));
            cases.Add(new TestCase("同步：未匹配管线不生成属性明细，对比仍保留表格独有管线", delegate
            {
                var table = PipeNumberTableParser.ParseText("管线号,操作压力(MPa),操作温度\nL-100,1,80\nL-200,2,90\nL-200,3,95");
                var targets = new List<PipeSyncTarget>();
                var rows = PipeSyncPlan.BuildPreview(table, fields, targets, PipeWriteMode.EmptyOnly, out int skipped);
                Assert(rows.Count == 0 && skipped == 0, "全部未匹配时不显示属性，也不计为参考");
                var active = new PipeSyncTarget { Number = "l-100", Id = "A" };
                active.Values["P"] = active.Values["T"] = null;
                targets.Add(active);
                rows = PipeSyncPlan.BuildPreview(table, fields, targets, PipeWriteMode.EmptyOnly, out skipped);
                Assert(rows.Count == 2 && rows.All(r => r.Number == "L-100" && r.Allowed), "仅保留匹配管线");
                var comparison = PipeNumberComparisonService.Compare(new PipeNumberQueryResult(), table);
                Assert(comparison.TableOnlyCount == 2 && table.Rows.Count == 3, "不改变原表和其他页签");
            }));
            return cases;
        }

        private static PipeNumberQueryResult Collect(PipeNumberSource root)
        {
            return new PipeNumberCollector().Build(new List<PipeNumberSource> { root });
        }

        private static void CreateTestXlsx(string path)
        {
            using (FileStream file = File.Create(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                AddZipEntry(zip, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                    + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                    + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                    + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                    + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                    + "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                    + "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>"
                    + "</Types>");
                AddZipEntry(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                    + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                    + "</Relationships>");
                AddZipEntry(zip, "xl/workbook.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" "
                    + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
                    + "<sheets>"
                    + "<sheet name=\"说明\" sheetId=\"1\" r:id=\"rId1\"/>"
                    + "<sheet name=\"管线表\" sheetId=\"2\" r:id=\"rId2\"/>"
                    + "</sheets></workbook>");
                AddZipEntry(zip, "xl/_rels/workbook.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                    + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                    + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>"
                    + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings\" Target=\"sharedStrings.xml\"/>"
                    + "</Relationships>");
                AddZipEntry(zip, "xl/sharedStrings.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"10\" uniqueCount=\"10\">"
                    + "<si><t>说明</t></si>"
                    + "<si><t>这是一份测试工作簿</t></si>"
                    + "<si><t>管线号统计</t></si>"
                    + "<si><t>序号</t></si>"
                    + "<si><t>管线号</t></si>"
                    + "<si><t>数量</t></si>"
                    + "<si><t>1</t></si>"
                    + "<si><t>UT-001</t></si>"
                    + "<si><t>2</t></si>"
                    + "<si><t>UT-002</t></si>"
                    + "</sst>");
                AddZipEntry(zip, "xl/worksheets/sheet1.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                    + "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row>"
                    + "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>1</v></c></row>"
                    + "</sheetData></worksheet>");
                AddZipEntry(zip, "xl/worksheets/sheet2.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                    + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                    + "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>2</v></c></row>"
                    + "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>3</v></c><c r=\"B2\" t=\"s\"><v>4</v></c><c r=\"C2\" t=\"s\"><v>5</v></c></row>"
                    + "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>6</v></c><c r=\"B3\" t=\"s\"><v>7</v></c><c r=\"C3\" t=\"s\"><v>6</v></c></row>"
                    + "<row r=\"4\"><c r=\"A4\" t=\"s\"><v>8</v></c><c r=\"B4\" t=\"s\"><v>9</v></c><c r=\"C4\" t=\"s\"><v>8</v></c></row>"
                    + "</sheetData></worksheet>");
            }
        }

        private static void AddZipEntry(ZipArchive zip, string name, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name);
            using (Stream stream = entry.Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(content);
        }

        private static PipeNumberSource Source(string fileName, string modelName,
            PipeNumberSourceKind kind, int depth)
        {
            string fileIdentity = "C:\\fake\\" + fileName;
            return new PipeNumberSource
            {
                Kind = kind,
                Depth = depth,
                FileIdentity = fileIdentity,
                FileName = fileName,
                ModelName = modelName,
                Identity = PipeNumberIdentity.ForSource(fileIdentity, fileName, modelName)
            };
        }

        private static PipeNumberElement Element(ulong id, string number,
            bool readOnly = false, bool locked = false, string warning = null)
        {
            return new PipeNumberElement
            {
                ElementId = id,
                Number = number,
                IsReadOnly = readOnly,
                IsLocked = locked,
                ReadWarning = warning
            };
        }

        private static PipeNumberRow Find(PipeNumberQueryResult result, string number,
            PipeNumberSourceKind kind)
        {
            PipeNumberRow row = result.Rows.FirstOrDefault(
                item => item.Number == number && item.SourceKind == kind);
            if (row == null)
                throw new Exception("找不到行：" + number + " / " + kind);
            return row;
        }

        private static PipeNumberRow ModelRow(string number, string source,
            string referenceName, string modelName, int depth, int elementCount,
            bool unnumbered = false)
        {
            return new PipeNumberRow
            {
                Number = number,
                Source = source,
                SourceKind = string.Equals(source, PipeNumberText.ReferencedSource,
                    StringComparison.Ordinal)
                    ? PipeNumberSourceKind.Referenced
                    : PipeNumberSourceKind.Active,
                ReferenceName = referenceName,
                ModelName = modelName,
                Depth = depth,
                Status = "正常",
                ElementCount = elementCount,
                IsUnnumbered = unnumbered
            };
        }

        private static PipeNumberComparisonRow FindComparison(
            PipeNumberComparisonResult result, string number)
        {
            PipeNumberComparisonRow row = result.Rows.FirstOrDefault(
                item => string.Equals(item.Number, number, StringComparison.Ordinal));
            if (row == null) throw new Exception("找不到对比行：" + number);
            return row;
        }

        private static void ExpectBlocked(Action action)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("应阻止此操作");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(what + "：期望 [" + expected + "]，实际 [" + actual + "]");
        }

        private static void AssertNear(double expected, double actual, string what)
        {
            if (Math.Abs(expected - actual) > 1e-9)
                throw new Exception(what + "：期望约 [" + expected + "]，实际 [" + actual + "]");
        }

        private sealed class TestCase
        {
            internal TestCase(string name, Action body)
            {
                Name = name;
                Body = body;
            }

            internal string Name { get; private set; }
            internal Action Body { get; private set; }
        }
    }
}
