<#
.SYNOPSIS
  Produit le dossier portable autonome dist/SecureNotePortable (Windows x64, aucune installation).
.DESCRIPTION
  Résultat : exactement deux éléments.
      SecureNotePortable.exe
      Data\            lib\ (bibliothèques natives), Vaults\, Backups\, Config\, Logs\, Temp\, README.txt

  Équivalent de : dotnet publish -c Release -r win-x64 --self-contained true
  Options retenues (voir docs/02-CHOIX-TECHNOLOGIQUES.md) :
    PublishSingleFile=true                          un seul exécutable managé
    IncludeNativeLibrariesForSelfExtract=false      aucune extraction dans %TEMP% du PC hôte ;
                                                    les DLL natives vont dans Data\lib et sont chargées au démarrage
    PublishReadyToRun=true                          démarrage plus rapide depuis une clé USB
    PublishTrimmed=false                            le trimming casse XAML / réflexion / JSON

  Une publication ne supprime JAMAIS les coffres, sauvegardes et réglages déjà présents dans dist\...\Data.
.EXAMPLE
  pwsh build/publish-portable.ps1
  pwsh build/publish-portable.ps1 -SkipTests
#>
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist\SecureNotePortable'
$stage = Join-Path $root 'dist\_publish'
$data = Join-Path $dist 'Data'
$lib = Join-Path $data 'lib'

Push-Location $root
try {
    if (-not $SkipTests) {
        dotnet test SecureNote.slnx -c Release
        if ($LASTEXITCODE -ne 0) { throw "Des tests ont échoué : publication annulée." }
    }

    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    dotnet publish src/SecureNote.App/SecureNote.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=false `
        -p:PublishReadyToRun=true `
        -p:PublishTrimmed=false `
        -p:DebugType=none `
        -o $stage
    if ($LASTEXITCODE -ne 0) { throw "Échec de la publication." }

    New-Item -ItemType Directory -Force $dist | Out-Null

    # Ancienne disposition (≤ 0.5) : dossiers à côté de l'exécutable → déplacés dans Data, sans rien écraser.
    foreach ($d in 'Vaults', 'Backups', 'Config', 'Logs', 'Temp') {
        $old = Join-Path $dist $d
        if ((Test-Path $old) -and -not (Test-Path (Join-Path $data $d))) {
            New-Item -ItemType Directory -Force $data | Out-Null
            Move-Item $old (Join-Path $data $d)
        }
    }
    # Fichiers d'une publication précédente à la racine : seul l'exécutable doit y rester.
    Get-ChildItem $dist -File | Remove-Item -Force
    if (Test-Path $lib) { Remove-Item $lib -Recurse -Force }

    Copy-Item (Join-Path $stage 'SecureNotePortable.exe') $dist
    New-Item -ItemType Directory -Force $lib | Out-Null
    Get-ChildItem $stage -Filter *.dll | Copy-Item -Destination $lib
    foreach ($d in 'Vaults', 'Backups', 'Config', 'Logs', 'Temp') {
        New-Item -ItemType Directory -Force (Join-Path $data $d) | Out-Null
    }
    Copy-Item (Join-Path $root 'build\README-portable.txt') (Join-Path $data 'README.txt') -Force

    $unexpected = Get-ChildItem $stage -File | Where-Object { $_.Extension -notin '.exe', '.dll' }
    if ($unexpected) { Write-Warning ("Fichiers publiés non repris dans le paquet : " + ($unexpected.Name -join ', ')) }
    Remove-Item $stage -Recurse -Force

    # Empreintes pour vérifier que le programme n'a pas été modifié sur la clé USB.
    $files = @(Get-Item (Join-Path $dist 'SecureNotePortable.exe')) + @(Get-ChildItem $lib -File | Sort-Object Name)
    $files | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.FullName.Substring($dist.Length + 1)
    } | Set-Content (Join-Path $root 'dist\SHA256SUMS.txt') -Encoding utf8

    $size = ($files | Measure-Object Length -Sum).Sum / 1MB
    $rootItems = (Get-ChildItem $dist | Select-Object -ExpandProperty Name) -join ', '
    Write-Host ("Paquet portable : {0} ({1:N0} Mo) — contenu : {2}" -f $dist, $size, $rootItems) -ForegroundColor Green
}
finally {
    Pop-Location
}
