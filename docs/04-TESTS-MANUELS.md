# 4. Plan de tests

## 4.1 Tests automatisés sans matériel (exécutés à chaque compilation)

| Domaine | Fichier | Couvre |
|---|---|---|
| Cryptographie | `tests/SecureNote.Tests/CryptoTests.cs` | Vecteurs RFC 9106 et RFC 5869, AES-GCM, falsification, non-réutilisation des nonces, code de récupération |
| Coffre | `VaultTests.cs` | Création, bon / mauvais mot de passe, changement de mot de passe, récupération, octet modifié, fichier tronqué, sauvegarde interrompue (retrait USB simulé), `.bak`, version de format future, en-tête forgé, corbeille / compactage, sauvegardes |
| Clés matérielles simulées | `HardwareKeyTests.cs` | Ajout, clé absente, clé de secours, clé d'un tiers, clé incompatible, mot de passe ET clé, révocation |
| Texte | `TextTests.cs` | UTF-8 avec / sans BOM, UTF-16 / 32 LE / BE, ANSI, caractères non représentables, « interpréter » vs « convertir », CRLF / LF / CR |
| Portabilité et sécurité | `PortableAndSecurityTests.cs` | Chemins relatifs, changement de lettre de lecteur, nettoyage de `Temp`, journal sans donnée sensible, effacement des buffers, temporisation |
| Renforcement | `Phase7Tests.cs`, `Phase8Tests.cs` | Corruption partielle, réparation, fichier tronqué, rotation de clé, restes d'écriture interrompue, versionnage, jeu de démonstration |
| Pièces jointes et PDF | `Phase5Tests.cs` | Blocs chiffrés, SHA-256, détection de type, formats actifs, PDF, PDF AES-256 |
| Interface | `tests/SecureNote.App.Tests/*.cs` | Chargement des vues, création avec test de récupération, erreurs de déverrouillage, onglets, édition, enregistrement, verrouillage |

## 4.2 Tests manuels avec matériel

Seul l'essai FEITIAN K49 ci-dessous a été réalisé. Consignez ici chaque nouvel essai (modèle, firmware,
version de Windows, version d'API WebAuthn affichée par le diagnostic).

### FEITIAN BioPass FIDO2 Pro (K49)

**Résultat 2026-11-26 (rapporté par l'utilisateur, Windows 11, API WebAuthn v9) : réussi** — étapes 1 à 4
ci-dessous. Restent à consigner : repli PIN après échecs d'empreinte, firmware, AAGUID affiché.

1. Diagnostic : relever la version d'API WebAuthn.
2. Enregistrement : l'empreinte est demandée par Windows ; vérifier que `hmac-secret` est renvoyé.
3. Déverrouillage par empreinte ; puis repli PIN après échecs d'empreinte.
4. Clé retirée : le déverrouillage matériel échoue, le mot de passe fonctionne.
5. Verrouillage au retrait de la clé (option).

### YubiKey (noter le modèle exact : 5 NFC, 5C, 5 Bio, Security Key…)
1. FIDO2 : mêmes étapes que ci-dessus (PIN + toucher).
2. PIV (Phase 6) : uniquement si le diagnostic PC/SC voit l'applet.
3. Challenge-response (Phase 6) : uniquement si un emplacement OTP est configuré en HMAC-SHA1.
4. Modèle sans la fonction (Security Key, 5 Bio) : la méthode ne doit **pas** être proposée.

### Scénarios combinés
* FEITIAN principale + YubiKey de secours ; perte de la principale ; réenregistrement d'une nouvelle
  clé après ouverture par code de récupération.
* Retrait réel de la clé USB pendant un enregistrement : le coffre précédent doit s'ouvrir.
* Clé USB formatée en FAT32, exFAT, NTFS : avertissements affichés, enregistrement fonctionnel.
