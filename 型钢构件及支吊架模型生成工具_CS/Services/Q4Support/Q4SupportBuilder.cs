using System;
using System.Collections.Generic;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.Elements;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET;
namespace SteelSectionProbe
{
    internal static class Q4SupportBuilder
    {
        internal static List<Element> Build(Q4SupportPlan p,DPoint3d center,DVector3d axis)
        {
            var model=Session.Instance.GetActiveDgnModel();
            if(model==null||!model.Is3d)throw new InvalidOperationException("Q4需要三维模型。");
            double scale=model.GetModelInfo().UorPerMeter/1000;
            double[] xx,yy,zz;Q2SupportCalculator.Axes(new[]{axis.X,axis.Y,axis.Z},false,p.Mirrored,out xx,out yy,out zz);
            var x=new DVector3d(xx[0],xx[1],xx[2]);var y=new DVector3d(yy[0],yy[1],yy[2]);var z=new DVector3d(zz[0],zz[1],zz[2]);
            Func<double,double,double,DPoint3d> point=(a,b,c)=>new DPoint3d(center.X+scale*(a*x.X+b*y.X+c*z.X),
                center.Y+scale*(a*x.Y+b*y.Y+c*z.Y),center.Z+scale*(a*x.Z+b*y.Z+c*z.Z));
            var down=new DVector3d(-z.X,-z.Y,-z.Z);
            var mode=ProfileLookup.Mode(RuntimeData.Families,"equal_angle",p.ProfileName,"outer_corner");
            var post=SteelMemberFactory.AlongAxisBody(mode,point(p.PostX,p.PostBackY,p.PostBottom),scale,x,y,z,p.PostLength);
            var holes=new List<SolidKernelEntity>();
            foreach(double h in new[]{-p.HoleOffset,p.HoleOffset})
                holes.Add(SolidPrimitiveFactory.Cylinder(point(p.PostX-2,0,h),point(p.PostX+p.Thickness+2,0,h),p.HoleRadius*scale));
            SolidPrimitiveFactory.Subtract(ref post,holes,"Q4 竖角钢管卡通孔");
            var beam=SteelMemberFactory.AlongAxisBody(mode,point(p.BeamStart,p.BeamBackY,p.BeamTop),
                scale,y,down,x,p.BeamLength);
            var parts=new List<Element>{SolidPrimitiveFactory.Element(post,SupportSteelAppearance.Color),
                SolidPrimitiveFactory.Element(beam,SupportSteelAppearance.Color)};
            // 管轴为 y，管卡开口沿镜像后的 x，两腿对应竖角钢上下孔。
            p.BigClamp.AngleDeg=A1ClampCalculator.AngleFromCursor(yy,xx);
            parts.AddRange(A1ClampBuilder.Build(p.BigClamp,center,y));
            return parts;
        }
    }
}
