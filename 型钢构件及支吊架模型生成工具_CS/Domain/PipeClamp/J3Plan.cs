using System;
using System.Globalization;
using System.Linq;

namespace SteelSectionProbe
{
    // 配方保存输入与实际 L，表3～5 派生尺寸单位均为 mm。
    internal sealed class J3Plan
    {
        internal int Dn;
        internal double OutsideMm, InsulationMm, DisplacementMm, LengthMm;
        internal string Material, PipeNumber;
        internal J3Catalog.Row Row => J3Catalog.Rows.Single(r=>r.Dn==Dn);
        internal double Height => InsulationMm<=125?150:InsulationMm<=175?200:InsulationMm<=225?250:InsulationMm<=275?300:350;
        internal double Recommended => DisplacementMm<=100?300:DisplacementMm<=150?450:600;
        internal double C => Math.Max(Row.Nps<=68?450:600,LengthMm);
        internal double Radius => OutsideMm/2+Row.Pad;
        internal double[] WebCenters => LengthMm<=600?new[]{0d}:new[]{100-LengthMm/2,LengthMm/2-100};
        internal double[] RibCenters
        {
            get
            {
                double a=Row.A/2.0,b=a+Row.B;
                return Row.B==0?new[]{-a,a}:new[]{-b,-a,a,b};
            }
        }
        internal string Number => string.Format(CultureInfo.InvariantCulture,"J3-{0}-{1}-{2}-{3}",Dn,Height,LengthMm,Material);

        internal void Validate()
        {
            if(!J3Catalog.Match(Dn).HasValue) throw new InvalidOperationException("J3 仅支持表列 DN650～DN2000。");
            if(!(InsulationMm>=0 && InsulationMm<=325)) throw new InvalidOperationException("保温厚度范围为 0～325 mm。");
            if(!(DisplacementMm>=0 && DisplacementMm<=200)) throw new InvalidOperationException("位移范围为 0～200 mm，超出时需另行设计偏安装。");
            if(!(LengthMm>=300 && LengthMm<double.PositiveInfinity)) throw new InvalidOperationException("J3 底板长度 L 至少为 300 mm。");
            if(!J3Catalog.Materials.Contains(Material)) throw new InvalidOperationException("请选择 J3 材料代码。");
            if(!(Math.Abs(OutsideMm-Row.Od)<=Row.Od*0.1))
                throw new InvalidOperationException("J3 管道外径与所选 DN 不匹配，请核对管径。");
            if(!(Row.W/2.0-50<Radius*Math.Sin(66*Math.PI/180)))
                throw new InvalidOperationException("管道外径不足以覆盖 J3 腹板，请核对规格。");
        }
    }
}
