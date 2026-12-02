<#
.SYNOPSIS
  Produit les paquets macOS portables (osx-arm64 et osx-x64) depuis Windows. Aucun Mac n'est necessaire pour
  compiler ; il l'est pour tester.
.DESCRIPTION
  Resultat, pour chaque architecture, dans dist\macOS :
      SecureNotePortable-<version>-<rid>\
          SecureNote Portable.app     le programme (Contents\MacOS : executable + bibliotheques .dylib)
          Data\                       Vaults, Backups, Config, Logs, Temp, README.txt (a cote du .app)
          Premier lancement.command   retire la quarantaine et signe localement (ad hoc)
      SecureNotePortable-<version>-<rid>.tar.gz   archive avec les droits Unix corrects

  NON signe par un developpeur Apple et NON notarise : Gatekeeper le bloque tant que Premier lancement.command
  n'a pas ete lance. Non teste sur un Mac par ce script.
  Une publication ne touche jamais dist\SecureNotePortable (paquet Windows et ses coffres).
.EXAMPLE
  pwsh build/publish-macos.ps1
  pwsh build/publish-macos.ps1 -Rid osx-arm64 -SkipTests
#>
param(
    [ValidateSet('osx-arm64', 'osx-x64', 'both')]
    [string]$Rid = 'both',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'dist\macOS'
$rids = if ($Rid -eq 'both') { @('osx-arm64', 'osx-x64') } else { @($Rid) }
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

Push-Location $root
try {
    if (-not $SkipTests) {
        dotnet test SecureNote.slnx -c Release
        if ($LASTEXITCODE -ne 0) { throw "Des tests ont echoue : publication annulee." }
    }
    python build/make-icns.py
    if ($LASTEXITCODE -ne 0) { throw "Echec de la generation de l'icone." }

    New-Item -ItemType Directory -Force $out | Out-Null
    foreach ($r in $rids) {
        $name = "SecureNotePortable-$version-$r"
        $pkg = Join-Path $out $name
        $stage = Join-Path $out "_stage-$r"
        if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
        if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }

        # Pas de fichier unique : les bibliotheques natives (.dylib) restent a cote de l'executable dans le .app.
        dotnet publish src/SecureNote.App/SecureNote.App.csproj `
            -c Release -r $r --self-contained true `
            -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:PublishTrimmed=false `
            -p:DebugType=none -o $stage
        if ($LASTEXITCODE -ne 0) { throw "Echec de la publication $r." }

        $app = Join-Path $pkg 'SecureNote Portable.app'
        $macos = Join-Path $app 'Contents\MacOS'
        $res = Join-Path $app 'Contents\Resources'
        New-Item -ItemType Directory -Force $macos, $res | Out-Null
        Copy-Item (Join-Path $stage '*') $macos -Recurse
        Copy-Item (Join-Path $root 'src\SecureNote.App\Assets\app.icns') (Join-Path $res 'app.icns')

        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>SecureNote Portable</string>
  <key>CFBundleDisplayName</key><string>SecureNote Portable</string>
  <key>CFBundleIdentifier</key><string>fr.securenote.portable</string>
  <key>CFBundleExecutable</key><string>SecureNotePortable</string>
  <key>CFBundleIconFile</key><string>app</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
"@ | Set-Content (Join-Path $app 'Contents\Info.plist') -Encoding utf8NoBOM

        $data = Join-Path $pkg 'Data'
        foreach ($d in 'Vaults', 'Backups', 'Config', 'Logs', 'Temp') { New-Item -ItemType Directory -Force (Join-Path $data $d) | Out-Null }
        Copy-Item (Join-Path $root 'build\README-portable-macos.txt') (Join-Path $data 'README.txt') -Force
        # Fins de ligne LF obligatoires pour un script shell.
        $cmd = (Get-Content (Join-Path $root 'build\macos-first-run.command') -Raw) -replace "`r`n", "`n"
        [IO.File]::WriteAllText((Join-Path $pkg 'Premier lancement.command'), $cmd, [Text.UTF8Encoding]::new($false))

        Remove-Item $stage -Recurse -Force
        python build/pack-macos.py $pkg (Join-Path $out "$name.tar.gz")
        if ($LASTEXITCODE -ne 0) { throw "Echec de l'archive $r." }
    }

    Get-ChildItem $out -Filter *.tar.gz | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name
    } | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding utf8
    Write-Host "Paquets macOS : $out" -ForegroundColor Green
}
finally {
    Pop-Location
}
