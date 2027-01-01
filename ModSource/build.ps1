[CmdletBinding()]
param(
    [string] $GameRoot = 'D:\Steam\steamapps\common\Probably Stolen',
    [switch] $IncludeLunSir
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameRoot 'Probably Stolen_Data\Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll',
    'Assembly-CSharp.dll', '0Harmony.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll',
    'Unity.TextMeshPro.dll'
) | ForEach-Object {
    $path = Join-Path $managed $_
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing assembly: $path" }
    "/reference:$path"
}
$source = Join-Path $PSScriptRoot 'DreamDustPackaging.cs'
$randomStock = Join-Path $PSScriptRoot 'RandomPackageStock.cs'
$certification = Join-Path $PSScriptRoot 'PhagimycinCertification.cs'
$quickSell = Join-Path $PSScriptRoot 'QuickSellCaseProtection.cs'
$betterCashier = Join-Path $PSScriptRoot 'BetterCashierCompatibility.cs'
$warehouse = Join-Path $PSScriptRoot 'WarehouseSaleBudget.cs'
$package = Join-Path $PSScriptRoot '..\Mods\DreamDustPackaging'
$output = Join-Path $package 'DreamDustPackaging.dll'
& $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 "/out:$output" @references $source $randomStock $certification $quickSell $betterCashier $warehouse
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }

if ($IncludeLunSir) {
    $compatibility = Join-Path $PSScriptRoot '..\Compatibility\LunSirPromotion'
    $source = Join-Path $compatibility 'LunSirPromotion.cs'
    $output = Join-Path $compatibility 'LunSirPromotion.dll'
    & $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 "/out:$output" @references $source
    if ($LASTEXITCODE -ne 0) { throw "LunSir compilation failed ($LASTEXITCODE)" }
}
