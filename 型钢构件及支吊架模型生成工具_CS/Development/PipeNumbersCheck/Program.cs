using System;
using System.Collections.Generic;
using System.Globalization;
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

            return cases;
        }

        private static PipeNumberQueryResult Collect(PipeNumberSource root)
        {
            return new PipeNumberCollector().Build(new List<PipeNumberSource> { root });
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

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(what + "：期望 [" + expected + "]，实际 [" + actual + "]");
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
