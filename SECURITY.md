# Sécurité — SecureNote Portable

## Résumé cryptographique
* **Clé maîtresse** aléatoire de 256 bits par coffre, jamais écrite en clair.
* **Enveloppement par emplacement** : KEK = HKDF-SHA256(Argon2id(mot de passe ou code) ‖ secret
  matériel), puis AES-256-GCM. Détails : [docs/03-FORMAT-COFFRE.md](docs/03-FORMAT-COFFRE.md).
* **Argon2id** (RFC 9106) : 256 Mio, t = 3, p = 4 par défaut ; sel de 16 octets par emplacement ;
  paramètres stockés par emplacement et **bornés à la lecture** (un en-tête forgé est refusé).
* **AES-256-GCM** (CNG Windows) : nonce aléatoire de 96 bits par opération, données associées liant
  chaque enregistrement à son coffre, son type et son identifiant.
* **Intégrité** : HMAC-SHA256 de l'en-tête et HMAC final couvrant la liste des enregistrements.
* Implémentations vérifiées par les vecteurs officiels RFC 9106 et RFC 5869 dans la suite de tests.

## Ce que le logiciel ne fait pas
* Il n'utilise jamais l'identifiant de credential FIDO2 ni une signature d'assertion comme clé.
* Il ne lit, ne stocke ni ne transmet aucune donnée biométrique ni aucun PIN (gérés par Windows et la clé).
* Il ne journalise ni contenu, ni titre, ni mot de passe, ni clé, ni message d'exception.
* Il n'ouvre aucune connexion réseau.

## Limites assumées
* **PC hôte compromis** (malware, keylogger, administrateur hostile) : aucune protection possible
  pendant que le coffre est déverrouillé.
* **Mémoire .NET** : les clés sont dans des buffers épinglés et effacés ; en revanche le mot de passe
  saisi et le texte des notes sont des `string` gérées, non effaçables de façon garantie avant le
  passage du ramasse-miettes. Le verrouillage libère les références mais ne garantit pas l'effacement.
* **Métadonnées visibles** dans l'en-tête : nombre, type et libellé des emplacements, description des
  clés matérielles (AAGUID / modèle probable, identifiant de credential), paramètres KDF,
  taille du fichier, compteur de génération.
* **Retour arrière** : restaurer une ancienne copie valide du coffre n'est pas détectable.
* **Temporisation des tentatives** : elle ne concerne que l'interface ; contre une attaque hors
  ligne, seule la robustesse du mot de passe (et Argon2id) compte.
* **FAT32 / exFAT** : le remplacement de fichier n'est pas strictement atomique ; la copie `.bak`
  permet le retour à la version précédente.
* Konscious Argon2 (implémentation managée) n'a pas fait l'objet d'un audit formel ; l'interface
  `IPasswordKdf` permet de basculer vers libsodium.
* Ce logiciel n'a **pas été audité par un tiers**. Ne lui confiez pas de secrets vitaux sans
  sauvegarde indépendante.

## Signaler une vulnérabilité
Projet personnel : décrivez le problème (sans y joindre de coffre réel ni de mot de passe) au
mainteneur du dépôt, en privé, avant toute divulgation publique.
