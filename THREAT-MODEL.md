# Modèle de menace — SecureNote Portable

## Actifs
1. Contenu des notes, titres, métadonnées, pièces jointes, index.
2. Clé maîtresse du coffre (MK) et clés dérivées.
3. Secrets de déverrouillage : mot de passe, code de récupération, sorties `hmac-secret`.
4. Disponibilité : possibilité de rouvrir le coffre (y compris après perte d'un facteur).

## Hypothèses de confiance
* Le PC hôte **n'est pas compromis** pendant la session déverrouillée. Si ce n'est pas le cas, aucune
  application de bureau ne peut garantir la confidentialité (keylogger, lecture mémoire, capture
  d'écran). Ceci est une **limite assumée**, pas une protection.
* Windows, le runtime .NET et les primitives CNG (AES-GCM) sont dignes de confiance.
* La clé matérielle applique correctement la vérification utilisateur.

## Adversaires
* **A1** — Voleur/trouveur de la clé USB ou du fichier `.snvault` (attaque hors ligne illimitée).
* **A2** — Personne ayant un accès temporaire au PC après la session.
* **A3** — Logiciel malveillant sur le PC hôte (non-admin ou admin).
* **A4** — Erreur matérielle : retrait USB, panne, corruption.
* **A5** — L'utilisateur lui-même (oubli, perte de clé, export oublié).

## Menaces, protections, risques résiduels, recommandations

| Menace | Protections | Risque résiduel | Recommandation |
|---|---|---|---|
| Perte de la clé USB | Tout le contenu chiffré AES-256-GCM ; noms de fichiers neutres ; aucun secret en clair | Brute-force hors ligne si mot de passe faible | Phrase de passe ≥ 5 mots ou clé matérielle |
| Vol du fichier coffre | Idem ; en-tête authentifié (HMAC) ; emplacements AEAD liés au `vaultId` | Les métadonnées de l'en-tête (nombre/type d'emplacements, libellés, taille du fichier) sont visibles | Libellés d'emplacement neutres |
| Mot de passe faible | Argon2id (défaut 256 Mio, t=3, p=4), indicateur de robustesse, refus des mots de passe triviaux | Un mot de passe très faible reste cassable | Combiner mot de passe ET clé |
| Brute-force hors ligne | Coût Argon2id mémoire-dur ; sel unique par emplacement | La temporisation progressive de l'UI **ne protège que l'interface**, pas une attaque hors ligne | Idem |
| Perte de la FEITIAN / YubiKey | Clé de secours et/ou code de récupération obligatoires ou fortement imposés | Si l'utilisateur ignore l'avertissement et perd tout : perte définitive (c'est le but du chiffrement) | Tester la récupération (assistant) |
| Panne de la clé USB | Sauvegardes chiffrées tournantes (`Data/Backups/`), possibilité de cibler un autre support | Sans copie sur un autre support : perte | Copier `Data/Backups/` ailleurs régulièrement |
| Retrait pendant une écriture | Écriture dans un fichier temporaire, `Flush(true)`, relecture + vérification, remplacement, conservation `.bak` | Sur FAT32/exFAT le remplacement n'est pas strictement atomique ; la `.bak` permet le retour | Préférer NTFS ou exFAT ; « éjecter » avant retrait |
| Corruption du coffre | AEAD par enregistrement + HMAC d'en-tête + vérification à l'ouverture ; réparation sur **copie** (enregistrements valides récupérés) | Les enregistrements corrompus sont perdus | Sauvegardes |
| Malware / keylogger (A3) | Hors périmètre (cf. hypothèses). Atténuations : clé matérielle (le malware ne capte pas le secret matériel, mais peut utiliser la session ouverte), verrouillage automatique | Total pendant la session déverrouillée | Ne pas ouvrir le coffre sur un PC non maîtrisé |
| Capture d'écran | Option « masquer la fenêtre aux captures » (`WDA_EXCLUDEFROMCAPTURE`, Windows 10 2004+) | Caméra, administrateur, anciens Windows | Activer l'option sur un PC partagé |
| Dump mémoire | Clés en buffers épinglés effacés ; tas exclu des rapports d'erreur Windows ; références libérées et ramasse-miettes forcé au verrouillage | Les `string` (texte des notes, mot de passe saisi) ne sont pas effaçables de manière garantie ; un débogueur ou un administrateur peut lire le processus déverrouillé | Verrouiller dès que possible |
| Fichier temporaire d'une application externe | Ouverture de pièce jointe dans `Data/Temp/` contrôlé, nom aléatoire, suppression à la fermeture/verrouillage, avertissement | L'application externe (Word, lecteur PDF…) peut créer ses propres copies/caches hors de notre contrôle | Préférer l'aperçu interne |
| Sauvegarde non sécurisée | Les sauvegardes sont des copies du fichier **chiffré** | — | — |
| Export TXT/PDF oublié | Avertissement explicite « non protégé » ; PDF protégé AES-256 en option ; aucun PDF temporaire en clair | L'export en clair est hors protection par nature | Exporter vers la clé USB, supprimer après usage |
| Journal technique | Aucune donnée sensible journalisée (pas de contenu, mot de passe, clé, chemin complet) ; désactivable, effaçable | — | — |
| Presse-papiers | Effacement optionnel au verrouillage si le contenu provient de l'application ; copie désactivable dans les champs sensibles | L'historique du presse-papiers Windows (Win+V) / synchronisation cloud peut conserver une copie | Désactiver l'historique du presse-papiers |
| Remplacement de l'exécutable sur la clé USB | Hors périmètre v1 (pas de signature Authenticode imposée) | Un attaquant ayant eu la clé USB peut piéger l'exe | Vérifier l'empreinte SHA-256 publiée du paquet |
| Clé matérielle réinitialisée ou bloquée (PIN erronés) | Autres emplacements indépendants ; avertissement tant qu'il n'y a qu'une méthode | Avec une seule méthode : perte définitive | Toujours une clé de secours ou un code de récupération |
| Poste laissé sans surveillance | Verrouillage sur inactivité, verrouillage de Windows, veille, retrait du support ou de la clé de sécurité | Fenêtre d'exposition jusqu'au déclenchement | Ctrl+L avant de s'éloigner |
| Secret ou copie du coffre compromis | Renouvellement de la clé maîtresse (rechiffrement complet, révocation de toutes les méthodes) | Les copies antérieures restent ouvrables avec les anciens secrets | Supprimer les sauvegardes exposées |
| Rejeu / retour arrière d'un coffre (ancienne version) | Non détectable sans état externe | Un attaquant peut restaurer une ancienne version chiffrée | — |
