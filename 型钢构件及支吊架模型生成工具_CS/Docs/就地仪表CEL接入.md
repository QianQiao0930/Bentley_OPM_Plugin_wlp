# 就地仪表 CEL 接入

## 从哪里找 CEL

就地仪表从 OPM 当前会话读取并展开 **`_USTN_WORKSETSTANDARDS`**，再定位到 `OpenPlant\Modeler\Cell`。每次生成 CEL 几何时重新解析该路径，因此切换工作空间、工作集或配置盘符时，会跟随当前工作集的 Standards 目录。分类库和通用库均放在该目录。 [Bentley 配置变量读取说明](https://bentleysystems.service-now.com/community?id=kb_article&sysparm_article=KB0109946)

本机 `CINF_F1263AA` 工作集的库位于 `C:\ProgramData\Bentley\OpenPlant 2024\Configuration\WorkSpaces\CINF_International_Projects_Workspace\WorkSets\CINF_F1263AA\Standards\OpenPlant\Modeler\Cell\LocalInstruments.cel`。

| 仪表实例类别 | 查找顺序 |
| --- | --- |
| `PRESSURE_GAUGE` | `LocalPressureInstruments.cel` → `LocalInstruments.cel` |
| `TEMPERATURE_GAUGE`、`BIMETAL_THERMOMETER` | `LocalTemperatureInstruments.cel` → `LocalInstruments.cel` |
| 通用 `GAUGE`，包括本机现有压力变送器记录 | `LocalPressureInstruments.cel` → `LocalTemperatureInstruments.cel` → `LocalInstruments.cel` |

命中第一个可读取的同名单元。分类规则只适用于走 `CelInstrumentComponent` 的仪表，独立的发送器、热套管等类需各自接入。Spec 中仍填原来的单元名。

`CELL_NAME` 填的是 **CEL 库里的单元名**。有单元名时，工作集配置无法解析会提示检查配置变量，库文件缺失会报出查找的完整路径。库中缺少对应单元时也会报错。原地替换 CEL 后请完全退出并重开 OPM，几何模板和源库单位按库路径在会话内缓存。

## 工作集和仪表设置

- 当前从 OPM 原生仪表入口放置，按工作集的仪表规格选型。仓库中已移除旧的插件内仪表单元配置页回滚源码。
- 本机工作集 `CINF_F1263AA` 的 Modeling 补充 Schema 在 `GAUGE` 上将 `CREATION_ATTRIBUTE` 指向程序集 `SteelSectionProbe`、命名空间 `SteelSectionProbe.LocalInstruments`、类 `CelInstrumentComponent`。基础 Schema 提供 `CELL_NAME` 和 `CELL_ROT_X`、`CELL_ROT_Y`、`CELL_ROT_Z` 四个字符串属性，供仪表规格映射。
- `CELL_NAME` 为空时沿用 OPM 原厂表盘几何。有值时保留原生仪表放置和参数化行为，用对应的 CEL 单元替换三维几何。旋转值按度数读取，依次绕 X、Y、Z 轴应用，留空按 0°。
- 处理器按源库与活动模型的每米 UOR 比例换算尺寸。如果单位换算失败，按原尺度继续并记录 `ScaleFailed`，此时应以实际模型尺寸核对。

## 给其他工作集安装 Schema

在 C# 工程目录运行 [Install-LocalInstrumentSchema.ps1](../Deployment/Install-LocalInstrumentSchema.ps1)。`$schemaDirectory` 指向目标工作集的 `Standards\OpenPlant\Schemas`，`$backupDirectory` 指向保存原件和安装收据的目录。当前脚本适用于 OpenPlant 2024 的 `01.08` Schema。

```powershell
.\Deployment\Install-LocalInstrumentSchema.ps1 -SchemaDirectory $schemaDirectory
.\Deployment\Install-LocalInstrumentSchema.ps1 -SchemaDirectory $schemaDirectory -BackupDirectory $backupDirectory -Apply
```

第一条只检查，第二条在完全关闭 OPM 后运行。脚本在写入前检查 `GAUGE` 上的四个字符串字段、同名规格字段映射和原生放置处理器。已有正确配置会跳过，配置缺项时只补齐缺失部分。遇到不同类型、映射或自定义处理器时停止写入。实际写入沿用支吊架安装脚本的备份、哈希校验和失败回滚。

## 构建、部署与排查

启用就地仪表的工作集须配置对应 Schema 和规格，并在自己的 `Standards\OpenPlant\Modeler\Cell` 中放置所需 CEL 库。仓库提供 [Resources/LocalInstruments.cel](../Resources/LocalInstruments.cel) 作为源库。

更新本机处理器时，在 C# 工程目录编译 Release，然后完全退出 OPM，把 DLL 和 PDB 更新到 `CINF_F1263AA/UsersPlugins`。本机由 `CINF_F1263AA.cfg` 注册搜索路径和自动加载。`Deployment/Install-LocalInstruments.ps1` 可将产物同步到仓库根目录的 `SteelSectionProbe\net48` 并校验 SHA-256。CEL 作为工作集资源单独部署。见[随工作集分发 SteelSectionProbe](../Deployment/README.md#随工作集分发-steelsectionprobe)。

排查时查看 `%LOCALAPPDATA%\SteelSectionProbe\logs\LocalInstruments\*_callback_*.log`。成功调用的 `Cell=…; Library=…` 记录会给出实际读取的单元和库路径。失败时查看 `CallbackFailed`。已通过 Release 构建并校验本机工作集 CEL 的哈希。OPM 中的首次放置、切换工作集及保存重开仍待宿主验证。
