namespace SteelSectionProbe
{
    internal sealed class Q4SupportPlan
    {
        internal string ProfileName, Section, Number, Specification, PipeNumber;
        internal bool Mirrored;
        internal A1ClampPlan BigClamp;
        internal double LoadKn, Size, Thickness, PostX, PostBottom, PostLength;
        // 下置横担与立杆背面齐平，上置横担下垂肢须避开立杆。
        internal double PostBackY { get { return -Size/2; } }
        internal double BeamBackY { get { return BeamTop>0 ? PostBackY-Thickness : PostBackY; } }
        internal double BeamStart, BeamLength, BeamTop, HoleOffset, HoleRadius;
    }
}
