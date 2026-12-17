[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$GamePath = 'D:\Games\Client.0.16.9.5.40743',
    [switch]$Diagnostics
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$core = Join-Path $game 'BepInEx\core'
$managed = Join-Path $game 'EscapeFromTarkov_Data\Managed'

$coreDlls = @('BepInEx.dll', '0Harmony.dll') | ForEach-Object { Join-Path $core $_ }
$managedDlls = @(
    'AnimationSystem.Types.dll',
    'Assembly-CSharp.dll',
    'Newtonsoft.Json.dll',
    'Assembly-CSharp-firstpass.dll',
    'Comfort.dll',
    'Comfort.Unity.dll',
    'ItemComponent.Types.dll',
    'ItemTemplate.Types.dll',
    'Sirenix.OdinInspector.Attributes.dll',
    'Sirenix.Serialization.dll',
    'UnityEngine.dll',
    'UnityEngine.CoreModule.dll',
    'UnityEngine.AnimationModule.dll',
    'UnityEngine.IMGUIModule.dll',
    'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.TextRenderingModule.dll',
    'UnityEngine.UI.dll',
    'UnityEngine.UIModule.dll',
    'netstandard.dll'
) | ForEach-Object { Join-Path $managed $_ }

$assemblies = @($coreDlls + $managedDlls)
foreach ($assembly in $assemblies) {
    if (!(Test-Path -LiteralPath $assembly -PathType Leaf)) {
        throw "Missing build reference: $assembly"
    }
}

$outputDirectory = Join-Path $PSScriptRoot 'artifacts\bin'
$compilerOptions = @()
if ($Diagnostics) {
    $outputDirectory = Join-Path $PSScriptRoot 'artifacts\diagnostics'
    $compilerOptions += '/define:PREVIEW_DIAGNOSTICS'
}
$null = New-Item -ItemType Directory -Path $outputDirectory -Force
$outDll = Join-Path $outputDirectory 'LiveGearPreview.dll'

$references = @($assemblies | ForEach-Object { '/reference:' + $_ })
$sources = @(
    (Join-Path $PSScriptRoot 'src\Localization.cs'),
    (Join-Path $PSScriptRoot 'src\ReflectionCache.cs'),
    (Join-Path $PSScriptRoot 'src\SlotLayoutManager.cs'),
    (Join-Path $PSScriptRoot 'src\LayoutEditorWindow.cs'),
    (Join-Path $PSScriptRoot 'src\GearModelController.cs'),
    (Join-Path $PSScriptRoot 'src\PreviewCamera.cs'),
    (Join-Path $PSScriptRoot 'src\Showcase.cs'),
    (Join-Path $PSScriptRoot 'src\PresetBar.cs'),
    (Join-Path $PSScriptRoot 'src\LayoutControl.cs'),
    (Join-Path $PSScriptRoot 'src\ControlEditor.cs'),
    (Join-Path $PSScriptRoot 'src\Patches.cs'),
    (Join-Path $PSScriptRoot 'src\Plugin.cs')
)

# EFT ships Newtonsoft.Json targeting netstandard 2.0 with the Unity 2.1 facade.
& $compiler /nologo /codepage:65001 /target:library /optimize+ /warnaserror+ /warnaserror-:1701 $compilerOptions ('/out:' + $outDll) $references $sources
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

Get-Item -LiteralPath $outDll
