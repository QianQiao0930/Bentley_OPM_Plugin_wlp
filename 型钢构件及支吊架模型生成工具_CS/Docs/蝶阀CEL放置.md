# 用 CEL 外形放置阀门

当前接入 OPM 原生球阀 `BALL_VALVE`、蝶阀 `BUTTERFLY_VALVE`、闸阀 `GATE_VALVE`、隔膜阀 `DIAPHRAGM_VALVE`，以及通用、旋启式、球式和角式止回阀。从各自的原生阀门工具选规格并直接放置，已绑定的记录使用 CEL 阀体，未绑定的记录调用各自原厂的三维几何。组件继承相应原生阀门的初始化和放置工具，由 OPM 生成连接端口并处理操作机构。

球阀用 `-Features BallValve` 安装 Schema，在来源规格表按 `EC_CLASS_NAME=BALL_VALVE` 查找记录。首个样件 `VQ641F4-150-DN100-球阀` 的规格位置是 `CINF_F1263AA → INSTR.mdb → VALVFL`，记录 `COMP_LEN=194 mm`，CEL 单元名与规格描述相同。

1.1.5 起「增加全部阀门 CEL」还包括角式泄放阀。短节单独安装。详见[管件阀门外形管理](管件阀门外形管理.md)。

## 准备测试工作集

1. 在 C# 工程目录运行 `dotnet build -c Release`，部署新版 `SteelSectionProbe.dll`，并确保 OPM 打开 DGN 时会加载它。现有本机部署可用 `Deployment/Install-LocalInstruments.ps1` 同步 DLL。接收模型的工作集也需要对应处理器和 CEL 库来重建几何。
2. 从 C# 工程目录运行以下命令。第一条查看改动，第二条在 OPM 关闭后对测试工作集应用改动。将变量设为测试工作集实际的 Schema 与备份路径。

   ```powershell
   .\Deployment\Install-NativeSupportEditing.ps1 -Features ValveCel -SchemaDirectory $schemaDirectory
   .\Deployment\Install-NativeSupportEditing.ps1 -Features ValveCel -SchemaDirectory $schemaDirectory -BackupDirectory $backupDirectory -Apply
   ```

3. 在当前工作集的 `Standards\OpenPlant\Modeler\Cell` 放置阀门 CEL 库，文件名见下表。插件从 OPM 当前会话的 `_USTN_WORKSETSTANDARDS` 解析路径。使用厂家阀体三维普通图形单元，按实际尺寸建模。OPM 若另行放置手轮或执行机构，库中的阀体应留出安装面。
4. 备份**实际选用的规格 MDB**，再用 Access 打开它。对法兰阀门，先在 `VALVFL` 表按 `EC_CLASS_NAME`、口径、压力等级和型号找到目标记录。若实际来源表中缺少短文本列 `SSP_VALVE_CELL_NAME`，先添加该列，再在目标记录写入 CEL 库内的准确单元名，其他记录留空。STEP 模型须先导入三维 DGN、按实物尺寸调整原点及方向，再制作成 CEL 图形单元。

## 按阀型分库

| 阀型 | 优先查找的文件 |
| --- | --- |
| 球阀 | `LocalBallValves.cel` |
| 蝶阀 | `LocalButterflyValves.cel` |
| 止回阀及其已支持的变型 | `LocalCheckValves.cel` |
| 闸阀 | `LocalGateValves.cel` |
| 隔膜阀 | `LocalDiaphragmValves.cel` |

专用库缺失或读不到同名单元时，再查通用库 `LocalValves.cel`。两边都有同名单元时使用专用库。Spec 始终只填写单元名，保持原名迁移单元即可，无需修改 Schema 或 Spec。回调日志的 `Library=` 记录实际命中的路径。

## 对齐基准和端口

在绑定 CEL 前先放置一个同规格的原生阀门，按它的 `MAIN_PORT`、`RUN_PORT` 和阀杆方向对齐 CEL。两端端面中心、端口方向和面到面长度应同时吻合。法兰阀体长度按两端密封面量取，已经计入阀体法兰的厚度无需重复加。厂家尺寸与规格确实不同时，先核对 `COMP_LEN` 和该阀型使用的端部尺寸映射，再试放原生阀确认。

CEL 的原点设在对应原生阀型的中心放置点，主端至阀体中心沿本地 `+X`。插件按原生中心放置点平移 CEL，原生端口由规格决定。直通阀的中心一般在管轴上。角式止回阀按两条端口轴线的交点布置，并校核第二端的真实方向。当前 DN100 球阀样件的两侧中心到端面距离均未单独填写，Schema 取 `194 ÷ 2 = 97 mm`。

插件会换算 CEL 与活动模型的单位。试放时人工量测校核两个端口。

## 试放与回滚

重新打开 OPM，在测试 DGN 中从相应原生阀门入口分别放置一个有绑定和一个无绑定的规格。检查管线上插入、两端连接、执行机构挂接、保存重开和 ISO 输出。替换同路径的 CEL 后需重开 OPM 清除缓存。缺库、缺单元或单位换算失败时，几何生成会报错，可查看 `%LOCALAPPDATA%\SteelSectionProbe\logs\LocalValves`。

按安装脚本收据恢复 Schema 备份，再恢复测试规格 MDB 的备份，即可撤回工作集接入。源码改造前的基线提交是 `d30c1b00b500526dfbb4d14b43114af8ac8839df`。

当前已通过 Release 编译和隔离 Schema 安装验证，实际管线上放置及保存重开仍待 OPM 验证。
