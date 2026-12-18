using System;
using System.Linq;

namespace SteelSectionProbe
{
    // HG/T 21629 图 C.9-3 表1，单位 mm，B=0 表示无外侧立板。
    internal static class J3Catalog
    {
        internal const string CellName="J3_WELDED_SADDLE", SupportType="J3-[大管焊接式管托]";
        /// <summary>J3 钢件颜色：与 E1 导向架型钢一致的 MicroStation 7 号天蓝色。</summary>
        internal const uint SteelColor=7;
        internal static readonly string[] Materials={"C1","C2","L","A1","A2","S","S1"};
        internal sealed class Row
        {
            internal readonly int Dn,Nps,W,A,B,Base,Web,Rib,Pad;
            internal readonly double Od;
            internal Row(int dn,int nps,double od,int w,int a,int b,int bottom,int web,int rib,int pad)
            {
                Dn=dn; Nps=nps; Od=od; W=w; A=a; B=b;
                Base=bottom; Web=web; Rib=rib; Pad=pad;
            }
        }
        internal static readonly Row[] Rows={
            new Row(650, 26, 660.0, 660, 330, 0, 16, 12, 12, 10),
            new Row(700, 28, 711.0, 700, 350, 0, 16, 12, 12, 10),
            new Row(750, 30, 762.0, 750, 380, 0, 16, 12, 12, 10),
            new Row(800, 32, 813.0, 800, 400, 0, 16, 12, 12, 10),
            new Row(850, 34, 864.0, 840, 430, 0, 16, 12, 12, 10),
            new Row(900, 36, 914.0, 870, 450, 0, 16, 12, 12, 10),
            new Row(950, 38, 965.0, 920, 470, 0, 16, 12, 12, 10),
            new Row(1000, 40, 1016.0, 960, 210, 220, 20, 14, 14, 10),
            new Row(1100, 44, 1118.0, 1050, 260, 230, 20, 14, 14, 10),
            new Row(1200, 48, 1220.0, 1140, 330, 240, 20, 14, 14, 10),
            new Row(1300, 52, 1321.0, 1220, 400, 250, 20, 14, 14, 10),
            new Row(1400, 56, 1422.0, 1310, 460, 260, 20, 14, 14, 10),
            new Row(1500, 60, 1524.0, 1400, 470, 300, 20, 16, 16, 12),
            new Row(1600, 64, 1626.0, 1480, 510, 320, 20, 16, 16, 12),
            new Row(1700, 68, 1727.0, 1570, 570, 340, 20, 16, 16, 12),
            new Row(1800, 72, 1829.0, 1660, 610, 360, 20, 16, 16, 12),
            new Row(1900, 76, 1930.0, 1740, 650, 380, 20, 16, 16, 12),
            new Row(2000, 80, 2032.0, 1830, 660, 420, 20, 16, 16, 12),
        };
        internal static int? Match(double dn) => Rows.FirstOrDefault(r=>Math.Abs(r.Dn-dn)<0.01)?.Dn;
    }
}
