<#
.SYNOPSIS
  Produit l'installateur Windows dist\Installer\SecureNotePortable-Setup-<version>.exe (Inno Setup 6).
.DESCRIPTION
  Pre-requis : le paquet portable doit etre a jour (pwsh build/publish-portable.ps1) et Inno Setup 6 installe
  (winget install JRSoftware.InnoSetup). ISCC.exe est cherche dans -Iscc, le PATH, les emplacements usuels,
  puis le dossier d'installation declare dans le registre.
  Le script ne fait que lire dist\SecureNotePortable : il n'y modifie ni ne supprime jamais rien (coffres compris).
.EXAMPLE
  pwsh build/make-installer.ps1
#>
param([string]$Iscc = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

if (-not $Iscc) {
    $candidates = @()
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    $candidates += "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    foreach ($key in 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
        Get-ChildItem $key -ErrorAction SilentlyContinue | ForEach-Object { Get-ItemProperty $_.PSPath } |
            Where-Object { $_.DisplayName -like 'Inno Setup*' -and $_.InstallLocation } |
            ForEach-Object { $candidates += (Join-Path $_.InstallLocation 'ISCC.exe') }
    }
    $Iscc = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if (-not $Iscc) { throw "ISCC.exe introuvable. Installez Inno Setup 6 (winget install JRSoftware.InnoSetup) ou passez -Iscc." }

$exe = Join-Path $root 'dist\SecureNotePortable\SecureNotePortable.exe'
if (-not (Test-Path $exe)) { throw "Paquet portable absent : lancez d'abord build/publish-portable.ps1." }

& $Iscc "/DAppVersion=$version" (Join-Path $PSScriptRoot 'installer.iss')
if ($LASTEXITCODE -ne 0) { throw "Echec de la compilation de l'installateur." }

$setup = Join-Path $root "dist\Installer\SecureNotePortable-Setup-$version.exe"
'{0}  {1}' -f (Get-FileHash $setup -Algorithm SHA256).Hash, (Split-Path $setup -Leaf) |
    Set-Content (Join-Path $root 'dist\Installer\SHA256SUMS.txt') -Encoding utf8
Write-Host ("Installateur : {0} ({1:N0} Mo)" -f $setup, ((Get-Item $setup).Length / 1MB)) -ForegroundColor Green
