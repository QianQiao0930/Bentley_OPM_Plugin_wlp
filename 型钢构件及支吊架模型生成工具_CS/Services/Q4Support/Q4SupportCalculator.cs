using System;
using System.Globalization;
namespace SteelSectionProbe
{
    internal static class Q4SupportCalculator
    {
        internal static Q4SupportPlan Calculate(int type,string item,int smallDn,int bigDn,double h,double l,
            bool mirror,string pipe,double? outside=null,double? insulation=null)
        {
            if(type<1||type>6)throw new InvalidOperationException("Q4 类型须为 1～6。");
            if(Array.IndexOf(Q4SupportCatalog.SmallDns,smallDn)<0||bigDn<=smallDn)
                throw new InvalidOperationException("Q4 小管须为 DN15～50 且小于支撑大管。");
            if(!(h>0 && h<=1000))throw new InvalidOperationException("Q4 高度 H 须大于 0 且不超过 1000 mm。");
            double load=Q4SupportCatalog.Load(item,l);
            var clamp=A1ClampCalculator.Calculate(bigDn,false,null,0,pipe);
            var big=clamp.Row;
            double radius=A1ClampCatalog.Require(smallDn).OutsideMm/2.0;
            if(insulation.GetValueOrDefault()!=0 || (outside.HasValue && !(Math.Abs(outside.Value-big.OutsideMm)<=2)))
                throw new InvalidOperationException("请选择无保温且外径与标准管卡相符的水平大管。");
            string name=Q1SupportCatalog.ProfileName(item);
            var profile=ProfileLookup.Profile(RuntimeData.Families,"equal_angle",name);
            if(profile==null)throw new InvalidOperationException("型钢目录缺少 "+name);
            double b=profile.Dimensions["B"],t=profile.Dimensions["t"];
            bool above=type<=3, left=type%3!=1, right=type%3!=2;
            double x=big.OutsideMm/2.0+Q1SupportCatalog.PipeWallGapMm;
            Q2SupportCalculator.Mount(clamp,t,false,false,x);
            double hole=big.C/2.0, end=hole+50;
            // H 至横角钢上表面。上置时立件止于翼缘底，下置时止于顶面。
            double top=above?h:-h, joint=above?top-t:top;
            if(Math.Abs(joint)<=hole+(big.Bolt+2)/2.0 || (left && h<=big.OutsideMm/2.0+(above?b:2*radius)))
                throw new InvalidOperationException("H 太小，横梁或小管与主管安装区重叠。");
            if(l<=radius)throw new InvalidOperationException("L 太小，小管与竖角钢侧边没有净距。");
            // L 从竖角钢相应外边量起，150 从小管外壁量起。
            double reach=l+radius+150, start=x-(left?reach:15), finish=x+b+(right?reach:15);
            string dims=h.ToString("0.###",CultureInfo.InvariantCulture)+"-"+l.ToString("0.###",CultureInfo.InvariantCulture);
            return new Q4SupportPlan {
                BigClamp=clamp,ProfileName=name,Section=Q1SupportCatalog.Section(item),PipeNumber=pipe??"",Mirrored=mirror,
                Number="Q4-"+type+"-"+item+"-DN"+bigDn+"-DN"+smallDn+"-"+dims,
                Specification="类型 "+type+" · "+Q1SupportCatalog.Section(item)+" · H="+h+" · L="+l+" mm · "+load+" kN"+(mirror?" · 镜像":""),
                LoadKn=load,Size=b,Thickness=t,PostX=x,PostBottom=above?-end:joint,PostLength=end+Math.Abs(joint),
                BeamStart=start,BeamLength=finish-start,BeamTop=top,HoleOffset=hole,HoleRadius=(big.Bolt+2)/2.0
            };
        }
    }
}
