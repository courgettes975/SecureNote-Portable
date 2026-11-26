# 8. Compiler sous Windows

## 8.1 Prérequis
* Windows 10 ou 11, 64 bits.
* **SDK .NET 10** ou plus récent (le projet cible `net10.0`). Vérification :

```powershell
dotnet --list-sdks
```

* PowerShell 7 (`pwsh`) pour les scripts du dossier `build`.
* Accès à nuget.org pour la première restauration des paquets ; ensuite la compilation fonctionne
  hors ligne grâce au cache local.

Aucun autre outil n'est nécessaire : ni Visual Studio, ni SDK Windows.

## 8.2 Compiler et tester

```powershell
pwsh build/build.ps1
```

Le script restaure les paquets, compile la solution `SecureNote.slnx` en Release et exécute les tests.
Les avertissements du compilateur et des analyseurs sont traités comme des erreurs.

Équivalent à la main :

```powershell
dotnet test SecureNote.slnx -c Release
```

## 8.3 Lancer en développement

```powershell
dotnet run --project src/SecureNote.App
```

Le dossier `Data` est alors créé à côté de l'exécutable de développement
(`src\SecureNote.App\bin\Debug\net10.0\Data`).

## 8.4 Organisation du code

| Projet | Rôle | Dépend de |
|---|---|---|
| `SecureNote.Core` | Modèle, encodages, chemins portables, journal, réglages | — |
| `SecureNote.Crypto` | Argon2id, AES-256-GCM, HKDF, code de récupération | Core |
| `SecureNote.Hardware` | Abstraction des clés matérielles, fournisseur simulé | Core |
| `SecureNote.Hardware.Windows` | WebAuthn, détection USB, notifications Windows | Hardware |
| `SecureNote.Vault` | Format de coffre, session, sauvegardes, réparation, import / export TXT | Core, Crypto, Hardware |
| `SecureNote.Export.Pdf` | Export PDF | Core, Vault |
| `SecureNote.App` | Interface Avalonia (MVVM) | tous |

Les versions des paquets sont fixées dans `Directory.Packages.props`. Pour remplacer une
implémentation (par exemple Argon2id par libsodium), fournissez une autre classe pour l'interface
concernée (`IPasswordKdf`, `IAeadCipher`, `IHardwareKeyProvider`) dans `App.axaml.cs`.

## 8.5 Tests
* `tests/SecureNote.Tests` — noyau, sans matériel ni affichage.
* `tests/SecureNote.App.Tests` — interface, exécutée sans écran (Avalonia Headless) avec des dialogues
  scriptés et une clé matérielle simulée.
* Essais manuels avec clés réelles : [04-TESTS-MANUELS.md](04-TESTS-MANUELS.md).

## 8.6 Modifier l'icône

```powershell
pwsh build/make-icon.ps1
```

Régénère `src/SecureNote.App/Assets/app.ico` (16 à 256 px) et l'aperçu `docs/icone.png`.

## 8.7 Faire évoluer le format du coffre
Le numéro de format est dans l'en-tête du fichier. Toute évolution incompatible exige : un nouveau
numéro, une classe `IVaultMigration`, une sauvegarde du coffre avant sa première écriture au nouveau
format, et des tests. Un coffre plus récent que l'application est refusé sans être modifié.
