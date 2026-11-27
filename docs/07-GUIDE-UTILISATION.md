# 7. Guide d'utilisation

## 7.1 Installation
Aucune. Copiez le dossier `SecureNotePortable` sur votre clé USB et lancez `SecureNotePortable.exe`.
Le dossier contient exactement deux éléments :

```
SecureNotePortable\
├── SecureNotePortable.exe
└── Data\
    ├── Vaults\     vos coffres (*.snvault) et la version précédente de chacun (*.snvault.bak)
    ├── Backups\    sauvegardes chiffrées tournantes (*.snbak)
    ├── Config\     réglages (aucun secret)
    ├── Logs\       journal technique (aucun contenu)
    ├── Temp\       pièces jointes ouvertes temporairement, vidé au verrouillage
    ├── lib\        bibliothèques du programme
    └── README.txt
```

Rien n'est écrit ailleurs sur le PC : ni registre, ni AppData, ni dossier temporaire de Windows.

## 7.2 Créer un coffre
1. Écran d'accueil › **Créer un coffre** : nom, phrase de passe (quatre mots ou plus), confirmation.
2. Laissez cochée **Générer un code de récupération**. Cochez **Ajouter des notes de démonstration** pour
   découvrir le logiciel avec des textes fictifs.
3. Le code de récupération s'affiche **une seule fois** : notez-le sur papier, puis ressaisissez-le.
   Le coffre ne s'ouvre qu'après ce test.

## 7.3 Ouvrir, verrouiller
* **Ouvrir** : choisissez le coffre, saisissez la phrase de passe, ou cochez « Utiliser un code de
  récupération », ou cliquez **🔑 Avec une clé matérielle**.
* **Verrouiller** : Ctrl+L. Le coffre se verrouille aussi seul après inactivité, au verrouillage de
  Windows, à la mise en veille et au retrait de la clé USB (réglable dans **Paramètres**).
* Après trois échecs, un délai croissant est imposé entre les tentatives ; il ne bloque jamais
  définitivement.

## 7.4 Organiser
`Dossier › Carnet › (Sous-carnet) › Note`. Sélectionnez un dossier pour y créer un carnet, un carnet
pour y créer une note ou un sous-carnet.

Sur une note, un carnet (et un dossier pour le renommage et la corbeille), par clic droit dans
l'arborescence ou par le menu Carnet :

| Action | Raccourci | Détail |
|---|---|---|
| Renommer | F2 | Une note ouverte garde son onglet et prend le nouveau titre |
| Dupliquer | menu Carnet ou clic droit | Le nom « X (copie) » est proposé et modifiable. Une note est copiée avec son texte, son encodage, ses fins de ligne et ses pièces jointes. Un carnet est copié avec ses sous-carnets, ses notes et leurs pièces jointes ; ce qui est dans la corbeille n'est pas copié |
| Déplacer | F6 | Choisir la destination dans la liste : une note va dans un autre carnet (de n'importe quel dossier) ; un carnet va dans un autre dossier ou sous un autre carnet, avec ses sous-carnets, ses notes et leurs pièces jointes. Un carnet ne peut pas aller dans lui-même ni dans un de ses sous-carnets |
| Supprimer | Suppr | Place l'élément dans la corbeille après confirmation |

La copie est indépendante de l'original (pièces jointes rechiffrées sous de nouveaux identifiants) ; le
texte copié est celui affiché à l'écran, même non enregistré. Le marquage « épinglé » et « favori » et
l'historique des versions ne sont pas copiés. Si un élément du coffre est corrompu, la copie échoue en
entier et rien n'est ajouté.

La **corbeille** (menu Carnet) permet de restaurer ou de supprimer définitivement ; l'espace est
récupéré à l'enregistrement suivant.

## 7.5 Écrire
| Action | Raccourci |
|---|---|
| Nouvelle note | Ctrl+N |
| Enregistrer | Ctrl+S (et automatiquement toutes les 3 minutes) |
| Rechercher / remplacer dans la note | Ctrl+F / Ctrl+H |
| Rechercher dans le carnet ou tout le coffre | Ctrl+Maj+F |
| Aller à la ligne | Ctrl+G |
| Fermer l'onglet, onglet suivant / précédent | Ctrl+W, Ctrl+Tab, Ctrl+Maj+Tab |
| Zoom | Ctrl + / Ctrl − / Ctrl 0 |

La barre d'état affiche : `Ligne 24 | Col. 16 | 1 284 caractères | UTF-8 | CRLF | INS | 100 %`.

**Versions** : menu Carnet › *Conserver les versions des notes*. Chaque enregistrement qui remplace le
contenu d'une note garde l'ancien (20 par note). *Versions de la note ouverte…* permet l'aperçu et la
restauration dans l'éditeur.

### Mise en forme et tableaux (notes enrichies)
Le menu **Format** et la barre d'outils au-dessus du texte mettent une note en forme : **gras** (Ctrl+B),
*italique* (Ctrl+I), ~~barré~~, `code`, titres 1 à 3, listes à puces, numérotées et de tâches,
citations, ligne horizontale, retrait des listes, effacement de la mise en forme.

* **Une note enrichie est du texte Markdown** : `**gras**`, `*italique*`, `# Titre`, `- puce`, `> citation`,
  `| tableau |`. Les repères restent dans le texte, atténués, tandis que le texte est dessiné avec sa mise
  en forme. Tout reste du texte : recherche, versions, encodages et export TXT fonctionnent comme avant.
* Une note en **texte brut** n'est jamais transformée sans votre accord : la première mise en forme
  demande confirmation. Le texte déjà écrit est alors lu avec la syntaxe Markdown (`*mot*` s'affiche en
  italique). *Format › Repasser la note en texte brut* revient en arrière, sauf si la note a des pièces jointes.
* Sans sélection, la commande agit sur le mot au curseur ; sur plusieurs lignes, ligne par ligne.
  Chaque commande est une seule étape pour Ctrl+Z.
* **Aperçu** (bouton ou Format › Afficher l'aperçu) : le rendu mis en forme à côté du texte, avec les
  tableaux et les images de la note.

**Tableaux** : Format › Tableau (ou le bouton Tableau) permet d'insérer un tableau (colonnes et lignes à
choisir), d'aligner les colonnes d'après leur contenu, d'ajouter ou de supprimer la ligne ou la colonne du
curseur, et d'aligner une colonne à gauche, au centre ou à droite. Le tableau reste un tableau Markdown à
barres verticales, lisible tel quel. Une barre verticale dans une cellule s'écrit `\|`.

Limites : pas de soulignement, de couleur ni de taille de police par mot ; en PDF, le texte barré est
imprimé en gris ; les images ne s'affichent pas dans l'éditeur mais dans l'aperçu et dans le PDF.

## 7.6 Encodages
Le menu **Encodage** sépare deux opérations qu'il ne faut pas confondre :

* **Convertir vers…** — vos caractères restent les mêmes, l'encodage d'enregistrement change. Si
  certains caractères n'existent pas dans l'encodage choisi, leur liste s'affiche et rien n'est modifié
  tant que vous n'avez pas accepté.
* **Interpréter comme…** — les mêmes octets sont relus avec un autre encodage. Sert à réparer un
  texte importé avec le mauvais encodage (`Ã©` au lieu de `é`).

Le même menu gère le BOM et les fins de ligne CRLF / LF / CR.

## 7.7 Importer et exporter
* **Importer des fichiers TXT** (menu Fichier) : l'encodage, le BOM et les fins de ligne sont détectés
  et mémorisés pour chaque note.
* **Exporter en TXT** (menu Exportation) : note, sélection ou coffre entier ; encodage, BOM, fins de
  ligne, arborescence, index, pièces jointes.
* **Exporter en PDF** : mise en page au choix ; un mot de passe d'ouverture chiffre le PDF en AES-256.
  Une note enrichie est imprimée avec sa mise en forme (titres, listes, citations, tableaux).
* Une note enrichie s'exporte en **TXT** avec ses repères Markdown (`**`, `#`, `|`…).

> Un fichier TXT, un PDF sans mot de passe ou une pièce jointe extraite ne sont **plus protégés**.
> Supprimez-les après usage.

## 7.8 Pièces jointes et images
Panneau de droite, ou glissez des fichiers sur la fenêtre. Une note en texte brut ne devient « note
enrichie » qu'après votre accord. **Ouvrir** déchiffre un seul fichier dans `Data\Temp` sous un nom
aléatoire et le supprime au verrouillage ; les programmes et scripts ne s'ouvrent jamais depuis
l'application. Pour une image : aperçu, plein écran, légende, texte alternatif, largeur, suppression
des métadonnées EXIF / GPS, compression, et **Placer dans le texte** pour fixer sa position dans le PDF.

## 7.9 Sécurité du coffre
Menu **Sécurité** :
* **Méthodes de déverrouillage** — ajouter une clé FIDO2, changer le mot de passe, nouveau code de
  récupération, supprimer une méthode. Voir [05-CLES-MATERIELLES.md](05-CLES-MATERIELLES.md).
* **Vérifier l'intégrité** — déchiffre tout le coffre et signale tout élément endommagé.
* **Renouveler la clé maîtresse** — après une compromission supposée.

En cas de problème d'accès ou de coffre endommagé : [06-RECUPERATION.md](06-RECUPERATION.md).

## 7.10 Vérifier l'absence de connexion réseau
L'application n'utilise jamais le réseau. Contrôle indépendant : Pare-feu Windows Defender › Paramètres
avancés › Règles de trafic sortant › Nouvelle règle › Programme › `SecureNotePortable.exe` › Bloquer la
connexion. L'application fonctionne à l'identique.

## 7.11 Bonnes pratiques
1. Deux méthodes de déverrouillage au minimum, dont une conservée ailleurs que sur la clé USB.
2. Copie régulière de `Data\Backups` sur un autre support.
3. Verrouiller puis « éjecter » la clé avant de la retirer.
4. Ne pas ouvrir un coffre sur un ordinateur auquel vous ne faites pas confiance.
