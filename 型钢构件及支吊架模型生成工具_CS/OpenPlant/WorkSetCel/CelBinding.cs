namespace SteelSectionProbe.WorkSetCel
{
    internal sealed class CelBinding
    {
        private readonly string title;
        internal string Field { get; }
        internal string Guide { get; }
        internal string[] Libraries { get; }

        private CelBinding(string title, string field, string guide, params string[] libraries)
        {
            this.title = title;
            Field = field;
            Guide = guide;
            Libraries = libraries;
        }

        public override string ToString() => title;

        private static CelBinding Valve(string title, string library, string guide = "按原生阀体中心、阀杆方向及两端密封面对齐。法兰阀门通常在 VALVFL 表。")
            => new CelBinding(title, "SSP_VALVE_CELL_NAME", guide, library, "LocalValves.cel");

        internal static readonly CelBinding Relief = Valve("泄放阀 · RELIEF_VALVE", "LocalReliefValves.cel",
            "阀门类 → 泄放阀。原点为两端口轴线交点，主端沿 +X 指向交点。核对侧出口方向及两段中心距。规格表 VLVRELFL / VLVRELSC。");
        internal static readonly CelBinding Nipple = new CelBinding("短节 · PIPE_NIPPLE", "SSP_CELL_NAME",
            "接头类 → 短节。原点为主端面中心，沿 +X 指向另一端。按 PIPE 表的 LENGTH 制作，不自动拉伸。", "LocalPipeNipples.cel", "LocalFittings.cel");

        private const string GaugeGuide = "以实际安装点为原点。用 CELL_ROT_X / Y / Z 按度调整方向。";
        internal static readonly CelBinding[] All =
        {
            Relief, Nipple,
            Valve("球阀", "LocalBallValves.cel"),
            Valve("蝶阀", "LocalButterflyValves.cel"),
            Valve("闸阀", "LocalGateValves.cel"),
            Valve("隔膜阀", "LocalDiaphragmValves.cel"),
            Valve("止回阀 · 通用、旋启、球式、角式", "LocalCheckValves.cel",
                  "按对应原生阀型对齐。角式止回阀的原点为两端口轴线交点。"),
            new CelBinding("压力表", "CELL_NAME", GaugeGuide, "LocalPressureInstruments.cel", "LocalInstruments.cel"),
            new CelBinding("温度表 / 双金属温度计", "CELL_NAME", GaugeGuide, "LocalTemperatureInstruments.cel", "LocalInstruments.cel"),
            new CelBinding("通用仪表 · GAUGE", "CELL_NAME", GaugeGuide, "LocalPressureInstruments.cel", "LocalTemperatureInstruments.cel", "LocalInstruments.cel"),
            new CelBinding("其他就地仪表", "CELL_NAME", GaugeGuide, "LocalInstruments.cel"),
            new CelBinding("外贴式仪表", SurfaceInstrumentPlacement.CellField, "此字段由外贴式仪表工具写入，无需编辑规格表。", SurfaceInstrumentPlacement.LibraryName)
        };
    }
}
