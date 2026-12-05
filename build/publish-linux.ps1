<#
.SYNOPSIS
  Produit les paquets Linux (linux-x64 et linux-arm64) depuis Windows : archive portable .tar.gz et paquet Debian .deb.
.DESCRIPTION
  Resultat dans dist\Linux :
      SecureNotePortable-<version>-linux-<arch>.tar.gz      dossier portable (programme + Data a cote)
      securenote-portable_<version>_<amd64|arm64>.deb       paquet Debian (/opt/securenote-portable)
  Aucun Linux n'est necessaire pour compiler. Non teste sur une machine Linux par ce script.
  Une publication ne touche jamais dist\SecureNotePortable ni dist\macOS.
.EXAMPLE
  pwsh build/publish-linux.ps1 -SkipTests
#>
param(
    [ValidateSet('linux-x64', 'linux-arm64', 'both')]
    [string]$Rid = 'both',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\Linux'
$rids = if ($Rid -eq 'both') { @('linux-x64', 'linux-arm64') } else { @($Rid) }
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

Push-Location $root
try {
    if (-not $SkipTests) {
        dotnet test SecureNote.slnx -c Release
        if ($LASTEXITCODE -ne 0) { throw "Des tests ont echoue : publication annulee." }
    }
    New-Item -ItemType Directory -Force $out | Out-Null
    foreach ($r in $rids) {
        $arch = if ($r -eq 'linux-x64') { 'amd64' } else { 'arm64' }
        $name = "SecureNotePortable-$version-$r"
        $pkg = Join-Path $out $name
        $stage = Join-Path $out "_stage-$r"
        foreach ($p in $stage, $pkg) { if (Test-Path $p) { Remove-Item $p -Recurse -Force } }

        dotnet publish src/SecureNote.App/SecureNote.App.csproj `
            -c Release -r $r --self-contained true `
            -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:PublishTrimmed=false `
            -p:DebugType=none -o $stage
        if ($LASTEXITCODE -ne 0) { throw "Echec de la publication $r." }

        # Paquet Debian : le programme seul (les donnees vont dans ~/.local/share/SecureNotePortable).
        python build/make-deb.py $stage $version $arch (Join-Path $root 'docs\icone.png') (Join-Path $out "securenote-portable_${version}_$arch.deb")
        if ($LASTEXITCODE -ne 0) { throw "Echec du paquet .deb $r." }

        # Archive portable : programme + Data a cote.
        New-Item -ItemType Directory -Force $pkg | Out-Null
        Copy-Item (Join-Path $stage '*') $pkg -Recurse
        $data = Join-Path $pkg 'Data'
        foreach ($d in 'Vaults', 'Backups', 'Config', 'Logs', 'Temp') { New-Item -ItemType Directory -Force (Join-Path $data $d) | Out-Null }
        Copy-Item (Join-Path $root 'build\README-portable-linux.txt') (Join-Path $data 'README.txt') -Force
        python build/pack-linux.py $pkg (Join-Path $out "$name.tar.gz")
        if ($LASTEXITCODE -ne 0) { throw "Echec de l'archive $r." }

        Remove-Item $stage, $pkg -Recurse -Force
    }

    Get-ChildItem $out -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name
    } | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding utf8
    Write-Host "Paquets Linux : $out" -ForegroundColor Green
}
finally {
    Pop-Location
}
