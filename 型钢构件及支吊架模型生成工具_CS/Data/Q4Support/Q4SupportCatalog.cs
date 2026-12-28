using System;
namespace SteelSectionProbe
{
    internal static class Q4SupportCatalog
    {
        internal const string CellName="Q4_ANGLE_SMALL_PIPE_SUPPORT";
        internal const string SupportType="Q4-[大管用角钢支撑小管]";
        internal static readonly int[] SmallDns={15,20,25,32,40,50};
        internal static double Load(string item,double l)
        {
            if(!(l>0 && l<=500))throw new InvalidOperationException("Q4 伸距 L 须大于 0 且不超过 500 mm。");
            if(item=="C")return l<=250?1.6:1;
            if(item!="A" && item!="B")throw new InvalidOperationException("Q4 子项须为 A、B 或 C。");
            if(l>250)throw new InvalidOperationException("Q4 伸距超过 250 mm 时只能选 C。");
            return item=="A"?.15:.7;
        }
    }
}
