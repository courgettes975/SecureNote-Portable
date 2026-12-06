# Journal des modifications

## [Non publié]

## [0.10.1] - 2026-12-06

### Ajouté
* **Linux (Debian/Ubuntu)** : paquets `.deb` (amd64, arm64) et archives `.tar.gz` portables (`build/publish-linux.ps1`).
  Installé sous /opt ou /usr, les données vont dans `~/.local/share/SecureNotePortable`. Export PDF avec polices Liberation/DejaVu.
  FIDO2 et lecteurs de cartes non disponibles sous Linux.
* **Texte riche dans l'éditeur** : dans une note enrichie, les symboles Markdown (`#`, `**`, `*`, `~~`, `` ` ``) sont masqués
  sauf sur la ligne du curseur ; puces, tâches et citations sont dessinées avec des glyphes. Le texte stocké ne change pas.
  Option Format › « Texte riche dans l'éditeur », activée par défaut (réglage `RichDisplay`). Tableaux et blocs de code gardent leur source.
* **Installateur Windows** `SecureNotePortable-Setup-<version>.exe` (Inno Setup 6, `build/installer.iss` et
  `build/make-installer.ps1`) : assistant en français, sans droits administrateur, dossier au choix
  (`%LOCALAPPDATA%\Programs\SecureNote Portable` par défaut), raccourci du menu Démarrer, raccourci Bureau en option,
  désinstallation dans « Applications installées ». Seuls le programme, ses bibliothèques et le README sont installés ;
  la désinstallation conserve `Data` (coffres, sauvegardes, réglages). Testé : installation et désinstallation
  silencieuses, démarrage du programme installé. Non signé (SmartScreen peut avertir).
* **Version macOS** (Apple Silicon `osx-arm64` et Intel `osx-x64`), compilée depuis Windows par
  `build/publish-macos.ps1` : bundle `SecureNote Portable.app`, dossier `Data` à côté du bundle, archive
  `.tar.gz` aux droits Unix corrects, icône `.icns` (`build/make-icns.py`), script `Premier lancement.command`
  (retrait de la quarantaine et signature ad hoc locale).
* Dossier portable déduit du bundle (`Nom.app/Contents/MacOS` : la racine est le dossier qui contient le `.app`).
* Export PDF sur macOS : résolveur de polices (Arial, Times New Roman, Courier New de `/System/Library/Fonts/Supplemental`).

* **Vrais fichiers `.dmg`** (APFS compressé, `hdiutil`) fabriqués sur un Mac par SSH : `build/make-dmg-on-mac.ps1`.
  Les images ISO produites sans Mac (`build/make-dmg.py`, abandonné) s'ouvraient avec des noms illisibles
  (`N0000001`...) sur macOS récent. « Premier lancement.command » refuse maintenant de tourner depuis une image
  en lecture seule et explique de copier le dossier d'abord.
* **Raccourcis macOS** : la touche Commande répond comme Ctrl (Cmd+S, Cmd+L, Cmd+N, Cmd+F, Cmd+H...),
  les menus, les info-bulles et les messages affichent Cmd. Ctrl reste accepté. Ctrl+Tab est inchangé
  (Cmd+Tab appartient à macOS). Code : `PlatformShortcuts`.

### Sécurité
* **Pièces jointes ouvertes hors du coffre** : la liste des formats actifs est vérifiée sur l'extension que
  le fichier temporaire reçoit réellement (`x.b-at` ou `x.bat ` étaient écrits en `.bat` sans être bloqués).
  Liste étendue (`.rdp`, `.jnlp`, `.library-ms`, `.search-ms`, `.settingcontent-ms`, `.theme`, `.appref-ms`,
  `.diagcab`, `.vsto`, `.xll`, `.mht`, `.sh`, `.command`, `.pkg`, `.dmg`, formats Office et Access à macros...).
* **En-tête du coffre** : avant toute dérivation de clé, l'en-tête (non authentifié à ce stade) est refusé
  s'il contient plus de 32 slots, un coût Argon2id cumulé excessif ou des champs nuls (sel, nonce, clé
  enveloppée, données de clé FIDO2). Un fichier forgé ne peut plus bloquer ni faire planter l'ouverture.
* **Markdown en ligne** : l'analyse d'une très longue ligne de marqueurs sans fermeture (`*a *a *a ...`) était
  quadratique et pouvait figer l'éditeur ; le travail est désormais borné par ligne (au-delà, texte brut).
* **Fabrication des .dmg** (`build/make-dmg-on-mac.ps1`) : dossier de travail privé et imprévisible sur le Mac
  (`mktemp -d`, 0700) au lieu de chemins fixes dans `/tmp`, empreinte SHA-256 vérifiée à l'aller (archive) et
  au retour (image), nettoyage garanti.

### Limites de la version macOS
* Essai réel sur un Mac Apple Silicon (arm64) et en x64 sous Rosetta : création de coffre, note, enregistrement,
  verrouillage, export PDF (arm64). Pas essayée sur un Mac Intel ni sur un clavier de Mac (Cmd non encore vérifié).
* Non signée par un développeur Apple, non notarisée.
* Pas de clé FIDO2 / PIV, pas de verrouillage à la mise en veille ou au verrouillage de session.

## [0.10.0] - 2026-11-28

### Ajouté (phase 6, périmètre réduit)
* **Détection PIV et YubiKey OTP par PC/SC** (`winscard.dll`, sans droits administrateur) dans le
  diagnostic des clés : commandes SELECT uniquement, lecture seule, ni PIN ni toucher demandés.
* Essai réel sur ce PC : le lecteur virtuel « Windows Hello for Business » répond, sans applet PIV ni OTP.
  La FEITIAN K49 n'est pas apparue comme lecteur PC/SC (branchement non confirmé à ce moment).

### Non inclus
* Déverrouillage PIV et challenge-response : **non proposés** tant qu'aucune clé PIV ou YubiKey n'a permis
  un essai réel. L'applet OTP détecté n'est jamais déclaré « challenge-response disponible » (la
  configuration de l'emplacement HMAC-SHA1 n'est pas vérifiée).

## [0.9.1] - 2026-11-28

### Ajouté
* **Sécurité › Changer le mot de passe du coffre…** : accès direct (auparavant caché dans les méthodes de déverrouillage).

## [0.9.0] - 2026-11-27

### Modifié
* **Interface de type macOS** : coins arrondis, séparateurs fins, sélection bleue, cartes sur l'écran
  d'accueil, onglets en pastilles, thèmes clair et sombre suivant le système.
* **Icônes en couleur** (vectorielles, dessinées dans l'application, sans police ni image externe) pour
  la barre d'outils, l'arborescence (dossier, carnet, note), les pièces jointes, la mise en forme et
  l'état du coffre. Plus aucun emoji dans l'interface.
* Indicateur d'enregistrement coloré (vert enregistré, orange modifications en attente).

## [0.8.0] - 2026-11-27

### Ajouté
* **Déplacer** une note vers un autre carnet, ou un carnet (avec tout son contenu) vers un autre dossier ou
  sous un autre carnet : touche F6, menu Carnet ou clic droit. Les cycles sont refusés. Les pièces jointes et
  les versions suivent la note.
* **Notes enrichies en Markdown** : gras, italique, barré, code, titres, listes à puces, numérotées et de
  tâches, citations, ligne horizontale, retraits, effacement de la mise en forme. Barre d'outils, menu
  Format, Ctrl+B et Ctrl+I. Le texte est dessiné avec sa mise en forme pendant la saisie (repères
  atténués). Une note en texte brut ne devient enrichie qu'après confirmation.
* **Tableaux** : insertion, alignement automatique des colonnes (largeur des caractères larges comprise),
  ajout et suppression de lignes et de colonnes, alignement par colonne, barres échappées.
* **Aperçu** mis en forme à côté du texte, avec les tableaux et les images de la note.
* **Export PDF** des notes enrichies avec leur mise en forme : titres, styles, listes, citations, code et
  tableaux (en-tête répété d'une page à l'autre).
* Note de démonstration « Mise en forme et tableaux ». 75 nouveaux tests (250 au total).

### Modifié
* Police par défaut de l'éditeur : Consolas d'abord. Cascadia Mono est une police variable dont le gras ne
  s'affichait pas. Un réglage enregistré avec l'ancien défaut est migré ; une police choisie est conservée.
* Les notes enrichies existantes (celles qui ont des pièces jointes) sont désormais affichées comme du Markdown.

### Corrigé avant publication (trouvé par captures d'écran)
* L'aperçu s'affichait par-dessus l'éditeur au lieu d'à côté.
* Le gras n'apparaissait pas dans l'éditeur avec la police par défaut.

### Limites
* Pas de soulignement, de couleur ni de taille de police par mot. Le barré est imprimé en gris dans le PDF
  (la bibliothèque PDF n'a pas de texte barré).
* Une note enrichie s'exporte en TXT avec ses repères Markdown.
* Le déplacement se fait par une liste de destinations, pas par glisser-déposer.
* Les raccourcis Ctrl+B et Ctrl+I et les boutons de la barre d'outils sont testés par les commandes et par
  des captures d'écran sans écran réel, pas par des frappes physiques.

## [0.7.0] - 2026-11-26

### Ajouté
* **Dupliquer** une note ou un carnet (menu Carnet ou clic droit). Un carnet est copié avec ses
  sous-carnets, ses notes et leurs pièces jointes, sans la corbeille. La copie est indépendante de
  l'original et se fait en tout ou rien.
* **Menu contextuel** de l'arborescence (renommer, dupliquer, corbeille) et touche Suppr pour la corbeille.
* 14 nouveaux tests (175 au total).

### Corrigé avant publication
* Un raccourci mal nommé dans le menu empêchait l'ouverture de l'écran du coffre (détecté par les tests).

### Limites
* Les dossiers ne se dupliquent pas ; ils se renomment et vont à la corbeille.
* Le choix de l'élément par clic droit repose sur un gestionnaire d'événements non couvert par les tests
  sans écran : à vérifier à la main.

## [0.6.0] — 2026-11-26 — Phase 8 : paquet final

### Modifié
* **Dossier portable simplifié** : il ne contient plus que `SecureNotePortable.exe` et un dossier
  `Data` (coffres, sauvegardes, réglages, journal, fichiers temporaires, bibliothèques natives).
  Les bibliothèques natives sont chargées depuis `Data\lib` au démarrage, toujours sans extraction
  dans le dossier temporaire de Windows. L'ancienne disposition est migrée automatiquement.
* Le script de publication ne supprime plus les coffres présents dans le dossier de sortie.

### Ajouté
* **Icône** de l'application (exécutable et fenêtres), régénérable par `build/make-icon.ps1`.
* **Versionnage facultatif des notes** : le contenu remplacé à l'enregistrement est conservé chiffré
  (20 versions par note), avec aperçu et restauration.
* **Jeu de démonstration** fictif, proposé à la création d'un coffre.
* Guides d'utilisation, de compilation et de création du paquet portable ; README refondu.
* 9 nouveaux tests (161 au total).

## [0.5.0] — 2026-11-26 — Phase 7 : renforcement

### Ajouté
* **Verrouillage automatique** au verrouillage de Windows, au changement d'utilisateur, à la mise en
  veille, au retrait du support contenant l'application (sans tentative d'écriture) et, en option, au
  retrait d'une clé de sécurité USB.
* **Détection des clés de sécurité USB** sans droits administrateur (propriétés Plug-and-Play, la clé
  n'est jamais ouverte) : fabricant et identifiants USB dans le diagnostic, indicateur dans la barre
  d'état. Vérifié sur la machine de développement avec une FEITIAN (USB 096E:086E).
* **Enregistrement automatique** (3 minutes par défaut, écriture vérifiée) et suppression au démarrage
  des fichiers temporaires laissés par une écriture interrompue.
* **Réparation** : reconstruit un nouveau coffre à partir de tout ce qui reste déchiffrable (corruption
  partielle, fichier tronqué, catalogue perdu). L'original n'est jamais modifié.
* **Renouvellement de la clé maîtresse** : tout est rechiffré, toutes les anciennes méthodes sont
  révoquées, sauvegarde préalable systématique, refus sans modification si un élément est corrompu.
* **Paramètres** (thème, délais, déclencheurs de verrouillage, sauvegardes, journal) ; effacement du
  journal ; masquage de la fenêtre aux captures d'écran ; tas exclu des rapports d'erreur Windows ;
  libération mémoire forcée au verrouillage.
* 16 nouveaux tests (152 au total).

### Corrigé
* La sauvegarde précédant le renouvellement de la clé n'était prise que s'il restait des
  modifications à enregistrer (défaut trouvé par les tests avant publication).

### Limites
* Le verrouillage au retrait d'une clé ne voit que les clés **USB** (pas NFC ni Bluetooth) et réagit à
  la diminution du nombre de clés branchées, quelle que soit la clé retirée.
* Le masquage des captures demande Windows 10 version 2004 ou plus récente ; une caméra ou un
  administrateur n'est pas arrêté.
* Les déclencheurs Windows (verrouillage de session, veille, retrait réel d'un périphérique) sont
  testés par simulation des événements, pas par un essai physique.

## [0.4.0] — 2026-11-26 — Phase 5 : pièces jointes, images, PDF

### Ajouté
* **Pièces jointes** chiffrées dans le coffre par blocs de 1 Mio (lecture en flux), empreinte SHA-256,
  taille, type réel identifié par le contenu, alerte si l'extension ne correspond pas.
* **Formats actifs** (EXE, MSI, BAT, CMD, PS1, JS, VBS, SCR, macros Office, raccourcis…) : ouverture
  bloquée ; extraction possible seulement après confirmation.
* **Ouverture temporaire** : une seule pièce jointe déchiffrée dans `Temp/` sous un nom aléatoire,
  avertissement sur les copies créées par l'application externe, suppression au verrouillage.
* **Images** : insertion depuis un fichier, le presse-papiers ou par glisser-déposer ; aperçu, plein
  écran, légende, texte alternatif, largeur d'affichage ; suppression des métadonnées EXIF / GPS et
  compression sur demande (l'orientation EXIF est appliquée aux pixels).
* Une note en texte brut ne devient note enrichie qu'après confirmation explicite.
* **Export PDF** (note, carnet, dossier, sélection) rendu en mémoire, sans fichier temporaire en
  clair ; PDF standard ou protégé par mot de passe d'ouverture en **AES-256**.
* **Vérification d'intégrité** complète (menu Sécurité) : chaque note et chaque pièce jointe est
  déchiffrée et son empreinte recalculée.
* Export TXT : option d'export des pièces jointes dans un sous-dossier.
* 30 nouveaux tests (136 au total).

### Sécurité
* Dépendance transitive `System.Security.Cryptography.Pkcs` de PDFsharp épinglée en 10.0.15
  (GHSA-2fmv-rv2c-59x7, GHSA-846f-f764-76mx).

### Validation matérielle
* Premier essai sur clé réelle réussi avec une FEITIAN BioPass FIDO2 Pro (K49), rapporté par l'utilisateur.
  Aucune YubiKey essayée à ce jour.

### Limites
* Les images ne sont pas affichées dans le texte de l'éditeur : un repère `[[image:nom]]` marque leur
  position, utilisée par l'export PDF.
* L'« aperçu avant export » PDF est un résumé (pages, notes, images, taille, chiffrement), pas un rendu.
* Les caractères absents de la police choisie (idéogrammes, émojis) apparaissent comme des cases vides
  dans le PDF.

## [0.3.0] — 2026-11-26 — Phase 4 : clés FIDO2

### Ajouté
* Intégration **Windows WebAuthn** réelle (`webauthn.dll`, sans droits administrateur) : création d'un
  identifiant non résident avec `hmac-secret`, lecture du secret, vérification utilisateur exigée
  (PIN ou empreinte gérés par Windows et la clé). Structures natives transcrites de `webauthn.h`.
* Menu **Sécurité › Méthodes de déverrouillage** : ajouter une clé (« clé seule » ou « mot de passe ET
  clé »), changer le mot de passe, nouveau code de récupération, supprimer une méthode. Toute nouvelle
  méthode est testée avant d'être conservée ; la dernière méthode ne peut pas être supprimée.
* Écran d'accueil : « Avec une clé matérielle » (une seule invite pour toutes les clés enregistrées)
  et case « mot de passe ET clé ». Une invite annulée n'est pas comptée comme tentative échouée.
* Refus explicite d'une clé qui n'active pas `hmac-secret` ; description de la clé (AAGUID, transport).
* Guides : clés FEITIAN K49 et YubiKey, récupération d'accès. 7 nouveaux tests (106 au total).

### Limite
* **Non essayé avec une clé réelle** : seuls le fournisseur simulé et la compilation contre l'en-tête
  officiel valident ce code. Premier essai à faire sur un coffre de test (docs/05).

## [0.2.0] — 2026-11-26 — Phase 3 terminée

### Ajouté
* Menu **Encodage** : « Interpréter comme… » (relire les mêmes octets) et « Convertir vers… » (mêmes
  caractères, autre encodage) clairement séparés ; liste des caractères perdus avant toute conversion
  avec perte ; BOM ; conversion CRLF / LF / CR ; 11 encodages principaux + pages de codes système.
* **Import TXT** (plusieurs fichiers, encodage détecté, BOM et fins de ligne mémorisés) et **export TXT**
  (note, sélection, coffre entier) : encodage, BOM, fins de ligne, arborescence, index, noms nettoyés,
  doublons, avertissement « non chiffré », refus de toute perte silencieuse de caractères.
* **Recherche** : dans la note (Ctrl+F / Ctrl+H, casse, mot entier, expression régulière), dans le
  carnet ou tout le coffre (Ctrl+Maj+F) avec navigation vers le résultat ; aller à la ligne (Ctrl+G).
* **Corbeille** : restauration, suppression définitive, vidage ; restaurer un carnet ou un dossier
  ramène exactement ce qui avait été supprimé avec lui.
* Confirmation à la fermeture d'un onglet modifié ; menu Édition ; affichage des caractères
  invisibles, tabulations en espaces, largeur de tabulation.
* 27 nouveaux tests (99 au total).

### Modifié
* Fermer un onglet modifié demande désormais quoi faire au lieu de conserver le texte en attente.

## [0.1.0] — 2026-11-26 — Phase 1 + socle compilable

### Ajouté
* Analyse fonctionnelle, modèle de menace, comparaison WPF / Avalonia, choix des bibliothèques.
* Spécification du format de coffre `.snvault` v1 et politique de migration.
* Noyau cryptographique : Argon2id, AES-256-GCM, HKDF-SHA256, code de récupération 160 bits.
* Coffre : création, ouverture, verrouillage, emplacements de clé (mot de passe, récupération,
  hmac-secret, mot de passe + hmac-secret), changement de mot de passe sans rechiffrement,
  écriture transactionnelle vérifiée, copie `.bak`, sauvegardes chiffrées tournantes.
* Modèle : dossiers, carnets, sous-carnets, notes, corbeille logique, purge avec compactage.
* Texte : catalogue d'encodages (Unicode, ANSI, Windows-1252, ISO-8859-1/15, ASCII, OEM 850, pages
  de codes système), détection, BOM, conversion avec liste des caractères perdus, « interpréter
  comme », fins de ligne CRLF / LF / CR.
* Abstraction `IHardwareKeyProvider`, fournisseur simulé, diagnostic réel de l'API Windows WebAuthn.
* Interface Avalonia : accueil (créer, ouvrir, code de récupération testé, diagnostic), coffre
  (arborescence, onglets, éditeur, barre d'état, enregistrement, verrouillage manuel et automatique).
* 72 tests automatisés ; scripts de compilation et de publication portable x64.

### Non inclus (phases suivantes)
* Enregistrement réel d'une clé FEITIAN / YubiKey (Phase 4), PIV et challenge-response (Phase 6).
* Images, pièces jointes, export PDF (Phase 5) ; rotation de clé maîtresse, réparation de coffre,
  protections mémoire avancées (Phase 7) ; jeu de données de démonstration (Phase 8).
