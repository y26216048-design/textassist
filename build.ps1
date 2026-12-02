param(
    [string]$EnginePath,
    [string]$OutputPath = (Join-Path $PSScriptRoot 'artifacts\TextAssist')
)
$ErrorActionPreference = 'Stop'
dotnet publish (Join-Path $PSScriptRoot 'src\TextAssist.Windows\TextAssist.csproj') -c Release -r win-x64 --self-contained true -o $OutputPath --nologo
if ($LASTEXITCODE -ne 0) { throw 'Сборка TextAssist не завершилась.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md'), (Join-Path $PSScriptRoot 'THIRD-PARTY.md') -Destination $OutputPath -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs'), (Join-Path $PSScriptRoot 'licenses') -Destination $OutputPath -Recurse -Force
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'native') -File | Where-Object Extension -In '.dll','.exe' | Copy-Item -Destination $OutputPath -Force
if ($EnginePath) {
    if (!(Test-Path -LiteralPath $EnginePath -PathType Container)) { throw 'Каталог движков не найден.' }
    New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath 'engine') | Out-Null
    Get-ChildItem -LiteralPath $EnginePath | Copy-Item -Destination (Join-Path $OutputPath 'engine') -Recurse -Force
}
$voice = Join-Path $PSScriptRoot 'runtime\engine\voice'
if (!(Test-Path -LiteralPath (Join-Path $voice 'vosk-model-small-ru-0.22\am\final.mdl'))) { & (Join-Path $PSScriptRoot 'prepare-voice.ps1') }
New-Item -ItemType Directory -Force -Path (Join-Path $OutputPath 'engine') | Out-Null
Copy-Item -LiteralPath $voice -Destination (Join-Path $OutputPath 'engine') -Recurse -Force
Write-Output "Готово: $OutputPath"
