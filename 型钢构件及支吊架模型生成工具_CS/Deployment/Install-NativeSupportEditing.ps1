# UTF-8 with BOM required for Windows PowerShell 5.1 Chinese text.
# 正式支吊架工作集 Schema 的唯一安装实现：
#   - Trunnion  : 自带耳轴三类(SINGLE/DOUBLE_PIPE_TRUNNION、SIMPLE_ELBOW_SUPPORT) 参数化
#   - PipeClamp : 新增隔离类 SSP_PIPE_CLAMP（继承 SUPPORT_LOCATION）
#   - ValveActuator : 新增隔离类 SSP_CEL_VALVE_ACTUATOR（继承 GEARBOX_OPERATOR，CEL 快照字段）
#   - ValveCel : 原生阀门 CEL（含 ReliefValve）；PipeNipple 短节单独启用
#   - LocalInstruments : 就地仪表 GAUGE CEL 接入，须显式选择
#   - SurfaceInstrument : 外贴式仪表及所选 ISO 样式，须显式选择
# 其它 Install-*.ps1 只是本脚本的薄入口（转发 -Features），不要再各自实现一份备份/替换逻辑。
# Deployment/SchemaPatcher 的界面工具按同一规则实现，修改规则时两边同步。
# 关闭 OPM 后 -Apply；默认只读预览。
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SchemaDirectory,
    [ValidateSet('All','Trunnion','PipeClamp','ValveActuator','ValveCel','ButterflyValve','BallValve','GateValve','DiaphragmValve','CheckValve','ReliefValve','PipeNipple','LocalInstruments','SurfaceInstrument')][string]$Features='All',
    [string]$BackupDirectory,
    [string[]]$IsoStylePath,
    [switch]$Apply
)
$ErrorActionPreference='Stop'
$directory=(Resolve-Path -LiteralPath $SchemaDirectory).ProviderPath
$doTrunnion=$Features -in @('All','Trunnion')
$doPipeClamp=$Features -in @('All','PipeClamp')
$doValveActuator=$Features -in @('All','ValveActuator')
$doLocalInstruments=$Features -eq 'LocalInstruments'
$doSurfaceInstrument=$Features -eq 'SurfaceInstrument'
if($doSurfaceInstrument -and !$IsoStylePath){throw '外贴式仪表需要 -IsoStylePath 指定要复用仪表位号的 style.xml。'}
if(!$doSurfaceInstrument -and $IsoStylePath){throw '-IsoStylePath 用于 SurfaceInstrument。'}
$nativeValves=@(
    @{Feature='ReliefValve';Class='RELIEF_VALVE';Stock='ReliefValve';Tool='NonInlinePlacementTool';Handler='Fitting_Elbow'},
    @{Feature='PipeNipple';Class='PIPE_NIPPLE';Stock='NipplePipe';Tool='InlinePlacementTool';Handler='Fitting_Reducer'},
    @{Feature='ButterflyValve';Class='BUTTERFLY_VALVE';Stock='ButterflyValve';Tool='ValvePlacementTool';Handler='Valve'},
    @{Feature='BallValve';Class='BALL_VALVE';Stock='BallValve';Tool='ValvePlacementTool';Handler='Valve'},
    @{Feature='GateValve';Class='GATE_VALVE';Stock='GateValve';Tool='ValvePlacementTool';Handler='Valve'},
    @{Feature='DiaphragmValve';Class='DIAPHRAGM_VALVE';Stock='DiaphragmValve';Tool='ValvePlacementTool';Handler='Valve'},
    @{Feature='CheckValve';Class='CHECK_VALVE';Stock='CheckValve';Tool='InlinePlacementTool';Handler='Valve'},
    @{Feature='CheckValve';Class='SWING_CHECK_VALVE';Stock='SwingCheckValve';Tool='InlinePlacementTool';Handler='Valve';InheritBinding=$true},
    @{Feature='CheckValve';Class='BALL_CHECK_VALVE';Stock='BallCheckValve';Tool='InlinePlacementTool';Handler='Valve';InheritBinding=$true},
    @{Feature='CheckValve';Class='ANGLE_CHECK_VALVE';Stock='AngleCheckValve';Tool='NonInlinePlacementTool';Handler='Fitting_Elbow'}
) | Where-Object { ($Features -eq 'ValveCel' -and $_.Feature -ne 'PipeNipple') -or $_.Feature -eq $Features }
$names=@('OpenPlant_3D','OpenPlant_3D_Supplemental_Modeling','OpenPlant_3D_Supplemental_Isometrics_Isoextractor')
if($nativeValves -or $doLocalInstruments){$names=$names[0..1]}
$trunnionClasses=@('SINGLE_PIPE_TRUNNION','DOUBLE_PIPE_TRUNNION','SIMPLE_ELBOW_SUPPORT')
$plans=@()
$preview=@()

function NewChild($doc,$parent,$name,$value,$namespace) {
    $node=$doc.CreateElement($name,$namespace); $node.InnerText=$value; [void]$parent.AppendChild($node)
}

# —— 自带耳轴三类：加 SSP_RECIPE / 指向本插件 / IE_TAG=ALIAS ——
function ApplyTrunnion($doc,$root,$ns,$ecns,$schemaName) {
    $changed=$false
    foreach($typeName in $trunnionClasses) {
        $cls=$root.SelectSingleNode('ec:ECClass[@typeName="'+$typeName+'"]',$ns)
        if($null -eq $cls){throw ("工作集缺少自带耳轴类 $typeName：$schemaName")}
        if($schemaName -eq 'OpenPlant_3D') {
            $prop=$cls.SelectSingleNode('ec:ECProperty[@propertyName="SSP_RECIPE"]',$ns)
            if($null -eq $prop) {
                $p=$doc.CreateElement('ECProperty',$ecns)
                $p.SetAttribute('propertyName','SSP_RECIPE'); $p.SetAttribute('typeName','string')
                [void]$cls.AppendChild($p); $changed=$true
                $script:preview+="将写入：$typeName +SSP_RECIPE"
            } else {
                if($prop.GetAttribute('typeName') -ne 'string'){throw "$typeName.SSP_RECIPE 类型不是 string，禁止覆盖。"}
                $script:preview+="已安装：$typeName.SSP_RECIPE"
            }
        } elseif($schemaName -eq 'OpenPlant_3D_Supplemental_Modeling') {
            $attrs=$cls.SelectSingleNode('ec:ECCustomAttributes',$ns)
            if($null -eq $attrs){$attrs=$doc.CreateElement('ECCustomAttributes',$ecns);[void]$cls.AppendChild($attrs)}
            $creation=$attrs.SelectSingleNode('op:CREATION_ATTRIBUTE',$ns)
            $stock=$root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT_LOCATION"]/ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
            if($null -eq $stock){throw 'SUPPORT_LOCATION 缺 CREATION_ATTRIBUTE，无法克隆。'}
            if($null -eq $creation){$creation=$stock.CloneNode($true);[void]$attrs.AppendChild($creation);$changed=$true}
            $assembly=$creation.SelectSingleNode('op:ASSEMBLY_NAME',$ns)
            $namespaceNode=$creation.SelectSingleNode('op:NAMESPACE',$ns)
            $classNode=$creation.SelectSingleNode('op:CLASS_NAME',$ns)
            $handler=$creation.SelectSingleNode('op:HANDLER_TYPE',$ns)
            $tool=$creation.SelectSingleNode('op:PLACEMENT_TOOL',$ns)
            if($null -eq $assembly -or $null -eq $namespaceNode -or $null -eq $classNode -or $null -eq $handler){throw "$typeName CREATION_ATTRIBUTE 字段不完整。"}
            $already=($assembly.InnerText -eq 'SteelSectionProbe' -and $namespaceNode.InnerText -eq 'SteelSectionProbe' -and $classNode.InnerText -eq 'NativePipeSupportComponent')
            if($already) {
                if($handler.InnerText -ne 'Support'){throw "$typeName 已指向本插件但 HANDLER_TYPE 不是 Support。"}
                $script:preview+="已安装：$typeName → NativePipeSupportComponent"
            } else {
                if($assembly.InnerText -eq 'SteelSectionProbe' -and $classNode.InnerText -ne 'NativePipeSupportComponent') {throw "$typeName 已有其它 SteelSectionProbe 组件 $($classNode.InnerText)，禁止覆盖。"}
                $assembly.InnerText='SteelSectionProbe'; $namespaceNode.InnerText='SteelSectionProbe'
                $classNode.InnerText='NativePipeSupportComponent'; $handler.InnerText='Support'
                if($null -ne $tool){$tool.InnerText='PipeSupportPlacementTool'}
                $changed=$true
                $script:preview+="将写入：$typeName CREATION_ATTRIBUTE → NativePipeSupportComponent"
            }
        } else {
            $attrs=$cls.SelectSingleNode('ec:ECCustomAttributes',$ns)
            if($null -eq $attrs){$attrs=$doc.CreateElement('ECCustomAttributes',$ecns);[void]$cls.AppendChild($attrs)}
            $labels=$attrs.SelectSingleNode('iso:BOM_LABELS',$ns)
            if($null -eq $labels) {
                $base=$root.SelectSingleNode('ec:ECClass[@typeName="PLANT_BASE_OBJECT"]/ec:ECCustomAttributes/iso:BOM_LABELS',$ns)
                if($null -eq $base){throw 'PLANT_BASE_OBJECT 缺 BOM_LABELS。'}
                $labels=$base.CloneNode($true)
                $tag=$labels.SelectSingleNode('iso:OTH_ATTRIBUTES/iso:BOM_ATTR_STRUCT[iso:NAME="IE_TAG"]/iso:ECX_VALUE',$ns)
                if($null -eq $tag){throw '默认 IE_TAG 缺失。'}
                $tag.InnerText='this.ALIAS'; [void]$attrs.AppendChild($labels); $changed=$true
                $script:preview+="将写入：$typeName IE_TAG=this.ALIAS"
            } else {
                $tag=$labels.SelectSingleNode('iso:OTH_ATTRIBUTES/iso:BOM_ATTR_STRUCT[iso:NAME="IE_TAG"]/iso:ECX_VALUE',$ns)
                if($null -ne $tag -and $tag.InnerText -eq 'this.ALIAS') { $script:preview+="已安装：$typeName IE_TAG=this.ALIAS" }
                else { throw "$typeName 已有项目自定义 BOM 标签，禁止覆盖；请人工将 IE_TAG 改为 this.ALIAS。" }
            }
        }
    }
    return $changed
}

# —— 正式管夹隔离类 SSP_PIPE_CLAMP 的节点 ——
function BuildPipeClampNode($doc,$root,$ns,$ecns,$schemaName) {
    $node=$doc.CreateElement('ECClass',$ecns)
    $node.SetAttribute('typeName','SSP_PIPE_CLAMP')
    $node.SetAttribute('isDomainClass',$(if($schemaName -eq 'OpenPlant_3D'){'True'}else{'False'}))
    if($schemaName -eq 'OpenPlant_3D') {
        if($null -eq $root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT_LOCATION"]',$ns)){throw 'SUPPORT_LOCATION base class missing.'}
        $node.SetAttribute('displayLabel','Pipe Clamp')
        NewChild $doc $node 'BaseClass' 'SUPPORT_LOCATION' $ecns
        $p=$doc.CreateElement('ECProperty',$ecns)
        $p.SetAttribute('propertyName','SSP_RECIPE'); $p.SetAttribute('typeName','string')
        [void]$node.AppendChild($p)
    } else {
        $attrs=$doc.CreateElement('ECCustomAttributes',$ecns); [void]$node.AppendChild($attrs)
        if($schemaName -eq 'OpenPlant_3D_Supplemental_Modeling') {
            $creation=$root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT_LOCATION"]/ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
            if($null -eq $creation){throw 'Stock SupportLocation creation attribute missing.'}
            $creation=$creation.CloneNode($true)
            foreach($entry in @(@('ASSEMBLY_NAME','SteelSectionProbe'),@('NAMESPACE','SteelSectionProbe'),@('CLASS_NAME','NativePipeSupportComponent'))) {
                $field=$creation.SelectSingleNode('op:'+$entry[0],$ns)
                if($null -eq $field){throw ('Creation attribute missing: '+$entry[0])}
                $field.InnerText=$entry[1]
            }
            if($creation.SelectSingleNode('op:HANDLER_TYPE',$ns).InnerText -ne 'Support'){throw 'Expected stock Support handler.'}
            [void]$attrs.AppendChild($creation)
        } else {
            $labels=$root.SelectSingleNode('ec:ECClass[@typeName="PLANT_BASE_OBJECT"]/ec:ECCustomAttributes/iso:BOM_LABELS',$ns)
            if($null -eq $labels){throw 'Default BOM labels missing.'}
            $labels=$labels.CloneNode($true)
            $tags=$labels.SelectNodes('iso:OTH_ATTRIBUTES/iso:BOM_ATTR_STRUCT[iso:NAME="IE_TAG"]/iso:ECX_VALUE',$ns)
            if($tags.Count -ne 1){throw 'IE_TAG is missing or ambiguous.'}
            $tags[0].InnerText='this.ALIAS'
            [void]$attrs.AppendChild($labels)
        }
    }
    return $node
}

function Get-PipeClampSortCodeDifference($existing,$expected,$ns) {
    $xpath='ec:ECCustomAttributes/iso:BOM_LABELS/iso:OTH_ATTRIBUTES/iso:BOM_ATTR_STRUCT[iso:NAME="SORT_CODE"]'
    $currentMaps=$existing.SelectNodes($xpath,$ns)
    $expectedMaps=$expected.SelectNodes($xpath,$ns)
    if(($currentMaps.Count + $expectedMaps.Count) -ne 1){return}
    $mapping=if($currentMaps.Count){$currentMaps[0]}else{$expectedMaps[0]}
    $isoNamespace=$ns.LookupNamespace('iso')
    $standard='<BOM_ATTR_STRUCT xmlns="'+$isoNamespace+'"><NAME>SORT_CODE</NAME><ECX_VALUE>this.SORT_CODE</ECX_VALUE></BOM_ATTR_STRUCT>'
    if($mapping.OuterXml -cne $standard){return}
    [void]$mapping.ParentNode.RemoveChild($mapping)
    if($existing.OuterXml -ceq $expected.OuterXml){
        if($currentMaps.Count){return '现有定义含 SORT_CODE，模板无此映射'}
        return '现有定义无 SORT_CODE，模板含此映射'
    }
}

# —— 自定义执行机构隔离类 SSP_CEL_VALVE_ACTUATOR 的节点；Isoextractor 不改，返回 $null ——
# displayLabel 沿用已安装工作集中的原值，改动会使已装工作集被判为冲突。
function BuildValveActuatorNode($doc,$root,$ns,$ecns,$schemaName) {
    if($schemaName -eq 'OpenPlant_3D_Supplemental_Isometrics_Isoextractor'){return $null}
    $node=$doc.CreateElement('ECClass',$ecns)
    $node.SetAttribute('typeName','SSP_CEL_VALVE_ACTUATOR')
    if($schemaName -eq 'OpenPlant_3D') {
        if($null -eq $root.SelectSingleNode('ec:ECClass[@typeName="GEARBOX_OPERATOR"]',$ns)){throw 'GEARBOX_OPERATOR base class missing.'}
        $node.SetAttribute('isDomainClass','True')
        $node.SetAttribute('displayLabel','CEL GEARBOX_OPERATOR Callback Check')
        NewChild $doc $node 'BaseClass' 'GEARBOX_OPERATOR' $ecns
        foreach($entry in @(@('SSP_CEL_VERSION','int'),@('SSP_CEL_NAME','string'),@('SSP_CEL_SOURCE','string'),@('SSP_CEL_SHA256','string'),@('SSP_CEL_DATA','binary'),@('SSP_CEL_TOKEN','string'))) {
            $p=$doc.CreateElement('ECProperty',$ecns)
            $p.SetAttribute('propertyName',$entry[0]); $p.SetAttribute('typeName',$entry[1])
            [void]$node.AppendChild($p)
        }
    } else {
        $node.SetAttribute('isDomainClass','False')
        $creation=$root.SelectSingleNode('ec:ECClass[@typeName="GEARBOX_OPERATOR"]/ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
        if($null -eq $creation){throw 'GEARBOX_OPERATOR creation attribute missing.'}
        $creation=$creation.CloneNode($true)
        foreach($entry in @(@('ASSEMBLY_NAME','SteelSectionProbe'),@('NAMESPACE','SteelSectionProbe'),@('CLASS_NAME','CelValveActuatorComponent'))) {
            $field=$creation.SelectSingleNode('op:'+$entry[0],$ns)
            if($null -eq $field){throw ('Creation attribute missing: '+$entry[0])}
            $field.InnerText=$entry[1]
        }
        $handler=$creation.SelectSingleNode('op:HANDLER_TYPE',$ns); $tool=$creation.SelectSingleNode('op:PLACEMENT_TOOL',$ns)
        if($null -eq $handler -or $handler.InnerText -ne 'Topwork' -or $null -eq $tool -or $tool.InnerText -ne 'TopworksPlacementTool'){
            throw 'GEARBOX_OPERATOR is not the expected native Topwork/TopworksPlacementTool contract.'
        }
        $attrs=$doc.CreateElement('ECCustomAttributes',$ecns); [void]$node.AppendChild($attrs)
        [void]$attrs.AppendChild($creation)
    }
    return $node
}

function ApplyNativeValveCel($doc,$root,$ns,$ecns,$schemaName,$valve) {
    $className=$valve.Class
    $cls=$root.SelectSingleNode('ec:ECClass[@typeName="'+$className+'"]',$ns)
    if($null -eq $cls){throw "工作集缺少 ${className}：$schemaName"}
    $isNipple=$className -eq 'PIPE_NIPPLE'
    $propertyName=if($isNipple){'SSP_CELL_NAME'}else{'SSP_VALVE_CELL_NAME'}
    $stockSpace=if($isNipple){'Bentley.Building.Mechanical.ComponentLibrary.Fittings.Round'}else{'Bentley.Building.Mechanical.ComponentLibrary.Valve'}
    $pluginSpace=if($isNipple -or $className -eq 'RELIEF_VALVE'){'SteelSectionProbe.WorkSetCel'}else{'SteelSectionProbe.LocalValves'}
    if($schemaName -eq 'OpenPlant_3D') {
        if($valve.InheritBinding){return $false}
        $existing=$cls.SelectSingleNode('ec:ECProperty[@propertyName="'+$propertyName+'"]',$ns)
        if($null -ne $existing) {
            $mapping=$existing.SelectSingleNode('ec:ECCustomAttributes/op:OpenPlant_3D_Catalogue_AttributeProperties/op:PropertyName',$ns)
            if($existing.GetAttribute('typeName') -ne 'string' -or $null -eq $mapping -or $mapping.InnerText -ne $propertyName){
                throw "${className}.$propertyName 与现有定义冲突。"
            }
            return $false
        }
        $property=$doc.CreateElement('ECProperty',$ecns)
        $property.SetAttribute('propertyName',$propertyName)
        $property.SetAttribute('typeName','string')
        $label=if($isNipple){'短节 CEL 单元名'}else{'阀体 CEL 单元名'}
        $property.SetAttribute('displayLabel',$label)
        $attrs=$doc.CreateElement('ECCustomAttributes',$ecns)
        $opns=$ns.LookupNamespace('op')
        $catalog=$doc.CreateElement('OpenPlant_3D_Catalogue_AttributeProperties',$opns)
        NewChild $doc $catalog 'PropertyName' $propertyName $opns
        NewChild $doc $catalog 'ECExpression' '' $opns
        [void]$attrs.AppendChild($catalog)
        [void]$property.AppendChild($attrs)
        [void]$cls.AppendChild($property)
        return $true
    }

    $creation=$cls.SelectSingleNode('ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
    if($null -eq $creation){throw "$className 缺少 CREATION_ATTRIBUTE。"}
    $assembly=$creation.SelectSingleNode('op:ASSEMBLY_NAME',$ns)
    $space=$creation.SelectSingleNode('op:NAMESPACE',$ns)
    $type=$creation.SelectSingleNode('op:CLASS_NAME',$ns)
    $tool=$creation.SelectSingleNode('op:PLACEMENT_TOOL',$ns)
    $handler=$creation.SelectSingleNode('op:HANDLER_TYPE',$ns)
    if($null -eq $assembly -or $null -eq $space -or $null -eq $type -or $null -eq $tool -or $null -eq $handler -or
        $tool.InnerText -ne $valve.Tool -or $handler.InnerText -ne $valve.Handler){
        throw "$className 的原生放置工具或处理器定义与预期不符。"
    }
    $component='Cel'+$valve.Stock+'Component'
    if($assembly.InnerText -eq 'SteelSectionProbe' -and $space.InnerText -eq $pluginSpace -and
        $type.InnerText -eq $component){return $false}
    if($assembly.InnerText -ne 'Bentley.Building.Mechanical.ComponentLibrary' -or
        $space.InnerText -ne $stockSpace -or $type.InnerText -ne $valve.Stock){
        throw "$className 已配置其他处理器，停止安装。"
    }
    $assembly.InnerText='SteelSectionProbe'
    $space.InnerText=$pluginSpace
    $type.InnerText=$component
    return $true
}

function ApplyLocalInstruments($doc,$root,$ns,$ecns,$schemaName) {
    $classes=$root.SelectNodes('ec:ECClass[@typeName="GAUGE"]',$ns)
    if($classes.Count -ne 1){throw "工作集缺少唯一的 GAUGE 类：$schemaName"}
    $cls=$classes[0]
    if($schemaName -eq 'OpenPlant_3D') {
        $changed=$false
        $opns=$ns.LookupNamespace('op')
        $fields=[ordered]@{
            CELL_NAME='单元名'
            CELL_ROT_X='单元旋转X(度)'
            CELL_ROT_Y='单元旋转Y(度)'
            CELL_ROT_Z='单元旋转Z(度)'
        }
        foreach($field in $fields.Keys) {
            $matches=$cls.SelectNodes('ec:*[@propertyName="'+$field+'"]',$ns)
            if($matches.Count -gt 1){throw "GAUGE.$field 有重复定义。"}
            $prop=$matches[0]
            if($null -eq $prop) {
                $prop=$doc.CreateElement('ECProperty',$ecns)
                $prop.SetAttribute('propertyName',$field)
                $prop.SetAttribute('typeName','string')
                $prop.SetAttribute('displayLabel',$fields[$field])
                [void]$cls.AppendChild($prop)
            } elseif($prop.LocalName -ne 'ECProperty' -or $prop.GetAttribute('typeName') -ne 'string') {
                throw "GAUGE.$field 已存在，但类型不是 string，停止写入。"
            }
            $mappings=$prop.SelectNodes('ec:ECCustomAttributes/op:OpenPlant_3D_Catalogue_AttributeProperties',$ns)
            if($mappings.Count -gt 0){
                $columns=$mappings[0].SelectNodes('op:PropertyName',$ns)
                $expression=$mappings[0].SelectSingleNode('op:ECExpression',$ns)
                if($mappings.Count -ne 1 -or $columns.Count -ne 1 -or $columns[0].InnerText -cne $field -or
                    ($null -ne $expression -and ![string]::IsNullOrWhiteSpace($expression.InnerText))){
                    throw "GAUGE.$field 已有不同的规格映射，停止写入。"
                }
                $script:preview+="已具备：GAUGE.$field 及同名规格映射"
                continue
            }
            $attrs=$prop.SelectSingleNode('ec:ECCustomAttributes',$ns)
            if($null -eq $attrs){
                $attrs=$doc.CreateElement('ECCustomAttributes',$ecns)
                [void]$prop.AppendChild($attrs)
            }
            $mapping=$doc.CreateElement('OpenPlant_3D_Catalogue_AttributeProperties',$opns)
            NewChild $doc $mapping 'PropertyName' $field $opns
            NewChild $doc $mapping 'ECExpression' '' $opns
            [void]$attrs.AppendChild($mapping)
            $changed=$true
            $script:preview+="将补齐：GAUGE.$field 及同名规格映射"
        }
        return $changed
    }

    $creations=$cls.SelectNodes('ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
    if($creations.Count -ne 1){throw 'GAUGE 缺少唯一的 CREATION_ATTRIBUTE。'}
    $nodes=@{}
    foreach($field in 'ASSEMBLY_NAME','NAMESPACE','CLASS_NAME','PLACEMENT_TOOL','HANDLER_TYPE') {
        $matches=$creations[0].SelectNodes('op:'+$field,$ns)
        if($matches.Count -ne 1){throw "GAUGE 的 CREATION_ATTRIBUTE 缺少唯一的 $field。"}
        $nodes[$field]=$matches[0]
    }
    if($nodes.PLACEMENT_TOOL.InnerText -ne 'FittingPlacementTool' -or $nodes.HANDLER_TYPE.InnerText -ne 'Fitting_Closure'){
        throw 'GAUGE 放置工具或处理器类型与原厂定义不同，停止写入。'
    }
    if($nodes.ASSEMBLY_NAME.InnerText -eq 'SteelSectionProbe' -and
        $nodes.NAMESPACE.InnerText -eq 'SteelSectionProbe.LocalInstruments' -and
        $nodes.CLASS_NAME.InnerText -eq 'CelInstrumentComponent'){
        $script:preview+='已具备：GAUGE 的 CelInstrumentComponent 处理器'
        return $false
    }
    if($nodes.ASSEMBLY_NAME.InnerText -ne 'Bentley.Building.Mechanical.ComponentLibrary' -or
        $nodes.NAMESPACE.InnerText -ne 'Bentley.Building.Mechanical.ComponentLibrary.Fittings.Round' -or
        $nodes.CLASS_NAME.InnerText -ne 'InstrumentGauge'){
        throw 'GAUGE 已有非原厂处理器，停止写入。'
    }
    $nodes.ASSEMBLY_NAME.InnerText='SteelSectionProbe'
    $nodes.NAMESPACE.InnerText='SteelSectionProbe.LocalInstruments'
    $nodes.CLASS_NAME.InnerText='CelInstrumentComponent'
    $script:preview+='将写入：GAUGE 的 CelInstrumentComponent 处理器'
    return $true
}

function BuildSurfaceInstrumentNode($doc,$root,$ns,$ecns,$schemaName) {
    $class='SSP_SURFACE_INSTRUMENT'
    $node=$doc.CreateElement('ECClass',$ecns)
    $node.SetAttribute('typeName',$class)
    if($schemaName -eq 'OpenPlant_3D'){
        if(!$root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT_LOCATION"]',$ns)){throw '缺少基类 SUPPORT_LOCATION。'}
        $node.SetAttribute('isDomainClass','True')
        $node.SetAttribute('displayLabel','外贴式仪表')
        NewChild $doc $node 'BaseClass' 'SUPPORT_LOCATION' $ecns
        foreach($entry in @(@('SSP_INSTRUMENT_TAG','仪表位号'),@('SSP_INSTRUMENT_CELL','外形单元'))){
            $property=$doc.CreateElement('ECProperty',$ecns)
            $property.SetAttribute('propertyName',$entry[0])
            $property.SetAttribute('typeName','string')
            $property.SetAttribute('displayLabel',$entry[1])
            [void]$node.AppendChild($property)
        }
        return $node
    }
    $node.SetAttribute('isDomainClass','False')
    $attrs=$doc.CreateElement('ECCustomAttributes',$ecns)
    [void]$node.AppendChild($attrs)
    if($schemaName -eq 'OpenPlant_3D_Supplemental_Modeling'){
        $stock=$root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT_LOCATION"]/ec:ECCustomAttributes/op:CREATION_ATTRIBUTE',$ns)
        if(!$stock){throw 'SUPPORT_LOCATION 缺少原生创建属性。'}
        $creation=$stock.CloneNode($true)
        if($creation.SelectSingleNode('op:HANDLER_TYPE',$ns).InnerText -ne 'Support'){
            throw 'SUPPORT_LOCATION 缺少原生 Support 处理器。'
        }
        $creation.SelectSingleNode('op:ASSEMBLY_NAME',$ns).InnerText='SteelSectionProbe'
        $creation.SelectSingleNode('op:NAMESPACE',$ns).InnerText='SteelSectionProbe'
        $creation.SelectSingleNode('op:CLASS_NAME',$ns).InnerText='SurfaceInstrumentComponent'
        [void]$attrs.AppendChild($creation)
        return $node
    }

    # Keep the support's calculated attachment position and parent relationship.
    $ie=$root.SelectSingleNode('ec:ECClass[@typeName="SUPPORT"]/ec:ECCustomAttributes/iso:IE_Component',$ns)
    if(!$ie -or $ie.SelectSingleNode('iso:IE_TYPE',$ns).InnerText -ne 'CT_SUPPORT'){
        throw 'SUPPORT 缺少原生 CT_SUPPORT 出图映射。'
    }
    $component=$ie.CloneNode($true)
    $component.SelectSingleNode('iso:ECX_IE_SYMBOL',$ns).InnerText='"GAUGEBW"'
    $component.SelectSingleNode('iso:ECX_IE_ITEMCODE',$ns).InnerText='this.GetClass().Name & this.SSP_INSTRUMENT_TAG'
    [void]$attrs.AppendChild($component)
    $stockLabels=$root.SelectSingleNode('ec:ECClass[@typeName="PLANT_BASE_OBJECT"]/ec:ECCustomAttributes/iso:BOM_LABELS',$ns)
    if(!$stockLabels){throw '缺少 ISO 标签基准。'}
    $labels=$stockLabels.CloneNode($true)
    $tag=$labels.SelectSingleNode('iso:OTH_ATTRIBUTES/iso:BOM_ATTR_STRUCT[iso:NAME="IE_TAG"]/iso:ECX_VALUE',$ns)
    if(!$tag){throw '缺少 ISO IE_TAG 映射。'}
    $tag.InnerText='this.SSP_INSTRUMENT_TAG'
    [void]$attrs.AppendChild($labels)
    return $node
}

function AddSurfaceInstrumentStylePlan([string]$stylePath) {
    $path=(Resolve-Path -LiteralPath $stylePath).ProviderPath
    $pcfPath=Join-Path (Split-Path -Parent $path) 'pcf.ini'
    if(!(Select-String -LiteralPath $pcfPath -Pattern '^\s*GAUGE\*\*\s*=\s*INSTRUMENT-DIAL' -Quiet)){
        throw "所选样式缺少既有 GAUGE 仪表符号：$pcfPath"
    }
    $beforeHash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $doc=New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace=$true
    $doc.Load($path)
    $instrument=$doc.SelectNodes('//entry[name="Instrument Tags" and include="EC_CLASS=GAUGE"]')
    $support=$doc.SelectNodes('//entry[name="Support Tag Labels" and include="IE_TYPE=CT_SUPPORT"]')
    if($doc.DocumentElement.LocalName -ne 'isoConfig' -or $instrument.Count -ne 1 -or $support.Count -ne 1){
        throw "所选样式缺少唯一的仪表标签或支架标签：$path"
    }
    $classFilter='EC_CLASS=SSP_SURFACE_INSTRUMENT'
    $excluded=$support[0].SelectSingleNode('exclude')
    if(!$excluded -or ($excluded.InnerText.Trim() -and $excluded.InnerText -ne $classFilter)){
        throw "支架标签已有其他排除条件，无法自动合并：$path"
    }
    $entry=$instrument[0].CloneNode($true)
    $entry.SelectSingleNode('id').InnerText='b015d2fa-f93e-4274-a8ef-c3aa07c67245'
    $entry.SelectSingleNode('name').InnerText='Surface Instrument Tags'
    $entry.SelectSingleNode('include').InnerText=$classFilter
    $entry.SelectSingleNode('text').InnerText='$(IE_TAG)'
    $entry.SelectSingleNode('exclude').IsEmpty=$true
    $existing=$doc.SelectNodes('//entry[id="b015d2fa-f93e-4274-a8ef-c3aa07c67245" or name="Surface Instrument Tags"]')
    if($existing.Count -gt 1){throw "存在多个外贴式仪表标签：$path"}
    if($existing.Count -eq 1){
        $comparison=$existing[0].CloneNode($true)
        $comparisonExclude=$comparison.SelectSingleNode('exclude')
        if($comparisonExclude -and !$comparisonExclude.HasChildNodes){$comparisonExclude.IsEmpty=$true}
        $differences=@()
        foreach($name in @('type','cellName','flags','PlaceLabel')){
            $actualField=$comparison.SelectSingleNode($name)
            $expectedField=$entry.SelectSingleNode($name)
            if(!$actualField -or !$expectedField -or $actualField.SelectSingleNode('*') -or $expectedField.SelectSingleNode('*')){continue}
            $actualValue=$actualField.InnerText.Trim()
            $expectedValue=$expectedField.InnerText.Trim()
            if($actualValue -cne $expectedValue){
                $differences+="$name（现有 '$actualValue'，模板 '$expectedValue'）"
                if($expectedField.IsEmpty){$actualField.IsEmpty=$true}
                else{$actualField.InnerText=$expectedField.InnerText}
            }
        }
        if($comparison.OuterXml -ne $entry.OuterXml){
            throw "外贴式仪表标签的关键字段或节点结构与预期不一致：$path"
        }
        if($differences.Count){
            $script:preview+="提示：保留项目现有标签样式。与模板不同的字段：$($differences -join '、')。"
        }
    }
    if($existing.Count -eq 1 -and $excluded.InnerText -eq $classFilter){
        $script:preview+="已安装：外贴式仪表 ISO 标签（$path）"
        return
    }
    if(!$existing.Count){[void]$instrument[0].ParentNode.InsertAfter($entry,$instrument[0])}
    $excluded.InnerText=$classFilter
    $script:plans+=@{Path=$path;Document=$doc;BeforeSHA256=$beforeHash}
    $script:preview+="将写入：外贴式仪表 ISO 标签（$path）"
}

function AddSurfaceInstrumentReportPlan([string]$stylePath) {
    $path=Join-Path (Split-Path -Parent $stylePath) 'rep_sortgroups.txt'
    $beforeHash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    # Read the ASCII directives without changing the bytes of existing report headers.
    $bytes=[IO.File]::ReadAllBytes($path)
    $encoding=[Text.Encoding]::GetEncoding(28591)
    if($bytes.Length -ge 2 -and $bytes[0] -eq 0xff -and $bytes[1] -eq 0xfe){$encoding=[Text.Encoding]::Unicode}
    if($bytes.Length -ge 2 -and $bytes[0] -eq 0xfe -and $bytes[1] -eq 0xff){$encoding=[Text.Encoding]::BigEndianUnicode}
    $content=$encoding.GetString($bytes)
    $groups=[regex]::Matches($content,'(?im)^(?:\uFEFF|\xEF\xBB\xBF)?[^\S\r\n]*SORTGROUP[^\S\r\n]*=[^\S\r\n]*(?<name>\w+)[^\S\r\n]*(?<eol>\r?\n|\z)')
    $fittings=$groups | Where-Object {$_.Groups['name'].Value -eq 'FITTINGS'} | Select-Object -First 1
    $supports=$groups | Where-Object {$_.Groups['name'].Value -eq 'SUPPORTS'} | Select-Object -First 1
    if(!$fittings -or !$supports -or $fittings.Index -ge $supports.Index){
        throw "ISO 材料分组缺少位于 SUPPORTS 之前的 FITTINGS：$path"
    }
    $next=$groups | Where-Object {$_.Index -gt $fittings.Index} | Select-Object -First 1
    $rules=[regex]::Matches($content,'(?im)^[^\S\r\n]*RULE[^\S\r\n]*=[^\S\r\n]*EC_CLASS[^\S\r\n]*=[^\S\r\n]*SSP_SURFACE_INSTRUMENT[^\S\r\n]*\r?$')
    if($rules.Count -gt 0){
        if($rules.Count -ne 1 -or $rules[0].Index -lt $fittings.Index -or $rules[0].Index -ge $next.Index){
            throw "外贴式仪表已存在于其他 ISO 材料分组或有重复规则：$path"
        }
        $script:preview+="已安装：外贴式仪表 ISO 材料归入 FITTINGS（$path）"
        return
    }
    $eol=$fittings.Groups['eol'].Value
    $content=$content.Insert($fittings.Index+$fittings.Length,"  RULE = EC_CLASS=SSP_SURFACE_INSTRUMENT$eol")
    $script:plans+=@{Path=$path;Bytes=$encoding.GetBytes($content);BeforeSHA256=$beforeHash}
    $script:preview+="将写入：外贴式仪表 ISO 材料归入 FITTINGS（$path）"
}

foreach($name in $names) {
    $path=Join-Path $directory ($name+'.01.08.ecschema.xml')
    if(-not [IO.File]::Exists($path)){throw "缺少 Schema：$path"}
    $beforeHash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $doc=New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace=$true
    $doc.Load($path)
    $root=$doc.DocumentElement
    if($root.LocalName -ne 'ECSchema' -or $root.GetAttribute('schemaName') -ne $name){throw "Wrong schema: $path"}
    $ecns=$root.NamespaceURI
    $ns=New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('ec',$ecns); $ns.AddNamespace('op','OpenPlant_CustomAttributes.08.11'); $ns.AddNamespace('iso','OpenPlant_IsoExtractor_Custom_Attributes.01.08')
    $changed=$false
    if($doSurfaceInstrument) {
        $expected=BuildSurfaceInstrumentNode $doc $root $ns $ecns $name
        $existing=$root.SelectNodes('ec:ECClass[@typeName="SSP_SURFACE_INSTRUMENT"]',$ns)
        if($existing.Count -gt 1 -or ($existing.Count -eq 1 -and $existing[0].OuterXml -ne $expected.OuterXml)){
            throw "已有不同的 SSP_SURFACE_INSTRUMENT 定义：$path"
        }
        if(!$existing.Count) {
            [void]$root.AppendChild($doc.CreateWhitespace("`r`n    "))
            [void]$root.AppendChild($expected)
            [void]$root.AppendChild($doc.CreateWhitespace("`r`n"))
            $changed=$true
            $preview+="将写入：SSP_SURFACE_INSTRUMENT（$name）"
        } else {$preview+="已安装：SSP_SURFACE_INSTRUMENT（$name）"}
    }
    if($doLocalInstruments -and (ApplyLocalInstruments $doc $root $ns $ecns $name)){$changed=$true}
    foreach($nativeValve in $nativeValves) {
        if($name -eq 'OpenPlant_3D' -and $nativeValve.InheritBinding){continue}
        if(ApplyNativeValveCel $doc $root $ns $ecns $name $nativeValve){
            $changed=$true
            $preview+="将写入：$($nativeValve.Class) CEL（$name）"
        } else {$preview+="已安装：$($nativeValve.Class) CEL（$name）"}
    }
    if($doTrunnion){ if(ApplyTrunnion $doc $root $ns $ecns $name){$changed=$true} }
    if($doPipeClamp) {
        $matches=$root.SelectNodes('ec:ECClass[@typeName="SSP_PIPE_CLAMP"]',$ns)
        if($matches.Count -gt 1){throw "存在多个 SSP_PIPE_CLAMP：$path"}
        if($matches.Count -eq 1) {
            $existing=$matches[0]
            $expected=BuildPipeClampNode $doc $root $ns $ecns $name
            $currentXml=New-Object System.Xml.XmlDocument
            $currentXml.LoadXml($existing.OuterXml)
            $expectedXml=New-Object System.Xml.XmlDocument
            $expectedXml.LoadXml($expected.OuterXml)
            if($currentXml.DocumentElement.OuterXml -cne $expectedXml.DocumentElement.OuterXml){
                $difference=if($name -eq 'OpenPlant_3D_Supplemental_Isometrics_Isoextractor'){
                    Get-PipeClampSortCodeDifference $currentXml.DocumentElement $expectedXml.DocumentElement $ns
                }
                if(!$difference){throw "Existing SSP_PIPE_CLAMP conflicts in $path; manual review required."}
                $preview+="提示：$difference。保留项目现有定义。"
            }
            $preview+="已安装：SSP_PIPE_CLAMP（$name）"
        } else {
            $node=BuildPipeClampNode $doc $root $ns $ecns $name
            [void]$root.AppendChild($doc.CreateWhitespace("`r`n    "))
            [void]$root.AppendChild($node)
            [void]$root.AppendChild($doc.CreateWhitespace("`r`n"))
            $changed=$true
            $preview+="将写入：SSP_PIPE_CLAMP（$name）"
        }
    }
    if($doValveActuator) {
        $expected=BuildValveActuatorNode $doc $root $ns $ecns $name
        if($null -ne $expected) {
            $existing=$root.SelectSingleNode('ec:ECClass[@typeName="SSP_CEL_VALVE_ACTUATOR"]',$ns)
            if($null -ne $existing) {
                if($existing.OuterXml -ne $expected.OuterXml){throw "Existing SSP_CEL_VALVE_ACTUATOR conflicts in $path; manual review required."}
                $preview+="已安装：SSP_CEL_VALVE_ACTUATOR（$name）"
            } else {
                [void]$root.AppendChild($doc.CreateWhitespace("`r`n    "))
                [void]$root.AppendChild($expected)
                [void]$root.AppendChild($doc.CreateWhitespace("`r`n"))
                $changed=$true
                $preview+="将写入：SSP_CEL_VALVE_ACTUATOR（$name）"
            }
        }
    }
    if($changed){$plans+=@{Path=$path;Document=$doc;BeforeSHA256=$beforeHash}}
}

if($doSurfaceInstrument){
    foreach($style in @($IsoStylePath | ForEach-Object { (Resolve-Path -LiteralPath $_).ProviderPath } | Select-Object -Unique)){
        AddSurfaceInstrumentStylePlan $style
        AddSurfaceInstrumentReportPlan $style
    }
}

$preview | ForEach-Object { Write-Output $_ }

if(-not $Apply -or $plans.Count -eq 0){
    if($plans.Count -eq 0){Write-Output '无需修改：所选功能的配置均已安装。'}
    return
}
if([string]::IsNullOrWhiteSpace($BackupDirectory)){throw '-Apply 必须指定 -BackupDirectory。'}
# Schema 和标签仍需关闭 OPM。仅更新报表分组时，等待轴测生成器退出即可。
$isOfflineFixture=$directory -match '[\\/]Development[\\/].+[\\/]obj([\\/]|$)'
if(!$isOfflineFixture){
    $hasXmlPlans=@($plans | Where-Object {$_.ContainsKey('Document')}).Count -gt 0
    $running=Get-Process -ErrorAction SilentlyContinue | Where-Object {-not $_.HasExited}
    if($hasXmlPlans -and ($running | Where-Object ProcessName -match '^(OpenPlantModeler|ustation)$')){throw '请先关闭 OPM 再安装 Schema 或 ISO 标签。'}
    if(($plans | Where-Object {$_.ContainsKey('Bytes')}) -and ($running | Where-Object ProcessName -match 'OpenPlantIsoExtractor|Bentley\.Isometrics\.Processor|Isogen')){throw '请等当前轴测生成结束再更新材料分组。'}
}
$backupRoot=[IO.Path]::GetFullPath($BackupDirectory)
[void][IO.Directory]::CreateDirectory($backupRoot)
$receipt=@()
try {
    # 先把所有改动写到临时文件并校验，全部就绪后才替换。
    foreach($plan in $plans) {
        $backup=Join-Path $backupRoot ([IO.Path]::GetFileName($plan.Path)+'.'+[Guid]::NewGuid().ToString('N')+'.bak')
        [IO.File]::Copy($plan.Path,$backup,$false)
        if((Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash -ne $plan.BeforeSHA256){throw '备份校验失败。'}
        $plan.Backup=$backup
        $plan.Temporary=$plan.Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
        if($plan.ContainsKey('Bytes')){
            [IO.File]::WriteAllBytes($plan.Temporary,$plan.Bytes)
        } else {
            $settings=New-Object System.Xml.XmlWriterSettings
            $settings.Encoding=New-Object System.Text.UTF8Encoding($false)
            $settings.Indent=$false
            $settings.NewLineHandling=[System.Xml.NewLineHandling]::None
            $writer=[System.Xml.XmlWriter]::Create($plan.Temporary,$settings)
            try{$plan.Document.Save($writer)}finally{$writer.Dispose()}
            $check=New-Object System.Xml.XmlDocument
            $check.Load($plan.Temporary)
        }
    }
    foreach($plan in $plans) {
        if((Get-FileHash -LiteralPath $plan.Path -Algorithm SHA256).Hash -ne $plan.BeforeSHA256){throw '准备期间配置文件被修改，停止写入。'}
        [IO.File]::Replace($plan.Temporary,$plan.Path,[System.Management.Automation.Language.NullString]::Value)
        $plan.Applied=$true
        $plan.AfterSHA256=(Get-FileHash -LiteralPath $plan.Path -Algorithm SHA256).Hash
        $receipt+=@{Schema=$plan.Path;Backup=$plan.Backup;BeforeSHA256=$plan.BeforeSHA256;AfterSHA256=$plan.AfterSHA256}
    }
} catch {
    $failure=$_
    $rollbackErrors=@()
    foreach($plan in $plans) {
        if($plan.Applied) {
            try {
                if((Get-FileHash -LiteralPath $plan.Path -Algorithm SHA256).Hash -ne $plan.AfterSHA256){throw '写入后文件又被改动，拒绝回滚覆盖。'}
                [IO.File]::Copy($plan.Backup,$plan.Path,$true)
            } catch { $rollbackErrors+=$_.Exception.Message }
        }
    }
    if($rollbackErrors.Count){throw ($failure.Exception.Message+' 回滚未完成：'+($rollbackErrors -join '; '))}
    throw $failure
} finally {
    foreach($plan in $plans){if($plan.Temporary -and [IO.File]::Exists($plan.Temporary)){[IO.File]::Delete($plan.Temporary)}}
}
$receiptPath=Join-Path $backupRoot ('NativeSupportEditing-'+[Guid]::NewGuid().ToString('N')+'.json')
$receipt | ConvertTo-Json | Set-Content -LiteralPath $receiptPath -Encoding UTF8
Write-Output ('配置安装完成。收据：'+$receiptPath)
