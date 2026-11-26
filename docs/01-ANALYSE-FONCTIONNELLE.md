# 1. Analyse fonctionnelle — SecureNote Portable

> Statut : Phase 1 (analyse) + socle compilable. Les hypothèses sont marquées **[H]**.

## 1.1 Reformulation des exigences

SecureNote Portable est un **bloc-notes chiffré, hors ligne, sans installation**, exécuté depuis une
clé USB sous Windows 10/11 x64. Il stocke notes texte, notes enrichies, images et pièces jointes dans
un ou plusieurs **coffres** (`*.snvault`), chacun constitué d'un **fichier unique chiffré**.

Exigences structurantes (par ordre de criticité) :

| # | Exigence | Conséquence de conception |
|---|----------|---------------------------|
| E1 | Confidentialité et intégrité de tout le contenu (titres, métadonnées, index, miniatures inclus) | Tout est dans des enregistrements AEAD ; seul l'en-tête de déverrouillage est en clair, et il est authentifié |
| E2 | Plusieurs méthodes de déverrouillage indépendantes (mot de passe, FIDO2 hmac-secret/PRF, PIV, challenge-response, code de récupération, combinaisons) | Clé maîtresse aléatoire **enveloppée une fois par « emplacement » (key slot)** |
| E3 | Jamais de coffre irrécupérable par perte d'un seul facteur | Assistant imposant (ou avertissant fortement) un 2ᵉ emplacement : code de récupération ou clé de secours |
| E4 | Ne jamais prétendre une capacité matérielle non détectée | Couche `IHardwareKeyProvider` + diagnostic ; une méthode n'est proposée qu'après détection effective |
| E5 | Portable : chemins relatifs, aucun registre, aucun AppData | `PortablePaths` résout tout à partir du dossier de l'exécutable |
| E6 | Robustesse USB : retrait pendant écriture, FAT32/exFAT | Écriture transactionnelle (temp → flush → vérification → remplacement → `.bak`) |
| E7 | Éditeur type Notepad++ : encodages, fins de ligne, recherche, onglets | Note = texte Unicode + **encodage cible** + **type de fin de ligne** + **BOM** mémorisés |
| E8 | Hors ligne strict, pas de télémétrie | Aucune dépendance réseau ; aucune API HTTP référencée dans le code |
| E9 | Pas de crypto artisanale | Primitives standard uniquement : Argon2id (RFC 9106), AES-256-GCM (CNG Windows via .NET), HKDF-SHA256 (RFC 5869), HMAC-SHA256 |

## 1.2 Acteurs et cas d'usage

* **Utilisateur** : crée/ouvre/verrouille un coffre, édite, importe, exporte, gère ses clés.
* **Utilisateur en situation de perte** : récupère l'accès avec code de récupération ou clé de secours.
* **Attaquant** : voir [THREAT-MODEL.md](../THREAT-MODEL.md).

Cas d'usage principaux : UC1 créer un coffre · UC2 ouvrir · UC3 verrouiller (manuel/auto) ·
UC4 gérer l'arborescence Dossier › Carnet › (Sous-carnet) › Note · UC5 éditer · UC6 changer
d'encodage (interpréter / convertir) · UC7 importer/exporter TXT · UC8 pièces jointes · UC9 export PDF ·
UC10 ajouter/retirer un emplacement de déverrouillage · UC11 récupération · UC12 sauvegarde/restauration.

## 1.3 Possibilités réelles des clés matérielles (analyse honnête)

> Rien ci-dessous n'est considéré comme acquis par le logiciel : tout est **re-détecté à l'exécution**.

### Contrainte Windows décisive
Depuis Windows 10 1903, l'accès HID direct aux authentificateurs FIDO **exige les droits
administrateur** ; une application normale doit passer par **`webauthn.dll`** (API Windows WebAuthn).
Conséquences :
* `libfido2` ou le SDK Yubico (partie FIDO2) **ne conviennent pas** pour un usage sans droits admin ;
* l'extension **`hmac-secret`** est exposée par `webauthn.dll` à partir d'une certaine version d'API
  (champ `pHmacSecretSaltValues` des options d'assertion), et **PRF** dans les versions plus récentes.
  **[H]** Les numéros exacts de version seront vérifiés en Phase 4 sur la machine cible ; le
  diagnostic affiche dès maintenant la version réelle retournée par `WebAuthNGetApiVersionNumber`.
* La saisie du PIN et de l'empreinte est gérée **par Windows et la clé** : l'application ne voit jamais
  ni PIN ni donnée biométrique — conforme à l'exigence.

### FEITIAN BioPass FIDO2 Pro (K49)
* FIDO2/CTAP2 + U2F, vérification utilisateur par **empreinte** (repli PIN).
* `hmac-secret` : annoncé par l'écosystème CTAP2.1 ; **[H] à confirmer par `authenticatorGetInfo` /
  assertion de test** sur l'exemplaire de l'utilisateur (firmware variable).
* PIV / OpenPGP / OTP : **non supposés**. Certaines références FEITIAN « Pro » exposent une interface
  carte à puce ; elle ne sera utilisée que si le diagnostic PC/SC la voit.
* Challenge-response type Yubico OTP : **non disponible** (fonction propriétaire Yubico).

### YubiKey
| Fonction | YubiKey 5 / 5 FIPS / 5 Bio | Security Key (bleue) | YubiKey 4 / NEO |
|---|---|---|---|
| FIDO2 + hmac-secret | Oui (5.x) | Oui | Non (4 = U2F seul) |
| PIV (PC/SC, sans admin) | Oui (sauf **Bio** : FIDO seul) | **Non** | Oui (4), partiel (NEO) |
| Challenge-response HMAC-SHA1 (OTP, slot 1/2) | Oui (sauf Bio) | **Non** | Oui |

D'où le principe : **détecter le modèle (ID USB `1050:*`, interface PC/SC, `GetInfo`) puis les
capacités, puis proposer**. Le challenge-response HMAC-SHA1 est accessible via l'interface HID
« clavier OTP » sans droits admin ; il sera implémenté en Phase 6 seulement après validation réelle.

### Ce qui n'est **jamais** fait
* Utiliser l'**identifiant de credential FIDO2** (public) comme clé : il est stocké en clair dans
  l'en-tête, ce n'est qu'un sélecteur.
* Considérer une simple **assertion FIDO2** (signature) comme secret : une signature ECDSA n'est pas
  déterministe et ne doit pas dériver de clé. Seul `hmac-secret`/PRF (sortie HMAC déterministe liée au
  secret interne de la clé) est utilisé pour envelopper la clé maîtresse.

## 1.4 Scénarios de déverrouillage et politique

| Scénario | Réalisation |
|---|---|
| Mot de passe seul | 1 emplacement `password` + emplacement `recovery` recommandé |
| Clé matérielle seule | Autorisé **uniquement** si ≥ 2 emplacements indépendants (clé de secours ou code de récupération) |
| Mot de passe **OU** clé | 2 emplacements indépendants |
| Mot de passe **ET** clé | 1 emplacement `password+fido2` (KEK = HKDF(Argon2id ‖ hmac-secret)) |
| Deux clés autorisées / principale + secours | 1 emplacement par clé |

Ajout/suppression d'emplacement = réécriture de l'en-tête seulement (les données ne sont pas
rechiffrées). **Une ancienne méthode n'est supprimée qu'après test réussi de la nouvelle.**

## 1.5 Découpage en phases

Conforme au §23 du cahier des charges. Ce dépôt contient la **Phase 1** (analyse, modèle de menace,
choix techniques, format) et un **socle compilable** (noyau crypto, format de coffre v1, stockage
transactionnel, modèle de notes, encodages, abstraction matérielle + fournisseur simulé, diagnostic
WebAuthn réel, interface minimale fonctionnelle, tests).

## 1.6 Évolution de la structure du dossier portable
Le cahier des charges initial plaçait `Data`, `Vaults`, `Backups`, `Logs`, `Temp` et `Config` à côté de
l'exécutable. À la demande de l'utilisateur, la version 0.6 les regroupe : le dossier portable ne contient
plus que `SecureNotePortable.exe` et `Data\`.

## 1.7 Hypothèses
* **[H1]** Les coffres visés restent de taille modérée (< quelques centaines de Mo) ; la v1 réécrit
  le fichier complet à chaque sauvegarde (les blocs inchangés sont recopiés chiffrés, sans
  rechiffrement). Un format journalisé pourra suivre via migration.
* **[H2]** Windows 10 21H2+ ou Windows 11.
* **[H3]** Les PDF protégés utiliseront une bibliothèque supportant AES-256 (évaluée en Phase 5).
