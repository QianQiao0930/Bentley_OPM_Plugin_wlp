namespace SteelSectionProbe
{
    /// <summary>
    /// 首页功能清单（唯一来源）。改造前这些卡片是手写在 <c>UI/HomePage.xaml</c> 里的，
    /// 现在改成数据驱动：首页只负责渲染，新增功能时在这里加一项即可。
    /// <para>
    /// ⚠️ <c>PageId</c> 必须与各功能页 <see cref="IWorkspacePage.PageId"/> 逐字一致 ——
    /// 不一致时 <c>WorkspaceView.OpenPage</c> 找不到页面（已在那一侧改为写状态栏报错，
    /// 并由 <c>Development/HomeCheck</c> 断言本清单本身的一致性）。
    /// </para>
    /// </summary>
    internal static class HomeFeatureCatalog
    {
        /// <summary>
        /// 出厂顺序 = 改造前 HomePage.xaml 的卡片顺序（每项 10 递增，留出插入余量）。
        /// 分区口径（2026-09-28 用户确认）：「HGT21629 支吊架」收纳全部支吊架类功能
        /// （耳轴、管夹、锚板、三角架、连接板——对应 HG/T 21629 标准图集各系列）；
        /// 建模类只留通用建模（型钢、人孔、管口）。
        /// </summary>
        internal static FeatureDescriptor[] All()
        {
            return new FeatureDescriptor[]
            {
                new FeatureDescriptor("steel-sections", "型钢生成",
                    "二维截面或沿路径生成三维型钢。", 10, HomeCategories.Modeling, "steel"),
                new FeatureDescriptor("steel-handrail", "普通钢结构围栏",
                    "沿水平或坡段路径生成立柱、扶手和踢脚板。", 15, HomeCategories.Modeling, "handrail"),
                new FeatureDescriptor("tank-spiral-stair", "罐体盘梯生成",
                    "沿罐体生成梯梁、踏步、平台及内外栏杆。", 16, HomeCategories.Modeling, "handrail"),
                new FeatureDescriptor("tank-ladder", "水箱爬梯",
                    "角钢框架、R150翻弯梯腿、圆钢踏步及靠箱支撑。", 17, HomeCategories.Modeling, "handrail"),
                new FeatureDescriptor("wall-ladder", "墙面爬梯",
                    "竖直线定位、圆钢横担、墙面支架与真实圆弧护笼。", 18, HomeCategories.Modeling, "handrail"),
                new FeatureDescriptor("magnetic-level-gauge", "磁翻板液位计",
                    "接口中心距、筒体法兰、阀门手轮和红白翻片外观模型。", 19, HomeCategories.Modeling, "nozzle"),
                new FeatureDescriptor("equipment-level", "设备图层与颜色",
                    "选择文档图层与颜色，批量统一设备内部图形。", 22, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("cel-library", "CEL 构件放置",
                    "单元库预览选型、绕Z定向放置及构件数量统计。", 23, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("valve-actuator", "阀门执行机构",
                    "选择 CEL 单元，使用官方执行机构工具安装到阀门。", 24, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("joint-spec", "仪表法兰配件选库",
                    "指定仪表与管道等级，自动按管道侧选取垫片和螺栓。", 33, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("valve-replacement", "管件阀门外形管理",
                    "阀门替换、泄放阀、短节及仪表的 CEL 单元与规格绑定查询。", 32, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("component-properties", "构件特性查询",
                    "点取构件，查看 EC 属性与几何特性。", 20, HomeCategories.Stats, "inspect"),
                new FeatureDescriptor("line-coordinates", "直线坐标修改",
                    "点取独立直线段，读取并修改两端 XYZ 坐标。", 21, HomeCategories.Stats, "inspect"),
                new FeatureDescriptor("turnbuckle", "花篮螺栓",
                    "M10～M110 拉杆、花篮螺母与 U 形卸扣三维装配。", 26, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("conical-vent-cap", "锥形风帽",
                    "14K117-3 连接短管、内外锥、雨帽、法兰与支撑。", 27, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("chimney-base", "烟囱底座",
                    "排气筒底座、环形预埋板、加劲肋与 J 形地脚螺栓。", 28, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("chimney-cable", "烟囱拉索",
                    "筒身、φ16 拉索、绳眼装配与地面锚墩。", 29, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("surface-instrument", "外贴式仪表",
                    "选择 CEL 外形，在母管上安装外贴仪表并保存位号。", 31, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("pipe-alignment", "管道标高对齐",
                    "管底、中心或管顶对齐；连通随动及立管伸缩。", 25, HomeCategories.Modeling, "riser"),
                new FeatureDescriptor("elbow-trunnion", "弯头耳轴",
                    "竖直或水平弯头，搭配竖直或水平耳轴。", 30, HomeCategories.Support, "elbow"),
                new FeatureDescriptor("support-statistics", "支吊架统计",
                    "汇总当前 DGN 支吊架，导出 Excel 或 JSON。", 40, HomeCategories.Stats, "chart"),
                new FeatureDescriptor("nozzle-tag-refresh", "管嘴位号刷新",
                    "查看选中设备的管嘴编号，按设备当前位号刷新。", 41, HomeCategories.Stats, "inspect"),
                new FeatureDescriptor("pipe-numbers", "管道号清单",
                    "汇总活动及参考模型管线号，导入管线表对比、统计与导出。", 42, HomeCategories.Stats, "chart"),
                new FeatureDescriptor("tank-manhole", "罐壁人孔",
                    "DN450～DN600，吊杆或铰链开盖。", 50, HomeCategories.Modeling, "manhole"),
                new FeatureDescriptor("solid-nozzle", "实体管口",
                    "CL150 法兰与钢管，可选螺栓孔。", 60, HomeCategories.Modeling, "nozzle"),
                new FeatureDescriptor("square-manhole", "方形人孔",
                    "方形筒体、盖板与四个把手。", 55, HomeCategories.Modeling, "manhole"),
                new FeatureDescriptor("fire-cabinet", "灭火器箱",
                    "XMDDG 箱体及两具灭火器，含消防统计和清单导出。", 65, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("hose-cabinet", "轻便消防水龙柜",
                    "P380 细节卷盘、DN25 接口和器材统计导出。", 67, HomeCategories.Modeling, "puzzle"),
                new FeatureDescriptor("pipe-clamp", "放置管夹",
                    "A1、U3、A2、A22、A24、E1、K1、T4、L2、J3 管夹与管托。", 70, HomeCategories.Support, "clamp"),
                new FeatureDescriptor("support-binding", "支吊架组合绑定",
                    "关联管夹、耳轴与承重支架，生成多行ISO引注。", 72, HomeCategories.Support, "link"),
                new FeatureDescriptor("q1-small-pipe-support", "大管支撑小管",
                    "Q1/Q2/Q4 大管用角钢支撑小管，竖向、横向及组合角钢布置。", 71, HomeCategories.Support, "clamp"),
                new FeatureDescriptor("vertical-pipe-support", "立管耳轴",
                    "F6、F7、F10；点取立管或竖直辅助线。", 80, HomeCategories.Support, "riser"),
                new FeatureDescriptor("cold-riser-guide", "保冷立管导向架",
                    "L7 / L8 类型 1/2：点取立管并旋转安装方向。", 85, HomeCategories.Support, "riser"),
                new FeatureDescriptor("g2-anchor-plate", "混凝土锚板",
                    "G2 锚板与 4 根膨胀锚栓。", 90, HomeCategories.Support, "anchor"),
                new FeatureDescriptor("n1-cantilever", "N1 单悬臂架",
                    "设备上生根，类型 1 按悬臂 L1、类型 2 按中心距 L 定位。", 95, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("n2-cantilever", "N2 双悬臂架",
                    "设备中心辅助线定位，类型 1/2，构件 A、B 顶平。", 96, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("n3-single-bracket", "N3 单三角架",
                    "设备表面至横担末端辅助线定位。", 100, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("n4-double-bracket", "N4 双三角架",
                    "设备中心至立管中心辅助线定位。", 110, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("d2-cantilever", "悬臂架",
                    "D2 端焊 / D3 侧焊 / G11 混凝土生根，按辅助线 L 生成。", 112, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("triangle-bracket", "三角架",
                    "D5_D6_G12_D19：端焊、侧焊、锚固、双槽钢。", 115, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("l-bracket", "L 型架",
                    "D7：L 形与倒 L 形管架。", 116, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("portal-frame", "门型架",
                    "D8_D13_G5_G6_D16_D20：竖直与水平门型架。", 117, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("t-frame", "T 型架",
                    "D12_G4_D15：正 T、倒 T 与水平 T。", 118, HomeCategories.Support, "triangle"),
                new FeatureDescriptor("pad-plate", "垫板",
                    "Y2 弧形垫板与弯头垫板。", 119, HomeCategories.Support, "clamp"),
                new FeatureDescriptor("n8-connection-plate", "N8 连接板",
                    "选板型与安装面，点取设备表面。", 120, HomeCategories.Support, "link"),
                FeatureDescriptor.Placeholder("自定义构件",
                    "连接板、组合构件和企业标准件的扩展入口，持续开发中。", 1, HomeCategories.Planned, "puzzle"),
            };
        }
    }
}
