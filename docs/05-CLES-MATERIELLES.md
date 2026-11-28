# 5. Clés matérielles : FEITIAN BioPass K49 et YubiKey

> **État de validation.** Le code FIDO2 est écrit d'après l'en-tête officiel `webauthn.h` et testé
> avec une clé simulée. **Essai réel réussi le 2026-11-26 avec une FEITIAN BioPass FIDO2 Pro (K49)**,
> rapporté par l'utilisateur : enregistrement, déverrouillage par la clé, repli sur le mot de passe.
> `hmac-secret` est donc constaté sur cet exemplaire. Non consignés : version de firmware, nombre
> d'invites, description AAGUID affichée. **Aucune YubiKey n'a encore été essayée.**

## 5.1 Principe (identique pour toutes les clés FIDO2)

1. À l'enregistrement, SecureNote crée sur la clé un identifiant **non résident** (rien n'est stocké
   sur la clé) avec l'extension **`hmac-secret`**.
2. À chaque déverrouillage, Windows demande à la clé `HMAC(secret interne, sel)` : 32 octets que seule
   cette clé peut produire. Ils servent à déchiffrer la clé maîtresse du coffre.
3. La **vérification utilisateur est toujours exigée** (PIN ou empreinte). Elle est traitée par
   Windows et par la clé : SecureNote ne reçoit ni PIN, ni empreinte, ni gabarit biométrique.

Ce qui est écrit dans le coffre pour une clé : l'identifiant de l'emplacement, l'identifiant de
credential (public, simple sélecteur), le sel (public), la description affichée (modèle probable,
transport). **Aucun secret.** Une personne qui copie ces valeurs sans posséder la clé ne peut rien
en faire (test automatisé `Credential_id_is_stored_but_is_not_the_key`).

Prérequis : Windows 10 1903+ avec **API WebAuthn version 4 ou plus** (affichée par « Diagnostic des
clés matérielles »). En dessous, le bouton « Avec une clé matérielle » n'est pas proposé.

## 5.2 Procédure de premier essai (coffre de test)

1. Créez un coffre de test avec mot de passe et code de récupération.
2. Menu **Sécurité › Méthodes de déverrouillage › Ajouter une clé matérielle › Clé seule**.
3. Windows vous sollicite trois fois (création, lecture du secret, vérification). Si la clé n'a pas
   encore de PIN, Windows propose d'en créer un.
4. Verrouillez (Ctrl+L), puis **« 🔑 Avec une clé matérielle »** sur l'écran d'accueil.
5. Retirez la clé et vérifiez que le mot de passe ouvre toujours le coffre.

Messages possibles et signification :

| Message | Signification |
|---|---|
| « n'a pas activé l'extension hmac-secret » | La clé authentifie mais ne peut pas protéger un coffre (clé U2F, firmware ancien). Elle n'est pas ajoutée. |
| « La vérification a échoué : cette clé ne redonne pas le même secret » | Comportement non déterministe : la clé n'est pas ajoutée. À signaler. |
| « Opération annulée » | Invite Windows fermée ou délai de 2 minutes dépassé. Non compté comme tentative échouée. |
| « clé matérielle absente ou non reconnue » | Aucune des clés enregistrées pour ce coffre n'a répondu. |

## 5.3 FEITIAN BioPass FIDO2 Pro (K49)

* Utilisée en **FIDO2** via Windows. L'empreinte est vérifiée **dans la clé** ; après plusieurs
  échecs d'empreinte, la clé bascule sur le PIN (comportement de la clé, pas du logiciel).
* Enregistrez vos empreintes et le PIN **avant** d'ajouter la clé au coffre (Paramètres Windows ›
  Comptes › Options de connexion › Clé de sécurité, ou l'outil FEITIAN).
* `hmac-secret` : **non présumé**. Il est constaté à l'enregistrement ; si la clé ne l'active pas, le
  logiciel le dit et n'ajoute pas la clé.
* PIV, OpenPGP, OTP : non utilisés. Le challenge-response de type Yubico n'existe pas sur cette clé. Lors de l'essai de la sonde PC/SC (diagnostic, SELECT seul), elle n'est pas apparue comme lecteur (branchement non confirmé à ce moment).
* Le modèle n'est pas identifié par nom (table d'AAGUID FEITIAN non vérifiée) : l'AAGUID brut est
  affiché lorsqu'il est communiqué.

## 5.4 YubiKey

| Modèle | FIDO2 hmac-secret (Phase 4) | PIV (Phase 6) | Challenge-response (Phase 6) |
|---|---|---|---|
| YubiKey 5 / 5 NFC / 5C / 5Ci | Attendu, **constaté à l'enregistrement** | Détection seule (PC/SC) ; déverrouillage non proposé | Détection de l'applet seule ; déverrouillage non proposé |
| YubiKey Bio (édition FIDO) | Attendu, constaté à l'enregistrement | Non | Non |
| Security Key (bleue) | Attendu, constaté à l'enregistrement | Non | Non |
| YubiKey 4 / NEO | **Non** (U2F seulement) : refusée proprement | Prévu | Prévu |

* Un PIN FIDO2 est requis (Windows le fait créer au premier usage). Après 8 PIN erronés, la clé
  bloque sa fonction FIDO2 : seule une réinitialisation la débloque, et elle **détruit** le secret
  utilisé par le coffre. D'où l'obligation d'une autre méthode (clé de secours, code de récupération).
* Le nom de modèle affiché (« modèle probable ») provient de l'AAGUID et reste indicatif.

## 5.5 Configurations recommandées

| Besoin | Configuration |
|---|---|
| Confort + sécurité | Mot de passe **OU** FEITIAN principale **OU** YubiKey de secours + code de récupération |
| Sécurité maximale | « Mot de passe **ET** clé » + une seconde clé « mot de passe ET clé » + code de récupération conservé ailleurs |
| À éviter | Une seule clé, sans autre méthode : sa perte ou sa réinitialisation rend le coffre illisible |

Pour une clé de secours : répétez « Ajouter une clé matérielle » avec la seconde clé. Au
déverrouillage, **une seule invite Windows** couvre toutes les clés enregistrées : celle qui est
branchée répond.

## 5.6 Limites connues
* Le verrouillage automatique **au retrait de la clé** (Paramètres) ne concerne que les clés USB : il
  se déclenche quand le nombre de clés de sécurité branchées diminue.
* `webauthn.dll` ne permet pas de lister les clés : le diagnostic lit donc les propriétés USB (fabricant,
  identifiants `VID:PID`) sans ouvrir la clé. Modèle exact, firmware et capacités restent inconnus avant
  l'enregistrement. Les clés NFC et Bluetooth ne sont pas vues.
* Réinitialiser une clé (FIDO reset) invalide définitivement son emplacement dans tous les coffres.
* Windows 10 antérieur à la version d'API 4 : pas de `hmac-secret` par cette voie.
