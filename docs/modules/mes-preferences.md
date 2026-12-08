# Mes préférences (module 1.7)

Retrouver son environnement de travail sur n'importe quel poste. Deuxième des six sous-modules
planifiés de « Mon espace » à être livré
([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md), § 3).

## Ce qui suit le compte, ce qui reste au poste

| Préférence du compte | Effet | Où elle s'applique |
|---|---|---|
| Écran d'accueil | l'écran ouvert après la connexion | à la connexion, s'il est encore permis |
| Unité par défaut | présélectionnée | saisie des recettes ; accueil d'un poste sans unité |
| Apparence, densité | clair / sombre / système, confortable / compact | sur les postes réglés « Selon mon compte » |
| Format des nombres | « selon Windows » ou « 1 234,56 sur tous les postes » | culture du client et langue des écrans |
| Alertes coupées | natures d'alerte non urgentes que l'on ne veut plus recevoir | boîte « Mes alertes » |

Restent **propres au poste** (Paramétrage global) : l'adresse du serveur, l'unité du poste, les
derniers écrans ouverts, et l'apparence quand le poste la force. Une réception de nuit peut garder
son écran sombre quelle que soit la personne connectée.

Une ligne par compte dans `security.user_preferences` (migration
`20261210000200_UserPreferences`), créée au premier enregistrement. **Sans ligne, le compte
n'impose rien** et chaque poste garde ses réglages, comme avant ce module.

## Le serveur ne propose que ce qu'il accepte

La lecture renvoie les valeurs **et** les choix permis, calculés à chaque lecture :

- **écrans** : les chemins primaires ouvrables de l'arbre dont le compte a la permission de lecture,
  ce que la barre latérale lui laisse ouvrir ;
- **unités** : les unités actives du périmètre du compte, **lu en base** et non dans le jeton, pour
  qu'une affectation retirée compte aussitôt ;
- **alertes** : les natures dont le compte lit le module d'origine, donc celles qu'il reçoit.

L'enregistrement refuse (400) un écran inconnu ou non permis, et une unité inactive ou hors des
affectations.

**Une préférence devenue impossible n'est pas effacée.** Si une permission ou une affectation est
retirée, l'administrateur n'a pas à savoir qu'une préférence existait. La lecture cesse simplement
de l'appliquer : l'écran choisi n'est plus ouvert (`HomeScreenUnavailable`), et l'unité retombe sur
la **première unité affectée** d'un compte restreint. Un compte global n'a pas de « première »
unité et n'en a plus aucune. L'écran de préférences le signale dans les deux cas.

## Une alerte urgente ne se coupe jamais

Couper une nature d'alerte retire le bruit, pas le retard. `UserPreferences.Mutes` laisse passer
toute alerte **urgente** (échéance du jour ou dépassée). Les natures coupées se comportent comme des
alertes écartées : elles réapparaissent avec « Voir aussi les alertes écartées ». Les notifications
(faits adressés nommément au compte) ne se coupent pas : le serveur refuse `Event`.

## Format des nombres : deux choix, et pourquoi

Le client Windows formate une partie de ses montants **dans le code** (culture courante, environ 420
appels) et l'autre **dans le XAML** (`StringFormat=N2`, environ 140 liaisons). Pour les liaisons
XAML, WPF n'utilise que la **langue** de l'élément et ignore toute personnalisation des séparateurs.
Proposer « 1,234.56 » afficherait donc deux formats sur un même écran.

Les deux choix qui tiennent partout :

- **Selon Windows** : le comportement historique, chaque poste suit ses réglages régionaux ;
- **1 234,56 sur tous les postes** : la culture `fr-FR` **sans** les personnalisations de Windows,
  posée à la fois sur la culture du processus et sur la langue de la fenêtre et de chaque écran. Le
  code et le XAML formatent alors de la même façon, et un montant s'affiche et se saisit pareil sur
  tous les postes.

À la déconnexion, le poste retrouve le format de Windows : le compte suivant n'hérite pas de celui du
précédent.

## Apparence : le thème se pose avant la connexion

Le thème est appliqué avant la première fenêtre (voir `ThemeManager`), donc avant de savoir qui se
connecte. Le poste mémorise l'apparence **du dernier compte connecté** (`CompteApparence`,
`CompteDensite` dans les réglages du poste) et la pose au démarrage suivant. À la connexion, si le
compte en impose une autre, elle s'applique aux écrans pas encore affichés et l'application conseille
un redémarrage. La densité, elle, est entièrement dynamique.

Paramétrage global propose désormais **« Selon mon compte »** pour l'apparence et la densité. C'est
l'état d'un poste qui n'a rien forcé. Les autres choix forcent l'apparence du poste, comme avant.

## API

| Route | Clé | Effet |
|---|---|---|
| `GET /api/v1/account/preferences` | `workspace.self.read` | valeurs, valeurs appliquées et choix permis |
| `PUT /api/v1/account/preferences` | `workspace.self.read` | remplace **toutes** les préférences ; un champ nul efface la sienne |

Le compte vient du jeton, jamais du corps. Même clé que « Ma sécurité », semée dans tous les profils.

## Audit

| Action | Quand |
|---|---|
| `account.preferences.updated` | chaque enregistrement, avec la liste des champs changés |

## Écran

Onglet 55, sous **Mon espace › Mon compte › Mes préférences**. Deux colonnes : écran d'accueil,
unité par défaut et format des nombres à gauche ; apparence, densité et alertes à droite.
« Enregistrer » et « Annuler les modifications » ne s'activent qu'après une modification.
L'enregistrement applique aussitôt sur le poste le format des nombres, l'apparence et la densité.

## Hors périmètre

- Le choix de la langue : l'arabe n'existe pas, l'écran ne propose pas ce qui n'existe pas.
- D'autres séparateurs que « 1 234,56 » (voir plus haut).
- La présélection de l'unité par défaut dans les **autres** listes d'unités (16 écrans) : seules la
  saisie des recettes et l'accueil l'appliquent dans ce lot.

## Tests

- `AccountPreferencesEndpointTests` :
  - un compte neuf n'a aucune préférence et reçoit les choix permis ;
  - les préférences enregistrées sont relues, normalisées et tracées, et un PUT vide efface tout ;
  - un écran inconnu ou non permis est refusé et n'est pas proposé ;
  - un écran devenu interdit n'est plus ouvert, mais la préférence reste ;
  - l'unité reste dans le périmètre et retombe sur la première unité affectée ;
  - une nature coupée disparaît de la boîte, sauf l'alerte urgente, et reste visible avec les
    écartées ;
  - les notifications ne se coupent pas ;
  - les routes exigent un jeton ;
  - toutes les clés d'écran tiennent dans la colonne.
- `UserPreferencesTests` : compte neuf, normalisation, règle de l'alerte urgente, valeurs refusées.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent.
