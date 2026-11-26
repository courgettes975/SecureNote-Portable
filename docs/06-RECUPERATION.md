# 6. Récupération d'accès

## 6.1 Règle de base
Un coffre s'ouvre avec **n'importe laquelle** de ses méthodes de déverrouillage. Tant qu'il en reste
une que vous maîtrisez, rien n'est perdu. S'il n'en reste aucune, **personne** ne peut ouvrir le
coffre — ni vous, ni l'auteur du logiciel : il n'existe aucune porte dérobée.

Gardez donc toujours **au moins deux méthodes indépendantes**. L'application affiche un bandeau
d'avertissement tant que le coffre n'en a qu'une, et refuse de supprimer la dernière.

## 6.2 Le code de récupération
* 160 bits aléatoires, 32 caractères en 8 groupes (`XXXX-XXXX-…`), sans I, L, O, U pour éviter les
  confusions ; la saisie tolère minuscules, espaces et tirets.
* Affiché **une seule fois**, jamais enregistré par l'application. Vous devez le ressaisir : ce
  **test de récupération** prouve que votre copie ouvre réellement le coffre avant de continuer.
* Conservez-le sur papier, **à l'écart de la clé USB** (coffre-fort, autre lieu).

## 6.3 Situations

| Situation | Que faire |
|---|---|
| Mot de passe oublié | Écran d'accueil › cocher « Utiliser un code de récupération » › puis Sécurité › Méthodes de déverrouillage › Changer le mot de passe |
| Clé matérielle perdue, volée ou réinitialisée | Ouvrir avec le mot de passe, la clé de secours ou le code › Sécurité › **supprimer** la clé perdue › ajouter la nouvelle clé |
| Code de récupération perdu ou vu par un tiers | Ouvrir le coffre › « Nouveau code de récupération » (testé) › puis **supprimer l'ancien** |
| Coffre endommagé (« modifié ou corrompu ») | D'abord « Parcourir… » › ouvrir `MonCoffre.snvault.bak` ou une sauvegarde `Data\Backups\*.snbak` (complètes). Sinon : saisir le mot de passe puis « Réparer ce coffre dans une copie » |
| Un secret a pu être compromis (mot de passe vu, copie du coffre volée) | Sécurité › **Renouveler la clé maîtresse**, puis supprimer les anciennes sauvegardes exposées |
| Clé USB en panne | Restaurer une copie de `Data\Backups\` conservée sur un autre support |
| Tout est perdu (toutes les méthodes) | Irrécupérable, par conception |

Une nouvelle méthode est toujours **créée et vérifiée avant** que l'ancienne soit retirée
(changement de mot de passe, nouvelle clé, nouveau code).

## 6.4 Sauvegardes
* À la première écriture de chaque session, une copie chiffrée du coffre est placée dans `Data\Backups\`
  (10 conservées par défaut). Chaque enregistrement garde aussi la version précédente en `.bak`.
* Les sauvegardes sont des coffres complets : elles s'ouvrent avec les méthodes **valables au moment
  de la sauvegarde**. Après avoir retiré une clé volée, les anciennes sauvegardes l'acceptent encore :
  supprimez-les si le voleur peut y accéder.
* Copiez régulièrement `Data\Backups\` sur un autre support : la clé USB peut tomber en panne.

## 6.5 Réparation et renouvellement de clé
* **Réparer** ne modifie jamais le fichier d'origine : un nouveau coffre `Nom-réparé-date.snvault` reçoit
  tout ce qui se déchiffre encore. Une note dont le contenu est perdu garde son titre, préfixé
  « [contenu perdu] ». Si le catalogue est détruit, les contenus sont regroupés dans un dossier
  « Récupération », sans leurs titres ni leur arborescence. La réparation exige une méthode de
  déverrouillage valide : si l'en-tête du fichier est détruit, seule une sauvegarde peut servir.
* **Renouveler la clé maîtresse** rechiffre tout et révoque toutes les méthodes existantes. Les
  copies et sauvegardes antérieures restent ouvrables avec les anciennes méthodes : la rotation protège
  l'avenir, pas les copies déjà sorties.
