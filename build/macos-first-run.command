#!/bin/bash
# SecureNote Portable : premier lancement sur un Mac.
# Le programme n'est ni signe par un developpeur identifie ni notarise par Apple. Ce script, a lancer UNE FOIS
# (clic droit > Ouvrir), retire la quarantaine du dossier et applique une signature locale ad hoc
# (obligatoire pour les executables arm64). Il ne telecharge rien et ne modifie que ce dossier.
set -e
cd "$(dirname "$0")"
APP="SecureNote Portable.app"
if [ ! -d "$APP" ]; then echo "Introuvable : $APP (lancez ce script depuis le dossier du paquet)."; exit 1; fi
xattr -dr com.apple.quarantine . 2>/dev/null || true
chmod +x "$APP/Contents/MacOS/SecureNotePortable" 2>/dev/null || true
codesign --force --deep --sign - "$APP"
echo "Termine. Ouvrez maintenant « $APP » (double-clic)."
