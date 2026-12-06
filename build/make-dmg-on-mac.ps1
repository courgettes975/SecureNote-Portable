<#
.SYNOPSIS
  Produit de VRAIS fichiers .dmg (hdiutil, UDZO) a partir des archives macOS, en les fabriquant sur un Mac joignable par SSH.
.DESCRIPTION
  Pre-requis : build\publish-macos.ps1 deja lance (archives .tar.gz dans dist\macOS) et un Mac accessible par SSH
  (cle, sans mot de passe) sous le nom d'hote -MacHost (par defaut "mac", voir ~/.ssh/config).
  Pour chaque archive, un dossier de travail PRIVE est cree sur le Mac (mktemp -d, droits 0700, nom aleatoire) :
  un autre compte du Mac ne peut ni y deposer ni y modifier de fichier. L'archive y est copiee puis son empreinte
  SHA-256 est comparee a celle du PC ; l'image fabriquee par "hdiutil create -srcfolder" est hachee sur le Mac
  et de nouveau apres rapatriement dans dist\macOS\dmg. Toute difference arrete le script. Le dossier de travail
  est supprime dans tous les cas.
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

function Invoke-Mac([string]$command) {
    $result = ssh -o BatchMode=yes $MacHost $command
    if ($LASTEXITCODE -ne 0) { throw "Commande echouee sur le Mac : $command" }
    return ($result | Out-String).Trim()
}

function Get-RemoteSha256([string]$path) {
    $line = Invoke-Mac "shasum -a 256 '$path'"
    return ($line -split '\s+')[0].ToUpperInvariant()
}

foreach ($tar in Get-ChildItem $macos -Filter 'SecureNotePortable-*-osx-*.tar.gz') {
    if ($tar.Name -notmatch '^SecureNotePortable-(?<v>[\d.]+)-osx-(?<a>arm64|x64)\.tar\.gz$') { continue }
    $dmgName = "SecureNotePortable-$($Matches.v)-macOS-$($Matches.a).dmg"
    # Le dossier du paquet porte le nom de l'archive sans extension ; il devient le contenu de l'image.
    $folder = $tar.Name -replace '\.tar\.gz$', ''

    # Dossier de travail prive (0700, nom imprevisible) : plus de chemin fixe dans le /tmp partage.
    $work = Invoke-Mac "umask 077; mktemp -d /tmp/snp-dmg.XXXXXXXXXX"
    if ($work -notmatch '^/tmp/snp-dmg\.[A-Za-z0-9]{10}$') { throw "Dossier temporaire inattendu sur le Mac : '$work'" }
    try {
        $remoteTar = "$work/$($tar.Name)"
        scp -o BatchMode=yes $tar.FullName "${MacHost}:$remoteTar"
        if ($LASTEXITCODE -ne 0) { throw "Echec de la copie vers le Mac." }

        $localTarHash = (Get-FileHash $tar.FullName -Algorithm SHA256).Hash
        if ((Get-RemoteSha256 $remoteTar) -ne $localTarHash) { throw "Empreinte de l'archive differente sur le Mac : copie alteree." }

        Invoke-Mac @"
set -e
umask 077
mkdir '$work/src'
tar -xzf '$remoteTar' -C '$work/src'
hdiutil create -quiet -volname 'SecureNote Portable' -srcfolder '$work/src/$folder' -format UDZO '$work/$dmgName'
"@ | Out-Null

        $remoteDmgHash = Get-RemoteSha256 "$work/$dmgName"
        $localDmg = Join-Path $out $dmgName
        scp -o BatchMode=yes "${MacHost}:$work/$dmgName" $localDmg
        if ($LASTEXITCODE -ne 0) { throw "Echec du rapatriement de l'image." }
        if ((Get-FileHash $localDmg -Algorithm SHA256).Hash -ne $remoteDmgHash) {
            Remove-Item $localDmg -Force
            throw "Empreinte de l'image differente apres rapatriement : image supprimee."
        }
        Write-Host ("{0} ({1:N0} Mo, SHA-256 {2})" -f $dmgName, ((Get-Item $localDmg).Length / 1MB), $remoteDmgHash.Substring(0, 16)) -ForegroundColor Green
    }
    finally {
        ssh -o BatchMode=yes $MacHost "rm -rf '$work'" | Out-Null
    }
}

if ($Destination) {
    New-Item -ItemType Directory -Force $Destination | Out-Null
    Copy-Item (Join-Path $out '*.dmg') $Destination -Force
    Write-Host "Copie dans $Destination" -ForegroundColor Green
}
