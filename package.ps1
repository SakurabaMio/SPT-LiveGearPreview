[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$GamePath = 'D:\Games\Client.0.16.9.5.40743'
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -GamePath $GamePath | Out-Null

$version = '1.2.0'
$dllPath = Join-Path $PSScriptRoot 'artifacts\bin\LiveGearPreview.dll'
$stageRoot = Join-Path $PSScriptRoot 'artifacts\package'
$pluginsDir = Join-Path $stageRoot 'BepInEx\plugins'
$zipPath = Join-Path $PSScriptRoot ('artifacts\dist\LiveGearPreview-' + $version + '.zip')

if (Test-Path -LiteralPath $stageRoot) {
    Remove-Item -LiteralPath $stageRoot -Recurse -Force
}
$null = New-Item -ItemType Directory -Path $pluginsDir -Force
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $zipPath) -Force

Copy-Item -LiteralPath $dllPath -Destination (Join-Path $pluginsDir 'LiveGearPreview.dll') -Force

if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
Compress-Archive -Path (Join-Path $stageRoot 'BepInEx') -DestinationPath $zipPath -CompressionLevel Optimal
Get-Item -LiteralPath $zipPath
