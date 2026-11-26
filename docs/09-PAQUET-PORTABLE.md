# 9. Créer le paquet portable

## 9.1 Commande

```powershell
pwsh build/publish-portable.ps1
```

Le script exécute les tests, publie l'application puis assemble `dist\SecureNotePortable` :

```
dist\
├── SHA256SUMS.txt
└── SecureNotePortable\
    ├── SecureNotePortable.exe      programme autonome (runtime .NET inclus)
    └── Data\
        ├── lib\                    libSkiaSharp.dll, libHarfBuzzSharp.dll, av_libglesv2.dll
        ├── Vaults\  Backups\  Config\  Logs\  Temp\
        └── README.txt
```

Option `-SkipTests` pour republier sans relancer les tests.

Une publication **ne supprime jamais** les coffres, sauvegardes et réglages présents dans
`dist\SecureNotePortable\Data` : seuls l'exécutable, `Data\lib` et `README.txt` sont remplacés.

## 9.2 Options de publication

La publication équivaut à :

```powershell
dotnet publish src/SecureNote.App/SecureNote.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:PublishReadyToRun=true -p:PublishTrimmed=false
```

| Option | Valeur | Raison |
|---|---|---|
| `--self-contained` | oui | Aucun runtime à installer sur le PC hôte |
| `PublishSingleFile` | oui | Un seul exécutable |
| `IncludeNativeLibrariesForSelfExtract` | **non** | Activée, elle extrairait les bibliothèques natives dans le `%TEMP%` du PC hôte à chaque lancement |
| `PublishReadyToRun` | oui | Démarrage plus rapide depuis une clé USB |
| `PublishTrimmed` | **non** | Casse le XAML, la sérialisation JSON et PDFsharp |

## 9.3 Pourquoi un dossier `Data\lib`
Trois bibliothèques natives (Skia, HarfBuzz, ANGLE) ne peuvent pas être fusionnées dans l'exécutable
sans extraction temporaire. Elles sont rangées dans `Data\lib` et chargées par leur chemin complet au
tout début du programme (`Program.PreloadNativeLibraries`) ; Windows réutilise ensuite les modules
déjà chargés. Vérifié sur le paquet publié : les trois modules proviennent de `Data\lib` et rien
n'est créé dans `%TEMP%\.net`.

## 9.4 Vérifier l'intégrité du programme
`dist\SHA256SUMS.txt` contient l'empreinte de l'exécutable et des bibliothèques. Pour contrôler une
copie sur clé USB :

```powershell
Get-FileHash E:\SecureNotePortable\SecureNotePortable.exe -Algorithm SHA256
```

Comparez avec la première ligne du fichier. Une différence signifie que le programme a été modifié.
L'exécutable n'est pas signé (pas de certificat Authenticode) : Windows SmartScreen peut afficher un
avertissement au premier lancement.

## 9.5 Mettre à jour une clé USB existante
Remplacez `SecureNotePortable.exe` et le dossier `Data\lib` ; ne touchez pas au reste de `Data`.
Une installation antérieure à la version 0.6 (dossiers `Vaults`, `Backups`… à côté de l'exécutable)
est réorganisée automatiquement au premier lancement, sans rien écraser.

## 9.6 Taille
Environ 137 Mo, dont 113 Mo pour l'exécutable (runtime .NET, Avalonia, PDFsharp précompilés).
