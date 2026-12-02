param([string]$Destination = (Join-Path $PSScriptRoot 'runtime\engine\voice'))
$ErrorActionPreference = 'Stop'
$archive = Join-Path $PSScriptRoot 'artifacts\downloads\vosk-model-small-ru-0.22.zip'
$expected = '961D5FF98A17F4AA6DE69864D0AA71FA5BAC682301D2B5D17A3F24C5C99A46D4'
New-Item -ItemType Directory -Force -Path (Split-Path $archive), $Destination | Out-Null
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri 'https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip' -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Не совпала контрольная сумма модели Vosk.' }
Expand-Archive -LiteralPath $archive -DestinationPath $Destination -Force
Write-Output "Модель голоса готова: $Destination"
