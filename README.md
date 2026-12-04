# SecureNote Portable

<img src="docs/icone.png" alt="Icône de SecureNote Portable : une feuille de notes et un cadenas" width="96" align="right">

Bloc-notes chiffré, hors ligne, portable sur clé USB. Windows 10 / 11 x64, sans installation ni droits
administrateur, sans compte, sans télémétrie, sans accès réseau.

**Version 0.10.0.** Logiciel personnel **non audité par un tiers** : ne lui confiez pas de secrets
vitaux sans sauvegarde indépendante. Voir [SECURITY.md](SECURITY.md).

## En bref
* Un coffre = un fichier `.snvault` où tout est chiffré : contenu, titres, arborescence, pièces jointes.
* AES-256-GCM, Argon2id, HKDF ; clé maîtresse aléatoire enveloppée séparément pour chaque méthode de
  déverrouillage.
* Déverrouillage par phrase de passe, code de récupération, clé de sécurité FIDO2 (`hmac-secret`), ou
  mot de passe **et** clé.
* Éditeur à onglets avec gestion fine des encodages et des fins de ligne.
* Le dossier portable contient deux éléments : `SecureNotePortable.exe` et `Data\`.

## État des fonctions

| Fonction | État |
|---|---|
| Coffre chiffré, en-tête authentifié, écriture transactionnelle vérifiée, `.bak`, sauvegardes tournantes | ✅ |
| Mot de passe (robustesse, temporisation), code de récupération testé à la création | ✅ |
| Méthodes multiples : ajout, retrait, changement de mot de passe sans rechiffrement | ✅ |
| Clés FIDO2 via Windows WebAuthn, sans droits administrateur | ✅ essai réel réussi avec une **FEITIAN BioPass K49** ; **aucune YubiKey essayée** |
| Détection des clés de sécurité USB branchées | ✅ USB seulement |
| Détection PIV et YubiKey OTP (PC/SC, lecture seule, diagnostic) | ✅ aucune clé PIV ni YubiKey essayée : déverrouillage PIV / challenge-response **non proposé** |
| Version macOS (arm64 et x64), `build/publish-macos.ps1` | ⚠ compilée, **jamais lancée sur un Mac** ; non signée ; sans clé matérielle |
| Dossiers, carnets, sous-carnets, notes : renommer, dupliquer, déplacer (entre carnets et entre dossiers), corbeille, compactage | ✅ |
| Onglets, recherche et remplacement (note, carnet, coffre), aller à la ligne, zoom, caractères invisibles | ✅ |
| Encodages : « Interpréter comme » / « Convertir vers », caractères perdus, BOM, CRLF / LF / CR | ✅ |
| Import TXT ; export TXT et PDF (PDF chiffrable en AES-256) | ✅ |
| Pièces jointes et images chiffrées, formats actifs bloqués, ouverture temporaire contrôlée | ✅ |
| Versionnage facultatif des notes | ✅ |
| Notes enrichies (Markdown) : gras, italique, barré, code, titres, listes, tâches, citations, tableaux ; barre d'outils, menu Format, aperçu ; affichage en direct dans l'éditeur ; export PDF mis en forme | ✅ |
| Verrouillage : manuel, inactivité, réduction, verrouillage de Windows, veille, retrait du support ou d'une clé | ✅ |
| Enregistrement automatique, vérification d'intégrité, réparation sur copie, renouvellement de la clé maîtresse | ✅ |
| Paramètres, journal technique sans donnée sensible, jeu de démonstration | ✅ |

### Écarts connus par rapport au cahier des charges
* Les images ne s'affichent pas dans le texte de l'éditeur (mais dans l'aperçu et le PDF) : un repère `[[image:nom]]` fixe leur
  position pour l'export PDF ; l'aperçu se fait dans le panneau des pièces jointes.
* L'aperçu avant export PDF est un résumé (pages, images, taille, chiffrement), pas un rendu des pages.
* Onglets : pas d'épinglage, de duplication, de réordonnancement ni de restauration de session.
  Arborescence : pas de glisser-déposer (le déplacement se fait par une liste de destinations), de tri au choix ni de favoris dans l'interface.
* Mise en forme : pas de soulignement, de couleur ni de taille par mot ; le barré est imprimé en gris dans le PDF.
* Le coffre est réécrit en entier à chaque enregistrement : lent au-delà de quelques centaines de Mo.
* Les verrouillages déclenchés par Windows sont testés par simulation des événements.
* L'exécutable n'est pas signé.

## Utiliser
Copiez `dist\SecureNotePortable` sur une clé USB et lancez l'exécutable.
Pour installer sur un PC : `dist\Installer\SecureNotePortable-Setup-<version>.exe` (assistant en français, sans droits
administrateur, installation dans `%LOCALAPPDATA%\Programs` par défaut). La désinstallation conserve le dossier `Data`
(coffres, sauvegardes, réglages). Fabrication : `pwsh build/make-installer.ps1` (Inno Setup 6). Windows SmartScreen peut
avertir : l'installateur n'est pas signé.
Mode d'emploi : [docs/07-GUIDE-UTILISATION.md](docs/07-GUIDE-UTILISATION.md).

## Compiler

```powershell
pwsh build/build.ps1
```

```powershell
pwsh build/publish-portable.ps1
```

Prérequis : SDK .NET 10 ou plus récent. Détails : [docs/08-COMPILATION.md](docs/08-COMPILATION.md) et
[docs/09-PAQUET-PORTABLE.md](docs/09-PAQUET-PORTABLE.md).

## Arborescence du dépôt

```
SecureNote.slnx
Directory.Build.props / Directory.Packages.props   versions centralisées, avertissements = erreurs
build/        build.ps1 · publish-portable.ps1 · make-icon.ps1 · README-portable.txt
docs/         analyse, choix techniques, format, tests manuels, clés, récupération, guides
src/
  SecureNote.Core/              modèle, encodages, fins de ligne, chemins portables, journal, réglages
  SecureNote.Crypto/            Argon2id, AES-256-GCM, HKDF, code de récupération
  SecureNote.Hardware/          abstraction des clés matérielles, fournisseur simulé
  SecureNote.Hardware.Windows/  WebAuthn (hmac-secret), détection USB, notifications Windows
  SecureNote.Vault/             format .snvault, session, sauvegardes, réparation, import / export TXT
  SecureNote.Export.Pdf/        export PDF en mémoire, chiffrement AES-256
  SecureNote.App/               interface Avalonia (MVVM, injection de dépendances)
tests/
  SecureNote.Tests/             203 tests du noyau, sans matériel
  SecureNote.App.Tests/         47 tests d'interface sans écran
```

## Documentation
1. [Analyse fonctionnelle](docs/01-ANALYSE-FONCTIONNELLE.md)
2. [Choix technologiques](docs/02-CHOIX-TECHNOLOGIQUES.md)
3. [Format du coffre v1](docs/03-FORMAT-COFFRE.md)
4. [Plan de tests et essais matériels](docs/04-TESTS-MANUELS.md)
5. [Clés FEITIAN K49 et YubiKey](docs/05-CLES-MATERIELLES.md)
6. [Récupération d'accès](docs/06-RECUPERATION.md)
7. [Guide d'utilisation](docs/07-GUIDE-UTILISATION.md)
8. [Compilation](docs/08-COMPILATION.md)
9. [Paquet portable](docs/09-PAQUET-PORTABLE.md)

[Modèle de menace](THREAT-MODEL.md) · [Sécurité](SECURITY.md) · [Journal des modifications](CHANGELOG.md)

## Dépendances
Avalonia 11.3 et AvaloniaEdit (MIT), CommunityToolkit.Mvvm (MIT), Konscious.Security.Cryptography.Argon2
(MIT), PDFsharp-MigraDoc (MIT), SkiaSharp (MIT), xUnit (Apache 2.0).

## Licence
[MIT](LICENSE). Le logiciel est fourni tel quel, sans aucune garantie.
