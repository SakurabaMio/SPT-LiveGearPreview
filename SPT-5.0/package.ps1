[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$GamePath = 'D:\Games\Client.1.3.5.1.48982'
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -GamePath $GamePath | Out-Null

$dllPath = Join-Path $PSScriptRoot 'artifacts\bin\LiveGearPreview.dll'
$version = [System.Reflection.AssemblyName]::GetAssemblyName($dllPath).Version.ToString(3)
$dist = Join-Path $PSScriptRoot 'artifacts\dist'
$null = New-Item -ItemType Directory -Path $dist -Force
$zipPath = Join-Path $dist "LiveGearPreview-$version-SPT-5.0.zip"
$temp = Join-Path $dist ([IO.Path]::GetRandomFileName())

Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $archive = [IO.Compression.ZipFile]::Open($temp, 'Create')
    try {
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dllPath, 'BepInEx/plugins/LiveGearPreview.dll')
    } finally {
        $archive.Dispose()
    }
    Move-Item -LiteralPath $temp -Destination $zipPath -Force
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
}
Get-Item -LiteralPath $zipPath
