# Build SchemaPatcher.exe with PyInstaller inside an isolated venv (.build-venv); output: dist\SchemaPatcher.exe
[CmdletBinding()]
param(
    [string]$Python = "$env:LOCALAPPDATA\Programs\Python\Python312\python.exe"
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not (Test-Path -LiteralPath $Python)) { throw "Python not found: $Python (use -Python <path to python.exe with tkinter>)" }
$venv = Join-Path $root '.build-venv'
$venvPython = Join-Path $venv 'Scripts\python.exe'
if (-not (Test-Path -LiteralPath $venvPython)) {
    & $Python -m venv $venv
    if ($LASTEXITCODE -ne 0) { throw 'venv creation failed' }
}
& $venvPython -m pip install --disable-pip-version-check --quiet --upgrade pyinstaller
if ($LASTEXITCODE -ne 0) { throw 'pip install pyinstaller failed' }
Push-Location $root
try {
    $icon = Join-Path $root 'schema_patcher\icon.ico'
    & $venvPython -m PyInstaller --noconfirm --clean --onedir --windowed --name SchemaPatcher `
        --icon $icon --add-data "$icon`:schema_patcher" `
        --distpath (Join-Path $root 'build\bundle') --workpath (Join-Path $root 'build') --specpath (Join-Path $root 'build') `
        (Join-Path $root 'SchemaPatcher.py')
    if ($LASTEXITCODE -ne 0) { throw 'PyInstaller failed' }
} finally { Pop-Location }
# Publish the executable and its runtime together. Preserve existing logs.
$bundle = Join-Path $root 'build\bundle\SchemaPatcher'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$targets = @($dist)
$legacy = Join-Path $dist 'SchemaPatcher'
if (Test-Path -LiteralPath (Join-Path $legacy 'SchemaPatcher.exe')) { $targets += $legacy }
foreach ($target in $targets) {
    Copy-Item -LiteralPath (Join-Path $bundle '_internal') -Destination $target -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $bundle 'SchemaPatcher.exe') -Destination $target -Force
}
$exe = Join-Path $root 'dist\SchemaPatcher.exe'
Write-Output ("Built: $exe")
Write-Output ("SHA256: " + (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash)
