param(
    [string]$Game = (Join-Path $PSScriptRoot 'Hulin-Radmin-Test'),
    [string]$Output = (Join-Path $PSScriptRoot 'TheBackroomsWorkshop.dll')
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game "BackroomsRPG_Data/Managed"
$compiler = "C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$references = @('mscorlib', 'System', 'System.Core', 'netstandard', 'UnityEngine',
    'UnityEngine.CoreModule', 'UnityEngine.IMGUIModule', 'UnityEngine.TextRenderingModule',
    'UnityEngine.UIModule', 'UnityEngine.UI', 'Unity.InputSystem')
$references = $references | ForEach-Object { "/reference:$managed/$_.dll" }
$sources = @('BackroomsWorkshop.cs', 'WorkshopAdventure.cs', 'WorkshopBench.cs',
    'WorkshopCombatTest.cs', 'WorkshopGame.cs', 'WorkshopPanel.cs', 'WorkshopCritical.cs', 'CharacterPackLookup.cs')
$sources = $sources | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /noconfig /nostdlib+ /codepage:65001 /target:library /optimize+ "/out:$Output" @references "/reference:$Game/BepInEx/core/BepInEx.dll" "/reference:$Game/BepInEx/core/0Harmony.dll" @sources
if ($LASTEXITCODE) { exit $LASTEXITCODE }
