using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelSectionProbe
{
    /// <summary>统一管夹入口的九种构件。A1 另有开口方向调整阶段。</summary>
    internal enum PipeClampKind
    {
        A2StandardTwoBolt=0,
        E1Guide=1,
        K1Limit=2,
        T4Insulated=3,
        A1UBolt=4,
        A22ColdTwoBolt=5,
        A24ColdFourBolt=6,
        L2ColdShoe=7,
        U3BearingUBolt=8, J3Saddle=9
    }

    /// <summary>一种管夹的元数据：下拉标签、清单类型名与 ASCII 代号、组合单元名。</summary>
    internal sealed class PipeClampType
    {
        internal PipeClampKind Kind;
        /// <summary>图纸编号前缀。</summary>
        internal string Code;
        /// <summary>下拉框里的标签。</summary>
        internal string Label;
        /// <summary>写入 <c>PipeSupportComponents</c> 的中文类型名。</summary>
        internal string SupportType;
        /// <summary>ASCII 代号，只用于 ItemType 命名。</summary>
        internal string SupportCode;
        internal string CellName;
        /// <summary>面板顶部的说明文字。</summary>
        internal string Hint;
    }

    /// <summary>
    /// 九种管夹的注册表。首页只有一个“放置管夹”入口，进入后由本表驱动下拉切换。
    /// 纯数据，不引用 Bentley API。
    /// </summary>
    internal static class PipeClampCatalog
    {
        private static readonly PipeClampType[] Types={
            new PipeClampType {
                Kind=PipeClampKind.A2StandardTwoBolt,Code="A2",
                Label="A2 标准型 2 螺栓管夹（DN15~750）",
                SupportType="A2-[标准型2螺栓管夹]",SupportCode="STD_2BOLT_CLAMP",
                CellName="STD_2BOLT_CLAMP",
                Hint="点选管道或直线，在点击处沿其轴线生成管夹。管道自动读公称直径与保温厚度；"+
                    "选中直线或读不到管道属性时，改用面板输入的管径与保温厚度建模。" },
            new PipeClampType {
                Kind=PipeClampKind.E1Guide,Code="E1",
                Label="E1 不保温管导向架（DN15~900）",
                SupportType=E1GuideCatalog.SupportType,SupportCode=E1GuideCatalog.SupportCode,
                CellName="E1_RACK",
                Hint="点选管道或直线，在点击处沿其轴线生成两根镜像竖直构件。点取 OpenPlant 直管时"+
                    "读取其 EC 管径；点取普通直线或多段线时使用页面所选 DN。" },
            new PipeClampType {
                Kind=PipeClampKind.K1Limit,Code="K1",
                Label="K1 不保温管限位架（1/2″~36″）",
                SupportType=K1LimitCatalog.SupportType,SupportCode=K1LimitCatalog.SupportCode,
                CellName=K1LimitCatalog.CellName,
                Hint="点选一根水平管道或直线，在点击处生成两组一前一后的限位块，中间夹住已有钢构"+
                    "（间距 W 由面板输入）。子项按 DN 自动选，可改。" },
            new PipeClampType {
                Kind=PipeClampKind.T4Insulated,Code="T4",
                Label="T4 高温隔热限位管托（DN15~600）",
                SupportType=T4ShoeCatalog.SupportType,SupportCode=T4ShoeCatalog.SupportCode,
                CellName=T4ShoeCatalog.CellName,
                Hint="点选一条管道轴线，在点击处生成高温隔热限位管托：上下两片包保温层的筒形承重板"+
                    "（对开 45°）。DN50 及以下为底板加中央纵向腹板，DN80 及以上另加弧顶横向支撑。H 由隔热层厚度 B 查表。" },
            new PipeClampType {
                Kind=PipeClampKind.A1UBolt,Code="A1",
                Label="A1 U 型管卡（DN15~900）",
                SupportType=A1ClampCatalog.SupportType,SupportCode=A1ClampCatalog.SupportCode,
                CellName=A1ClampCatalog.CellName,
                Hint="先点取管道或辅助线确定管中心，再移动光标在管道径向平面内调整开口方向；左键锁定后可确认生成。" },
            new PipeClampType {
                Kind=PipeClampKind.A22ColdTwoBolt,Code="A22",
                Label="A22 保冷管用 2 螺栓管夹（DN15~900）",
                SupportType=A22ClampCatalog.SupportType,SupportCode=A22ClampCatalog.SupportCode,
                CellName=A22ClampCatalog.CellName,
                Hint="按管道外径、承重板厚与保冷厚度计算 A；按 A 查表 1，生成上下两片对合管夹、法兰耳板和两套紧固件。" },
            new PipeClampType {
                Kind=PipeClampKind.A24ColdFourBolt,Code="A24",
                Label="A24 保冷管用 4 螺栓管夹（DN15~900）",
                SupportType=A24ClampCatalog.SupportType,SupportCode=A24ClampCatalog.SupportCode,
                CellName=A24ClampCatalog.CellName,
                Hint="与 A22 共用承重环和过渡圆角；每侧两套紧固件，孔距 F 按 A 查表，两端法兰各延长 F。" },
            new PipeClampType {
                Kind=PipeClampKind.L2ColdShoe,Code="L2",
                Label="L2 最小长度保冷管托（DN15~600）",
                SupportType=L2ShoeCatalog.SupportType,SupportCode=L2ShoeCatalog.SupportCode,
                CellName=L2ShoeCatalog.CellName,
                Hint="保冷厚度查 H，DN 查最小长度 L、孔组距 F、端距 E 与板厚；与 T4 共用对开承重板、耳板和底座几何。" },
            new PipeClampType {
                Kind=PipeClampKind.U3BearingUBolt,Code="U3",
                Label="U3 带承重块的U形螺栓（1/2″~6″）",
                SupportType=U3ClampCatalog.SupportType,SupportCode=U3ClampCatalog.CellName,
                CellName=U3ClampCatalog.CellName,
                Hint="点取立管或竖直辅助线，调整开口方向；承重块长边沿立管焊接，钢构另行提供。" },
            new PipeClampType {
                Kind=PipeClampKind.J3Saddle,Code="J3",Label="J3 大管焊接式管托（DN650～2000）",
                SupportType=J3Catalog.SupportType,SupportCode=J3Catalog.CellName,CellName=J3Catalog.CellName,
                Hint="按保温厚度推荐 H、按轴向位移推荐 L。手动 L 超过 600 mm 时使用双腹板。" }
        };

        internal static PipeClampType[] All { get { return Types; } }

        internal static PipeClampType Type(PipeClampKind kind)
        {
            var found=Types.FirstOrDefault(x=>x.Kind==kind);
            if(found==null) throw new InvalidOperationException("未知的管夹种类。");
            return found;
        }

        internal static PipeClampType Default { get { return Types[0]; } }

        /// <summary>
        /// “按外径选择管夹”下拉项：标准钢管外径 ∪ 常见塑料管外径。
        /// 勾选后不再读取管道外径，DN 按最接近的钢管外径匹配。
        /// </summary>
        private static readonly double[] PlasticOutsideChoices=
            {63,75,90,110,125,160,200,225,250,280,315,355,400,450,500,560,630,710,800};
        internal static readonly double[] OutsideChoices=BuildOutsideChoices();
        private static double[] BuildOutsideChoices()
        {
            return E1GuideCatalog.OutsideValues.Concat(PlasticOutsideChoices).Concat(J3Catalog.Rows.Select(r=>r.Od))
                .Distinct().OrderBy(x=>x).ToArray();
        }

        /// <summary>
        /// 按外径匹配当前管夹类型可用的 DN：比较各规格的钢管外径，取最接近的一档。
        /// 偏差超过 max(10 mm, 外径×10%) 时返回 null，避免把 DN600 硬套到 DN900 的外径上。
        /// </summary>
        internal static double SteelOutside(int dn)
        {
            var row=A1ClampCatalog.All.FirstOrDefault(x=>x.Dn==dn);
            return row!=null?row.OutsideMm:E1GuideCatalog.Outside(dn);
        }

        internal static int? MatchDnByOutside(PipeClampKind kind,double outsideMm)
        {
            if(double.IsNaN(outsideMm) || double.IsInfinity(outsideMm) || outsideMm<=0.0) return null;
            List<KeyValuePair<int,double>> candidates=new List<KeyValuePair<int,double>>();
            switch(kind)
            {
                case PipeClampKind.A1UBolt:
                    foreach(var row in A1ClampCatalog.All) candidates.Add(new KeyValuePair<int,double>(row.Dn,row.OutsideMm));
                    break;
                case PipeClampKind.J3Saddle:
                    foreach(var row in J3Catalog.Rows) candidates.Add(new KeyValuePair<int,double>(row.Dn,row.Od));
                    break;
                case PipeClampKind.U3BearingUBolt:
                    foreach(var row in U3ClampCatalog.Rows) candidates.Add(new KeyValuePair<int,double>(row.Dn,row.OutsideMm));
                    break;
                case PipeClampKind.A2StandardTwoBolt:
                    foreach(var row in A2ClampCatalog.All)
                        candidates.Add(new KeyValuePair<int,double>(row.Dn,SteelOutside(row.Dn)));
                    break;
                case PipeClampKind.A22ColdTwoBolt:
                case PipeClampKind.A24ColdFourBolt:
                case PipeClampKind.E1Guide:
                    for(int i=0;i<E1GuideCatalog.Dns.Length;i++)
                        candidates.Add(new KeyValuePair<int,double>(E1GuideCatalog.Dns[i],E1GuideCatalog.Outside(E1GuideCatalog.Dns[i])));
                    break;
                case PipeClampKind.K1Limit:
                    foreach(int dn in K1LimitCatalog.DnChoices)
                        candidates.Add(new KeyValuePair<int,double>(dn,K1LimitCatalog.Od(dn)));
                    break;
                case PipeClampKind.T4Insulated:
                    foreach(int dn in T4ShoeCatalog.DnChoices)
                        candidates.Add(new KeyValuePair<int,double>(dn,T4ShoeCatalog.Require(dn).OutsideMm));
                    break;
                case PipeClampKind.L2ColdShoe:
                    foreach(int dn in L2ShoeCatalog.DnChoices)
                        candidates.Add(new KeyValuePair<int,double>(dn,T4ShoeCatalog.Require(dn).OutsideMm));
                    break;
                default: return null;
            }
            int best=0;
            double error=double.MaxValue;
            foreach(var candidate in candidates)
            {
                double difference=Math.Abs(candidate.Value-outsideMm);
                if(difference<error) { error=difference; best=candidate.Key; }
            }
            return best>0 && error<=Math.Max(10.0,outsideMm*0.10)?(int?)best:null;
        }

        /// <summary>
        /// 按管夹类型把管道原始公称直径匹配成实际采用的 DN，必须与各 Calculator 的选型规则一致。
        /// 塑料管的 <c>NOMINAL_DIAMETER</c> 可能是外径（如 110），确认时需要按同一规则复核，
        /// 不能直接拿原始值和构件 DN 比。
        /// </summary>
        internal static int? MatchPipeDn(PipeClampKind kind,double nominalMm)
        {
            switch(kind)
            {
                case PipeClampKind.J3Saddle: return J3Catalog.Match(nominalMm);
                case PipeClampKind.A1UBolt:
                case PipeClampKind.U3BearingUBolt: return A1ClampCatalog.MatchDn(nominalMm);
                case PipeClampKind.A2StandardTwoBolt: return A2ClampCatalog.MatchDn(nominalMm);
                case PipeClampKind.A22ColdTwoBolt:
                case PipeClampKind.A24ColdFourBolt: return A22ClampCatalog.MatchDn(nominalMm);
                case PipeClampKind.E1Guide: return E1GuideCatalog.MatchDn(nominalMm);
                case PipeClampKind.K1Limit: return K1LimitCatalog.MatchDn(nominalMm);
                case PipeClampKind.T4Insulated:
                case PipeClampKind.L2ColdShoe: return T4ShoeCatalog.MatchDn(nominalMm);
                default: return null;
            }
        }
    }
}
