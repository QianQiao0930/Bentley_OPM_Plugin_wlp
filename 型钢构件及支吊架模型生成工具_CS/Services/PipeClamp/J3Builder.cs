using System;
using System.Collections.Generic;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.Elements;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET;
using Solid = SteelSectionProbe.SolidPrimitiveFactory;

namespace SteelSectionProbe
{
    // 移植 j3_saddle.py。原点为管轴点，X 沿管轴，Z 向上，尺寸为 mm。
    internal static class J3Builder
    {
        internal static List<Element> Build(J3Plan p,DPoint3d center,DVector3d axis)
        {
            p.Validate();
            var model=Session.Instance.GetActiveDgnModel();
            if(model==null || !model.Is3d) throw new InvalidOperationException("J3 需要三维模型。");
            var f=new PipeClampFrame(center,model.GetModelInfo().UorPerMeter/1000,axis.X,axis.Y,axis.Z);
            var parts=new List<Element>();
            var r=p.Row;
            double x=p.LengthMm/2,y=r.W/2.0,z=-p.Radius-p.Height,top=z+r.Base;
            var bottom=Solid.PolygonPrism(new[]{f.Point(-x,-y,z),f.Point(x,-y,z),
                f.Point(x,y,z),f.Point(-x,y,z)},f.Direction(0,0,r.Base));
            parts.Add(Solid.Element(bottom,SupportSteelAppearance.Color));

            // 132° 真圆弧垫板，排气孔穿透垫板。单腹板时按原脚本继续下切 12 mm。
            double half=66*Math.PI/180;
            DPoint3d Edge(double radius,double angle) =>
                f.Point(-p.C/2,radius*Math.Sin(angle),-radius*Math.Cos(angle));
            double ro=p.Radius,ri=p.OutsideMm/2;
            var profile=CurveVector.Create(CurveVector.BoundaryType.Outer);
            Arc(profile,Edge(ro,-half),Edge(ro,0),Edge(ro,half));
            Line(profile,Edge(ro,half),Edge(ri,half));
            Arc(profile,Edge(ri,half),Edge(ri,0),Edge(ri,-half));
            Line(profile,Edge(ri,-half),Edge(ro,-half));
            var pad=Solid.Prism(profile,Edge(ro,-half),f.Direction(p.C,0,0));
            Vent(ref pad,f,p);
            parts.Add(Solid.Element(pad,SupportSteelAppearance.Color));

            // 立板贯通，横向腹板按立板边界分段，避免重叠体积。
            foreach(double u in p.RibCenters)
                parts.Add(Solid.Element(Plate(f,ro,top,0,p.LengthMm-50,u-r.Rib/2.0,u+r.Rib/2.0),SupportSteelAppearance.Color));
            foreach(double station in p.WebCenters)
            {
                double left=50-y;
                foreach(double u in p.RibCenters)
                {
                    double right=u-r.Rib/2.0;
                    var web=Plate(f,ro,top,station,r.Web,left,right);
                    if(station==0 && left<0 && right>0) Vent(ref web,f,p);
                    parts.Add(Solid.Element(web,SupportSteelAppearance.Color));
                    left=u+r.Rib/2.0;
                }
                parts.Add(Solid.Element(Plate(f,ro,top,station,r.Web,left,y-50),SupportSteelAppearance.Color));
            }
            foreach(int side in new[]{-1,1})
                foreach(int end in new[]{-1,1})
                    parts.Add(Solid.Element(Hook(f,ro,end*(p.C/2-100),side),SupportSteelAppearance.Color));
            return parts;
        }

        private static void Vent(ref SolidKernelEntity body,PipeClampFrame f,J3Plan p)
        {
            var hole=Solid.Cylinder(f.Point(0,0,-p.Radius-12),f.Point(0,0,2-p.OutsideMm/2),3*f.Scale);
            Solid.Subtract(ref body,new[]{hole},"J3 Φ6 排气孔");
        }

        private static SolidKernelEntity Plate(PipeClampFrame f,double radius,double z,
            double station,double length,double left,double right)
        {
            double x=station-length/2;
            DPoint3d Upper(double y) => f.Point(x,y,-Math.Sqrt(radius*radius-y*y));
            var profile=CurveVector.Create(CurveVector.BoundaryType.Outer);
            var a=f.Point(x,left,z);
            var b=f.Point(x,right,z);
            Line(profile,a,b);
            Line(profile,b,Upper(right));
            Arc(profile,Upper(right),Upper((left+right)/2),Upper(left));
            Line(profile,Upper(left),a);
            return Solid.Prism(profile,a,f.Direction(length,0,0));
        }

        private static void Line(CurveVector profile,DPoint3d a,DPoint3d b)
        { profile.Add(CurvePrimitive.CreateLine(new DSegment3d(a,b))); }

        private static void Arc(CurveVector profile,DPoint3d a,DPoint3d mid,DPoint3d b)
        {
            DEllipse3d arc;
            if(!DEllipse3d.TryCircularArcFromStartMiddleEnd(a,mid,b,out arc))
                throw new InvalidOperationException("J3 圆弧构造失败。");
            profile.Add(CurvePrimitive.CreateArc(arc));
        }

        // 原脚本的示意吊钩，非下料尺寸。贴弧段 36、弯曲半径 13、回折 164°、尾段 24。
        private static SolidKernelEntity Hook(PipeClampFrame f,double radius,double x,int side)
        {
            double r=radius+6,beta=24*Math.PI/180+15/r,start=beta+36/r;
            DPoint3d Root(double t) => f.Point(x,side*r*Math.Cos(t),-r*Math.Sin(t));
            double cy=(r+13)*Math.Cos(beta),cz=-(r+13)*Math.Sin(beta);
            double first=Math.PI-beta,last=first-164*Math.PI/180;
            DPoint3d Bend(double t,double tail=0) => f.Point(x,
                side*(cy+13*Math.Cos(t)+tail*Math.Sin(t)),cz+13*Math.Sin(t)-tail*Math.Cos(t));
            return Solid.RoundPath(Root(start),f.Direction(0,side*Math.Sin(start),Math.Cos(start)),6*f.Scale,
                new[]{SolidPathSegment.Arc(Root(start),Root((start+beta)/2),Root(beta)),
                    SolidPathSegment.Arc(Root(beta),Bend((first+last)/2),Bend(last)),
                    SolidPathSegment.Line(Bend(last),Bend(last,24))});
        }
    }
}
