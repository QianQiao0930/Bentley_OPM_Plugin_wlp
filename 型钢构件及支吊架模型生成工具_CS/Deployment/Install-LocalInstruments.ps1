# 部署本地仪表组件处理器（SteelSectionProbe）。
# 将 Release 构建产物同步到本机 standards.cfg 登记的部署目录。
# 用法：先 dotnet build -c Release，再在 OPM 全部关闭的情况下运行本脚本。
$ErrorActionPreference = 'Stop'

$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$source  = Join-Path $project 'bin\Release\net48'
$target  = Join-Path (Split-Path -Parent $project) 'SteelSectionProbe\net48'
$files   = @('SteelSectionProbe.dll', 'SteelSectionProbe.pdb')

if (Get-Process OpenPlantModeler -ErrorAction SilentlyContinue) {
    throw '请先完全退出 OpenPlant Modeler，否则 DLL 被占用。'
}
foreach ($name in $files) {
    $from = Join-Path $source $name
    if (-not (Test-Path -LiteralPath $from -PathType Leaf)) {
        throw "缺少构建产物：$from（先跑 dotnet build -c Release）"
    }
}

New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($name in $files) {
    $from = Join-Path $source $name
    $to = Join-Path $target $name
    Copy-Item -LiteralPath $from -Destination $to -Force
    $sourceHash = (Get-FileHash -LiteralPath $from -Algorithm SHA256).Hash
    $targetHash = (Get-FileHash -LiteralPath $to -Algorithm SHA256).Hash
    if ($sourceHash -ne $targetHash) { throw "复制后哈希不一致：$to" }
}
Write-Output ("已同步 {0}" -f $target)

$dllHash = (Get-FileHash -LiteralPath (Join-Path $source 'SteelSectionProbe.dll') -Algorithm SHA256).Hash
Write-Output ''
Write-Output "SteelSectionProbe.dll SHA256 = $dllHash"
Write-Output '注册变量：standards.cfg 的 MS_ADDINPATH / MS_DGNAPPS（自动加载）'
