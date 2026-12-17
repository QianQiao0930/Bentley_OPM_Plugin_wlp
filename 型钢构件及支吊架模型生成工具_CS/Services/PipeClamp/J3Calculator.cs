using System;

namespace SteelSectionProbe
{
    internal static class J3Calculator
    {
        internal static J3Plan Calculate(int fallbackDn,double? nominal,double? outside,double insulation,
            double displacement,double? length,string material,string pipeNumber)
        {
            int dn=nominal.HasValue?(J3Catalog.Match(nominal.Value)??0):fallbackDn;
            if(!J3Catalog.Match(dn).HasValue)
                throw new InvalidOperationException("J3 仅支持表列 DN650～DN2000，请核对公称直径。");
            var plan=new J3Plan { Dn=dn, InsulationMm=insulation, DisplacementMm=displacement,
                Material=material, PipeNumber=pipeNumber??"" };
            plan.OutsideMm=outside??plan.Row.Od;
            plan.LengthMm=length??plan.Recommended;
            plan.Validate();
            return plan;
        }
    }
}
