[CmdletBinding()]
param(
    [string]$GamePath = 'D:\Games\Client.1.3.5.1.48982',
    [switch]$Diagnostics
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
foreach ($file in @('core\BepInEx.Unity.IL2CPP.dll', 'core\Il2CppInterop.Runtime.dll',
                    'interop\Assembly-CSharp.dll', 'interop\Il2Cppmscorlib.dll')) {
    $reference = Join-Path $game "BepInEx\$file"
    if (!(Test-Path -LiteralPath $reference -PathType Leaf)) {
        throw "Missing SPT 5.0 reference: $reference. Run the SPT client once to generate interop assemblies."
    }
}

$project = Join-Path $PSScriptRoot 'LiveGearPreview.csproj'
$output = Join-Path $PSScriptRoot 'artifacts\bin'
if ($Diagnostics) { $output = Join-Path $PSScriptRoot 'artifacts\diagnostics' }
& dotnet build $project -c Release -o $output "-p:GamePath=$game" "-p:Diagnostics=$Diagnostics" --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Get-Item -LiteralPath (Join-Path $output 'LiveGearPreview.dll')
