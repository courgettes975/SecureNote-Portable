# 2. Choix technologiques justifiés

## 2.1 Plateforme
**.NET 10 LTS** (support jusqu'à novembre 2028), C# 14, publication `win-x64` autonome.
.NET 8 reste possible mais sort du support en novembre 2026 ; .NET 11 n'est pas LTS.

## 2.2 WPF vs Avalonia UI

| Critère | WPF | Avalonia 11.3 |
|---|---|---|
| Maturité Windows | Excellente | Très bonne (Skia, rendu identique partout) |
| Linux / macOS futurs | Impossible | Oui |
| Éditeur de texte riche type Notepad++ | AvalonEdit | **AvaloniaEdit** (portage maintenu d'AvalonEdit) |
| Accès `webauthn.dll` (FIDO2 sans admin) | P/Invoke + HWND | P/Invoke + HWND via `TopLevel.TryGetPlatformHandle()` — **identique** |
| PIV (PC/SC `winscard.dll`) / HID OTP | P/Invoke ou SDK Yubico | Identiques (indépendants de l'UI) |
| Publication autonome | ~150 Mo | ~90–110 Mo (Skia natif inclus) |
| Trimming | Non supporté | Possible mais risqué (réflexion, bindings) |
| Accessibilité | UI Automation native | UI Automation via pairs d'automatisation Avalonia (correct, moins complet) |

**Décision : Avalonia UI 11.3 + AvaloniaEdit 11.4.**
L'intégration matérielle ne dépend **pas** du framework graphique : FIDO2 passe par `webauthn.dll`
(une fonction C qui exige seulement un HWND parent, qu'Avalonia fournit), PIV par `winscard.dll`.
Le code matériel est isolé dans `SecureNote.Hardware.Windows`, la future version Linux/macOS
fournira d'autres implémentations de `IHardwareKeyProvider` (libfido2, pcsc-lite).
Avalonia 12 existe mais AvaloniaEdit 12 est très récent ; on reste sur la branche 11 éprouvée et on
migrera plus tard.

Solution de repli documentée : si un défaut bloquant d'Avalonia apparaissait sous Windows (focus de
la boîte de dialogue WebAuthn, accessibilité), seul `SecureNote.App` serait réécrit en WPF ; tous les
autres projets sont indépendants de l'UI.

## 2.3 Cryptographie — deux options évaluées

| | **Option A (retenue)** | Option B |
|---|---|---|
| AEAD | `System.Security.Cryptography.AesGcm` (Windows **CNG**, validé FIPS 140) | libsodium via **NSec** : XChaCha20-Poly1305 ou AES-256-GCM |
| KDF mot de passe | **Konscious.Security.Cryptography.Argon2** 1.3.1 (managé, RFC 9106) | libsodium `crypto_pwhash` (Argon2id, audité) |
| HKDF / HMAC / RNG | BCL : `HKDF`, `HMACSHA256`, `RandomNumberGenerator` | idem |
| Natif à embarquer | Aucun | `libsodium.dll` |
| Audit | CNG : validé ; Konscious : non audité formellement → **vérifié par le vecteur de test officiel RFC 9106** dans nos tests | libsodium : audité |

Option A retenue pour la v1 (zéro natif, AES-GCM matériel AES-NI, conformité vecteurs RFC). Grâce à
`IKeyDerivation` / `IAeadCipher`, passer à l'option B ne demande qu'une nouvelle implémentation et un
identifiant d'algorithme différent dans le format (le format est **agile** : `kdf.alg`, `aead`).

Nonces AES-GCM : 96 bits aléatoires par opération. Limite NIST : 2³² chiffrements par clé avec nonces
aléatoires — très au-delà de l'usage d'un bloc-notes ; la clé de contenu est de toute façon renouvelée
à chaque **rotation de clé maîtresse**.

## 2.4 Matériel

| Fonction | Bibliothèque | Remarque |
|---|---|---|
| FIDO2 + hmac-secret / PRF | P/Invoke **`webauthn.dll`** (Windows) | Seule voie sans droits admin ; PIN/empreinte gérés par Windows |
| PIV | `winscard.dll` (PC/SC) ou **Yubico.YubiKey** SDK (partie PIV) | Phase 6, après validation |
| Challenge-response HMAC-SHA1 YubiKey | **Yubico.YubiKey** SDK (OTP/HID) | Phase 6 ; YubiKey 5 hors Bio uniquement |
| Simulation pour tests | `SimulatedHardwareKeyProvider` (HMAC-SHA256 avec secret interne) | Reproduit la sémantique hmac-secret |

## 2.5 Autres bibliothèques (prévues)
* **CommunityToolkit.Mvvm** 8.4 (MVVM, générateurs de source), **Microsoft.Extensions.DependencyInjection** 10.
* PDF : **PDFsharp-MigraDoc 6.2.4** (MIT, entièrement managé). Retenu face à QuestPDF (licence
  communautaire conditionnelle, dépendance native) : mise en page MigraDoc suffisante, chiffrement
  AES-256 (`SetEncryptionToV5`) vérifié par test. Sa dépendance transitive
  `System.Security.Cryptography.Pkcs` est épinglée sur une version corrigée.
* Images : décodage et ré-encodage via **SkiaSharp** (déjà embarqué par Avalonia) ; le ré-encodage
  supprime EXIF / GPS / XMP. WebP, GIF et TIFF sont convertis en PNG pour le PDF.
* Tests : xUnit 2.9.

## 2.6 Options de publication

| Option | Décision | Raison |
|---|---|---|
| `--self-contained true` | **Oui** | Aucune dépendance sur le PC hôte |
| `PublishSingleFile` | **Oui** | Un seul exe à la racine du dossier portable |
| `IncludeNativeLibrariesForSelfExtract` | **Non** | L'auto-extraction écrirait dans `%TEMP%` du PC hôte ; voir ci-dessous |
| `PublishReadyToRun` | **Oui** | Démarrage plus rapide depuis USB lente |
| `PublishTrimmed` | **Non** | Casse la réflexion Avalonia/XAML, `System.Text.Json` réflexif et les P/Invoke dynamiques ; gain non justifié |

Note : l'extraction des bibliothèques natives d'un exe « single file » se fait par défaut dans
`%TEMP%\.net` du PC hôte. Pour respecter « rien hors du dossier portable », on choisit
**`IncludeNativeLibrariesForSelfExtract=false`** : les trois DLL natives (Skia, HarfBuzz, ANGLE) sont
rangées dans `Data\lib` et chargées par leur chemin complet au tout début du programme, sans aucune
extraction. Le dossier portable ne contient ainsi que l'exécutable et `Data`. Voir
[09-PAQUET-PORTABLE.md](09-PAQUET-PORTABLE.md).
