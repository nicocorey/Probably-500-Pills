[CmdletBinding()]
param(
    [ValidateSet('Menu', 'Prepare', 'Upload')]
    [string] $Action = 'Prepare',
    [string] $SteamCmd = 'D:\steamcmd\steamcmd.exe',
    [string] $ChangeNote
)

$ErrorActionPreference = 'Stop'
$workshop = $PSScriptRoot
$appId = '4348910'
$modFolder = Join-Path (Split-Path $workshop -Parent) 'Mods\DreamDustPackaging'
$manifestPath = Join-Path $modFolder 'manifest.xml'
$cover = Join-Path $workshop 'preview.png'
$idPath = Join-Path $workshop 'publishedfileid.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

if ($Action -eq 'Menu') {
    Write-Host 'Steam Workshop Publisher'
    Write-Host '1. Prepare and validate local package'
    Write-Host '2. Upload with SteamCMD'
    switch (Read-Host 'Select 1 or 2 (Enter cancels)') {
        '1' { $Action = 'Prepare' }
        '2' { $Action = 'Upload' }
        default { return }
    }
}

function ConvertTo-VdfValue([string] $Value) {
    if ($Value -match '["\r\n\x00]') {
        throw 'A VDF field contains unsupported quotation marks or newlines.'
    }
    return ($Value.Replace('\', '/'))
}

if ($Action -eq 'Upload' -and -not (Test-Path -LiteralPath $SteamCmd -PathType Leaf)) {
    throw "SteamCMD not found: $SteamCmd. Supply -SteamCmd with its full path."
}

$manifest = ([xml][IO.File]::ReadAllText($manifestPath)).Manifest
if ($manifest.ID -ne 'pps-dream-dust-packaging' -or $manifest.ModVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw 'Unexpected Mod ID or version in manifest.xml.'
}
$assembly = Join-Path $modFolder 'DreamDustPackaging.dll'
if ([string]$manifest.Assemblies.Assembly -ne 'DreamDustPackaging.dll') {
    throw 'The manifest must list DreamDustPackaging.dll.'
}
[void][Reflection.AssemblyName]::GetAssemblyName($assembly)
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Image]::FromFile($cover)
try {
    if ($image.Width -ne $image.Height -or (Get-Item -LiteralPath $cover).Length -ge 1MB) {
        throw 'preview.png must be square and under 1 MiB.'
    }
} finally {
    $image.Dispose()
}

$itemId = '0'
if (Test-Path -LiteralPath $idPath) {
    $itemId = [IO.File]::ReadAllText($idPath).Trim()
    $validId = [UInt64]0
    if ($itemId -notmatch '^[1-9]\d*$' -or -not [UInt64]::TryParse($itemId, [ref]$validId)) {
        throw 'publishedfileid.txt must contain a valid existing item ID.'
    }
}

# Each invocation builds a clean payload, so removed files cannot carry over.
$buildName = 'v{0}-{1}-{2}' -f $manifest.ModVersion, (Get-Date -Format 'yyyyMMdd-HHmmss'), ([Guid]::NewGuid().ToString('N').Substring(0, 6))
$build = Join-Path (Join-Path $workshop 'Build') $buildName
$content = Join-Path $build 'content'
$textures = Join-Path $content 'Textures\Items'
$localization = Join-Path $content 'Localization'
[void](New-Item -ItemType Directory -Force -Path $textures, $localization)

$textureFiles = @(Get-ChildItem -LiteralPath (Join-Path $modFolder 'Textures\Items') -Filter '*.png' -File)
if ($textureFiles.Count -lt 40) { throw 'Expected the 20 sealed and 20 opened textures.' }
Copy-Item -LiteralPath $textureFiles.FullName -Destination $textures
$languages = @('zh', 'en', 'ru')
foreach ($lang in $languages) {
    Copy-Item -LiteralPath (Join-Path $modFolder "Localization\$lang.csv") -Destination $localization
}
Copy-Item -LiteralPath $manifestPath, $assembly, $cover -Destination $content

$vdf = Join-Path $build 'workshop_item.vdf'
if (-not $ChangeNote) { $ChangeNote = 'v' + $manifest.ModVersion }
$lines = @(
    '"workshopitem"',
    '{',
    ('    "appid" "{0}"' -f $appId),
    ('    "publishedfileid" "{0}"' -f $itemId),
    ('    "contentfolder" "{0}"' -f (ConvertTo-VdfValue $content)),
    ('    "previewfile" "{0}"' -f (ConvertTo-VdfValue $cover)),
    ('    "title" "{0}"' -f (ConvertTo-VdfValue $manifest.Name)),
    ('    "changenote" "{0}"' -f (ConvertTo-VdfValue $ChangeNote))
)
if ($itemId -eq '0') {
    $shortDescription = ($manifest.Description -split '\r?\n', 2)[0].Trim()
    $lines += '    "visibility" "2"'
    $lines += ('    "description" "{0}"' -f (ConvertTo-VdfValue $shortDescription))
}
$lines += '}'
[IO.File]::WriteAllLines($vdf, [string[]]$lines, $utf8)

Write-Host "Prepared v$($manifest.ModVersion) | app $appId | $($textureFiles.Count) textures | $($languages.Count) locales"
Write-Host "Content: $content"
Write-Host "Workshop VDF: $vdf"
if ($itemId -eq '0') {
    Write-Host 'New Workshop item, visibility: private.'
} else {
    Write-Host "Update Workshop item $itemId (visibility managed on Steam)."
}
if ($Action -eq 'Prepare') { return }

if ((Read-Host 'Type UPLOAD to send this package to Steam') -cne 'UPLOAD') {
    Write-Host 'Upload cancelled. The local package is available above.'
    return
}
$account = (Read-Host 'Steam account login name').Trim()
if ($account -notmatch '^[A-Za-z0-9_-]+$') { throw 'Invalid Steam account login name.' }

& $SteamCmd '+login' $account '+workshop_build_item' $vdf '+quit'
$steamExit = $LASTEXITCODE
$writtenVdf = [IO.File]::ReadAllText($vdf)
$match = [regex]::Match($writtenVdf, '"publishedfileid"\s*"([1-9]\d*)"')
if ($match.Success) {
    $writtenId = $match.Groups[1].Value
    if ($itemId -ne '0' -and $writtenId -ne $itemId) { throw "Unexpected Workshop item ID: $writtenId" }
    [IO.File]::WriteAllText($idPath, $writtenId + [Environment]::NewLine, $utf8)
    Write-Host "Workshop item: https://steamcommunity.com/sharedfiles/filedetails/?id=$writtenId"
}
if ($steamExit -ne 0) {
    throw "SteamCMD exited with code $steamExit. Check its output before retrying."
}
if (-not $match.Success) {
    throw 'SteamCMD did not write an item ID. Check the console and your Workshop items before retrying.'
}
Write-Host 'Verify the result on Steam. The full description and gallery are in this folder.'
