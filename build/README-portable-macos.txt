SecureNote Portable (macOS)
===========================

Bloc-notes chiffré, hors ligne, sans installation. Version macOS : NON TESTEE
sur un Mac par son auteur au moment de sa publication.

PREMIER LANCEMENT
  1. Décompressez l'archive (double-clic sur le .tar.gz). Le dossier obtenu
     contient : SecureNote Portable.app, le dossier Data et
     « Premier lancement.command ». Gardez ces éléments ensemble.
  2. Le programme n'est ni signé par un développeur identifié ni notarisé par
     Apple : macOS le bloque. Faites un clic droit sur
     « Premier lancement.command », choisissez Ouvrir, puis confirmez. Le script
     retire la quarantaine du dossier et applique une signature locale. Il ne
     télécharge rien et ne modifie que ce dossier.
  3. Ouvrez « SecureNote Portable.app ».
  Ne lancez pas le programme depuis le dossier Téléchargements sans avoir
  exécuté le script : macOS peut le déplacer virtuellement (« App Translocation »)
  et il ne retrouverait alors pas son dossier Data.

DONNÉES
  Data se trouve à côté du .app (et non dedans), par exemple sur la clé USB :
  Vaults, Backups, Config, Logs, Temp. Mêmes règles que la version Windows.
  Un coffre créé sous Windows s'ouvre sous macOS et inversement (même format).

DIFFÉRENCES AVEC LA VERSION WINDOWS
  - Clés de sécurité FIDO2 / YubiKey / PIV : NON disponibles. Mot de passe et
    code de récupération uniquement. Un coffre qui a une clé matérielle reste
    ouvrable par ses autres méthodes.
  - Verrouillage automatique à la mise en veille ou au verrouillage de la
    session macOS : NON disponible. Verrouillez avec Ctrl+L (touche Control,
    pas Commande) et utilisez le délai d'inactivité.
  - Tous les raccourcis utilisent la touche Control (Ctrl+S, Ctrl+L...) et non
    Commande : les raccourcis habituels de macOS ne sont pas repris.
  - Export PDF : polices Arial, Times New Roman et Courier New de macOS.
  - Dossier système lu pour les polices : /System/Library/Fonts/Supplemental.

IMPORTANT
  - Sans mot de passe ni code de récupération, le coffre est définitivement
    illisible. Notez le code de récupération sur papier.
  - Copiez régulièrement Data/Backups sur un AUTRE support.
  - Éjectez la clé USB (clic droit > Éjecter) après avoir verrouillé.
  - Ce logiciel n'a pas été audité par un tiers.

AUCUNE CONNEXION RÉSEAU
  L'application ne se connecte jamais à Internet.
