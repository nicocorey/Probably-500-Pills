param(
    [string] $GameRoot = 'D:\Steam\steamapps\common\Probably Stolen',
    [switch] $IncludeLunSir,
    [switch] $Beta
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
$package = Join-Path $PSScriptRoot '..\Mods\DreamDustPackaging'
if ($Beta) {
    $betaPackage = Join-Path $PSScriptRoot '..\Beta\Mods\DreamDustPackaging'
    New-Item -Path $betaPackage -ItemType Directory -Force | Out-Null
    Get-ChildItem -LiteralPath $package -Force | Where-Object { $_.Extension -ne '.dll' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $betaPackage -Recurse -Force }
    $package = $betaPackage
}
$output = Join-Path $package 'DreamDustPackaging.dll'
& $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 "/out:$output" @references $source $randomStock $certification $quickSell $betterCashier
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }

if ($Beta) {
    $manifestPath = Join-Path $package 'manifest.xml'
    [xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8
    $manifest.Manifest.Name = 'Probably 500 Pills Beta'
    $manifest.Manifest.ModVersion = '0.2.45-beta.4'
    $manifest.Manifest.Description += [Environment]::NewLine + 'Beta build.'
    $versions = $manifest.Manifest.SelectSingleNode('GameVersions')
    $versions.RemoveAll()
    $version = $manifest.CreateElement('Version')
    $version.InnerText = '1.0.0.16'
    [void]$versions.AppendChild($version)
    $manifest.Save($manifestPath)

    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $package 'Localization') -Filter '*.csv' -File) {
        $localization = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
        $localization = $localization -replace '(?m)^(mod_name,"[^"\r\n]+)"', '$1 Beta"'
        [IO.File]::WriteAllText($file.FullName, $localization, [Text.UTF8Encoding]::new($false))
    }
}

if ($IncludeLunSir) {
    $compatibility = Join-Path $PSScriptRoot '..\Compatibility\LunSirPromotion'
    $source = Join-Path $compatibility 'LunSirPromotion.cs'
    $output = Join-Path $compatibility 'LunSirPromotion.dll'
    & $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /codepage:65001 "/out:$output" @references $source
    if ($LASTEXITCODE -ne 0) { throw "LunSir compilation failed ($LASTEXITCODE)" }
}
