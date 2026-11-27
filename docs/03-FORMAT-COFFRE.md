# 3. Format du coffre `.snvault` — version 1

Toutes les valeurs entières sont **little-endian**. Implémentation de référence :
`src/SecureNote.Vault/Format/`.

## 3.1 Hiérarchie de clés

```
                     ┌──────────── emplacement « password » ─────────────┐
mot de passe ──Argon2id(sel, m, t, p)──► 32 o ─┐
                                               ├─ HKDF-SHA256(salt = vaultId,
secret matériel (hmac-secret/PRF, 32 o) ──────┘   info = "SecureNote/v1/kek/<type>") ──► KEK
                                                                                          │
                MK (32 o aléatoires) ◄── AES-256-GCM-Unwrap(KEK, nonce, AAD_slot) ────────┘
                 │
                 ├─ HKDF(MK, info="SecureNote/v1/header-mac") ──► Kh  (HMAC-SHA256 en-tête + bloc final)
                 └─ HKDF(MK, info="SecureNote/v1/content")    ──► Kc  (AES-256-GCM des enregistrements)
```

* **MK** est générée par `RandomNumberGenerator` à la création et ne quitte jamais la mémoire.
* Chaque emplacement enveloppe la **même** MK avec sa propre KEK → changer de mot de passe,
  ajouter/retirer une clé = réécrire l'en-tête uniquement.
* **Rotation de MK** : nouvelle MK, rechiffrement de tous les enregistrements, ré-enveloppement
  pour chaque emplacement (nécessite que chaque facteur matériel soit présenté).
* Emplacement combiné `password+fido2` : l'IKM est la concaténation `argon2 ‖ hmacSecret` ; les deux
  facteurs sont indispensables.
* Emplacement `recovery` : code aléatoire de 160 bits (32 caractères base32 Crockford, groupés par 4),
  passé dans Argon2id (paramètres réduits : 64 Mio, t=2) puis HKDF.

`AAD_slot = "SNV1-SLOT" ‖ vaultId(16) ‖ slotId(16) ‖ UTF-8(type)`.

## 3.2 Disposition du fichier

| Champ | Taille | Description |
|---|---|---|
| `magic` | 8 | ASCII `SNVAULT` + `0x00` |
| `formatVersion` | 2 | `1` |
| `flags` | 2 | `0` (réservé) |
| `headerLength` | 4 | N, ≤ 1 Mio |
| `header` | N | JSON UTF-8 (§3.3), **en clair mais authentifié** |
| `headerMac` | 32 | HMAC-SHA256(Kh, octets 0 … 16+N) |
| `recordCount` | 4 | R |
| `records` | … | R enregistrements (§3.4) |
| `trailerMac` | 32 | HMAC-SHA256(Kh, `"SNV1-TRAILER"` ‖ headerMac ‖ R ‖ ∀ enregistrement : type ‖ id ‖ chunk ‖ nonce ‖ tag) |

Le `trailerMac` détecte suppression, réordonnancement ou **mélange d'enregistrements** issus de
versions différentes du même coffre.

## 3.3 En-tête JSON (seule partie non chiffrée)

```json
{
  "vaultId": "3f0c…",           // GUID aléatoire
  "createdUtc": "2026-11-26T10:00:00Z",
  "generation": 7,               // incrémenté à chaque sauvegarde
  "aead": "AES-256-GCM",
  "keySlots": [
    {
      "id": "…", "type": "password", "label": "Mot de passe principal",
      "createdUtc": "…",
      "kdf": { "alg": "argon2id", "salt": "<b64 16 o>", "memoryKiB": 262144, "iterations": 3, "parallelism": 4 },
      "hardware": null,
      "nonce": "<b64 12 o>", "wrappedKey": "<b64 48 o = 32 + tag 16>"
    },
    {
      "id": "…", "type": "fido2-hmac-secret", "label": "FEITIAN principale",
      "kdf": null,
      "hardware": { "provider": "windows-webauthn", "rpId": "securenote.local", "description": "AAGUID …; USB",
                    "credentialId": "<b64, PUBLIC, sélecteur seulement>", "salt": "<b64 32 o>" },
      "nonce": "…", "wrappedKey": "…"
    }
  ]
}
```

L'en-tête ne contient **aucun** titre, nom de note, nom de dossier ni chemin. Types d'emplacement
définis : `password`, `recovery`, `fido2-hmac-secret`, `password+fido2-hmac-secret`, `piv`,
`yubikey-chalresp` (les deux derniers réservés pour la Phase 6).

## 3.4 Enregistrements chiffrés

| Champ | Taille |
|---|---|
| `type` | 1 — `1` Catalogue, `2` Contenu de note, `3` Bloc de pièce jointe, `4` Version de note |
| `id` | 16 — GUID |
| `chunk` | 4 — index de bloc (pièces jointes découpées en blocs de 1 Mio) |
| `length` | 4 — L = taille chiffré + 16 |
| `nonce` | 12 — aléatoire, unique par opération |
| `ciphertext‖tag` | L |

`AAD_rec = "SNV1-REC" ‖ vaultId ‖ type ‖ id ‖ chunk`. Un enregistrement ne peut donc pas être
déplacé vers un autre identifiant, un autre type, un autre coffre, sans échec d'authentification.

* **Catalogue** (`id = 0000…`) : JSON de l'arborescence (dossiers, carnets, sous-carnets, métadonnées de
  notes : titre, dates, encodage, fin de ligne, BOM, épingles, favoris, corbeille, liste des pièces
  jointes, paramètres du coffre, index de recherche futur).
* **Contenu de note** : JSON `{ "text": "…" }` (UTF-8). Le texte est conservé en Unicode ; l'encodage
  mémorisé sert aux conversions et aux exports.
* **Bloc de pièce jointe** (`type = 3`, `id` = identifiant de la pièce jointe, `chunk` = index) : 1 Mio de
  données brutes par bloc. Nom, taille, SHA-256, légende et type sont dans le catalogue chiffré.
  Le corps d'un enregistrement est authentifié à sa lecture (étiquette AES-GCM) et par la vérification
  d'intégrité complète ; le bloc final authentifie dès l'ouverture la liste, l'ordre, les nonces et les
  étiquettes de tous les enregistrements.
* Une **note enrichie** (`kind = Rich` dans le catalogue) garde son contenu dans le même enregistrement : c'est du
  texte Markdown. Le format du coffre ne change pas (version 1).
* Les enregistrements non modifiés sont **recopiés chiffrés tels quels** à la sauvegarde (pas de
  rechiffrement) ; les enregistrements supprimés disparaissent à la sauvegarde suivante (compactage
  implicite).

## 3.5 Ouverture — algorithme
1. Lire `magic`, `formatVersion` ; version > supportée → refus explicite ; version < courante → migration.
2. Lire l'en-tête JSON (≤ 1 Mio).
3. Pour l'emplacement choisi : dériver KEK, `AES-GCM-Decrypt` → MK. Échec = mauvais facteur (message
   générique, sans distinction).
4. Dériver Kh, vérifier `headerMac` en temps constant.
5. Lire les enregistrements, vérifier `trailerMac`, déchiffrer le catalogue (le contenu des notes est
   déchiffré **à la demande**).

## 3.6 Écriture transactionnelle
1. Écrire `<dossier>/.sn-<aléatoire>.tmp` (nom neutre, même volume) ; `FileStream.Flush(true)`.
2. Relire et vérifier (`headerMac`, structure, `trailerMac`, tags AEAD de tous les enregistrements).
3. `File.Replace(tmp, coffre, coffre.bak)` ; repli `Move` si le système de fichiers le refuse.
4. La `.bak` (version précédente valide) est conservée ; rotation dans `Data/Backups/` selon la configuration.

## 3.7 Migrations
`IVaultMigration { FromVersion; ToVersion; Migrate(...) }`. Avant toute migration : copie de sauvegarde
horodatée dans `Data/Backups/`. La v1 n'a aucune migration ; un fichier v2+ est refusé par un message clair.
