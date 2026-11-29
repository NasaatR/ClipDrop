$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path $PSScriptRoot -Parent
$compiler = Get-Command makensis -ErrorAction SilentlyContinue
$compilerPath = if ($compiler) { $compiler.Source } else { "${env:ProgramFiles(x86)}/NSIS/makensis.exe" }
if (!(Test-Path $compilerPath)) { throw 'NSIS 3 was not found on the build machine. End users do not need it.' }
Push-Location $projectRoot
try {
    python scripts/package-installer.py --makensis $compilerPath --nsis-dir (Split-Path $compilerPath -Parent)
    if ($LASTEXITCODE -ne 0) { throw 'Windows installer build failed' }
} finally { Pop-Location }
