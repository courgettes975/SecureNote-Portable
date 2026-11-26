<#
.SYNOPSIS
  Compile la solution et exécute tous les tests automatisés (aucun matériel requis).
.EXAMPLE
  pwsh build/build.ps1
  pwsh build/build.ps1 -Configuration Debug
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet restore SecureNote.slnx
    if ($LASTEXITCODE -ne 0) { throw "Échec de la restauration NuGet." }

    dotnet build SecureNote.slnx -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation." }

    dotnet test SecureNote.slnx -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw "Des tests ont échoué." }

    Write-Host "Compilation et tests réussis ($Configuration)." -ForegroundColor Green
}
finally {
    Pop-Location
}
