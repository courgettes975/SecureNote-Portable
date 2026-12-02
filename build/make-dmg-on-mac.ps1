<#
.SYNOPSIS
  Produit de VRAIS fichiers .dmg (hdiutil, UDZO) a partir des archives macOS, en les fabriquant sur un Mac joignable par SSH.
.DESCRIPTION
  Pre-requis : build\publish-macos.ps1 deja lance (archives .tar.gz dans dist\macOS) et un Mac accessible par SSH
  (cle, sans mot de passe) sous le nom d'hote -MacHost (par defaut "mac", voir ~/.ssh/config).
  Chaque archive est decompressee dans un dossier temporaire du Mac (droits Unix conserves), puis
  "hdiutil create -srcfolder" fabrique l'image, rapatriee dans dist\macOS\dmg. Le dossier temporaire est supprime.
  L'image est en lecture seule une fois montee : copier le dossier hors de l'image avant d'utiliser l'application.
.EXAMPLE
  pwsh build/make-dmg-on-mac.ps1
  pwsh build/make-dmg-on-mac.ps1 -MacHost monmac -Destination D:\MAC
#>
param(
    [string]$MacHost = 'mac',
    [string]$Destination = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$macos = Join-Path $root 'dist\macOS'
$out = Join-Path $macos 'dmg'
New-Item -ItemType Directory -Force $out | Out-Null

foreach ($tar in Get-ChildItem $macos -Filter 'SecureNotePortable-*-osx-*.tar.gz') {
    if ($tar.Name -notmatch '^SecureNotePortable-(?<v>[\d.]+)-osx-(?<a>arm64|x64)\.tar\.gz$') { continue }
    $dmgName = "SecureNotePortable-$($Matches.v)-macOS-$($Matches.a).dmg"
    $work = "/tmp/snp-dmg-$($Matches.a)"

    scp -o BatchMode=yes $tar.FullName "${MacHost}:/tmp/snp-$($Matches.a).tar.gz"
    if ($LASTEXITCODE -ne 0) { throw "Echec de la copie vers le Mac." }

    # Le dossier du paquet porte le nom de l'archive sans extension ; il devient le contenu de l'image.
    $folder = $tar.Name -replace '\.tar\.gz$', ''
    $remote = @"
set -e
rm -rf '$work' '/tmp/$dmgName'
mkdir -p '$work'
tar -xzf '/tmp/snp-$($Matches.a).tar.gz' -C '$work'
hdiutil create -quiet -volname 'SecureNote Portable' -srcfolder '$work/$folder' -format UDZO -ov '/tmp/$dmgName'
rm -rf '$work' '/tmp/snp-$($Matches.a).tar.gz'
"@
    ssh -o BatchMode=yes $MacHost $remote
    if ($LASTEXITCODE -ne 0) { throw "Echec de hdiutil sur le Mac." }

    scp -o BatchMode=yes "${MacHost}:/tmp/$dmgName" (Join-Path $out $dmgName)
    if ($LASTEXITCODE -ne 0) { throw "Echec du rapatriement de l'image." }
    ssh -o BatchMode=yes $MacHost "rm -f '/tmp/$dmgName'"
    Write-Host ("{0} ({1:N0} Mo)" -f $dmgName, ((Get-Item (Join-Path $out $dmgName)).Length / 1MB)) -ForegroundColor Green
}

if ($Destination) {
    New-Item -ItemType Directory -Force $Destination | Out-Null
    Copy-Item (Join-Path $out '*.dmg') $Destination -Force
    Write-Host "Copie dans $Destination" -ForegroundColor Green
}
