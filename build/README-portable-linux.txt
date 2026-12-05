SecureNote Portable - Linux (Debian, Ubuntu et derives)
=======================================================
Bloc-notes chiffre, hors ligne. Aucun compte, aucune telemetrie, aucun acces reseau.
Logiciel personnel NON audite par un tiers : gardez une sauvegarde independante de vos coffres.

Deux facons de l'utiliser
-------------------------
1. Paquet Debian :   sudo apt install ./securenote-portable_<version>_amd64.deb
   Le programme va dans /opt/securenote-portable. Vos coffres, sauvegardes et reglages sont dans
   ~/.local/share/SecureNotePortable (la desinstallation ne les supprime jamais).
2. Dossier portable (.tar.gz) : decompressez, puis lancez  ./SecureNotePortable
   Le dossier Data est a cote du programme : copiez tout le dossier sur une cle USB.
   ATTENTION : une cle formatee en FAT/exFAT/NTFS ne conserve pas le droit d'execution. Lancez alors
       tar -xzf <archive>.tar.gz   depuis un disque Linux (ext4), ou executez :  chmod +x SecureNotePortable

Prerequis : environnement graphique X11 ou Wayland (XWayland), libicu, libfontconfig1, libx11-6, libice6, libsm6.
Pour l'export PDF : paquet fonts-liberation (polices Liberation / DejaVu).
Limites : cles de securite FIDO2 et detection PC/SC non disponibles sous Linux ; non teste sur machine reelle.
