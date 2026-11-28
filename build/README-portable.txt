SecureNote Portable 0.10.0
=========================

Bloc-notes chiffré, hors ligne, sans installation. Windows 10 / 11 x64.

UTILISATION
  1. Copiez le dossier SecureNotePortable sur votre clé USB. Il contient deux
     éléments, à garder ensemble : SecureNotePortable.exe et le dossier Data.
  2. Lancez SecureNotePortable.exe (aucun droit administrateur requis).
  3. Créez un coffre : choisissez une phrase de passe, NOTEZ le code de
     récupération sur papier, puis ressaisissez-le (test de récupération).
     Cochez « Ajouter des notes de démonstration » pour découvrir le logiciel.

CONTENU DU DOSSIER Data
  Vaults\    vos coffres chiffrés (*.snvault, et *.snvault.bak = version précédente)
  Backups\   sauvegardes chiffrées tournantes (*.snbak)
  Config\    réglages (aucun secret)
  Logs\      journal technique (aucun contenu, aucun mot de passe)
  Temp\      pièces jointes ouvertes temporairement, vidé au verrouillage
  lib\       bibliothèques du programme : ne pas modifier

IMPORTANT
  - Sans mot de passe, code de récupération NI clé de sécurité enregistrée,
    le coffre est définitivement illisible. Gardez toujours deux méthodes.
  - Copiez régulièrement Data\Backups sur un AUTRE support : une clé USB peut
    tomber en panne.
  - Verrouillez (Ctrl+L) puis « éjectez » la clé avant de la retirer.
  - Les fichiers TXT exportés, les PDF sans mot de passe et les pièces jointes
    extraites ne sont plus chiffrés : supprimez-les après usage.
  - N'ouvrez pas vos coffres sur un PC auquel vous ne faites pas confiance :
    aucun logiciel ne protège d'un ordinateur déjà compromis.
  - Ce logiciel n'a pas été audité par un tiers.

FONCTIONS PRINCIPALES
  Menu Sécurité     clés FIDO2 (FEITIAN, YubiKey), mot de passe, code de
                    récupération, vérification d'intégrité, renouvellement de clé
  Menu Format       gras, italique, listes, titres, tableaux (notes enrichies en Markdown)
  Menu Encodage     « Interpréter comme », « Convertir vers », BOM, fins de ligne
  Menu Exportation  TXT et PDF (chiffrement AES-256 en option)
  Menu Outils       paramètres, effacement du journal
  Écran d'accueil   « Réparer ce coffre dans une copie » si un coffre est endommagé

AUCUNE CONNEXION RÉSEAU
  L'application ne se connecte jamais à Internet. Pour le vérifier :
  Pare-feu Windows > Règles de trafic sortant > Nouvelle règle > Programme >
  SecureNotePortable.exe > Bloquer la connexion. Elle fonctionne à l'identique.

MISE À JOUR
  Remplacez SecureNotePortable.exe et le dossier Data\lib. Ne touchez pas au
  reste de Data. Une installation antérieure (dossiers Vaults, Backups... à côté
  de l'exécutable) est réorganisée automatiquement au premier lancement.
