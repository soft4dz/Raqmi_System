# Mon espace (module 1.5)

Ce qu'on attend de moi, rassemblé depuis tous les modules.

## Le produit range par module, une journée de travail se lit par personne

Un gouvernant ouvre Housekeeping. Un technicien ouvre les anomalies. Un chef de réception ouvre les
réclamations. Un responsable ouvre les approbations. **Et personne n'a d'endroit où lire « qu'est-ce
qu'on attend de moi ? ».**

C'est le seul apport de cet écran. Il n'a besoin d'aucune table pour le faire.

## Aucune table, aucune entité, rien qui s'écrive

Tout ce qu'il montre existe déjà ailleurs. Il ne crée rien, ne modifie rien : il **regroupe par
destinataire** ce que six modules rangent par objet.

| Source | Ce qui remonte |
|---|---|
| Anomalies (22.6) | celles qui me sont affectées, non clôturées |
| Réclamations (18) | celles qui me sont affectées, non clôturées |
| Housekeeping (10.2) | mes chambres à faire ou commencées |
| Gestion documentaire (27) | les pièces que **je détiens** et que je bloque |
| Approbations (22.2) | ce que j'ai demandé **et** ce qui attend ma décision |
| Journal d'audit | mes trente derniers jours |

### Une pièce réservée est une tâche, pas une possession

Tant que je détiens une pièce, personne d'autre ne peut y verser de version. L'oublier bloque un
collègue sans que personne sache pourquoi — c'est donc une ligne de « mes tâches », pas une
information de confort.

## Le regroupement se fait par le nom, pas par un identifiant

Tout le dépôt nomme son porteur par la chaîne d'acteur (`OperationContext.UserName`) : anomalies,
réclamations, housekeeping, pièces réservées. Inventer ici une résolution vers un identifiant de
compte ferait diverger cet écran de ceux d'origine, et une tâche affectée *à Karim* n'apparaîtrait
pas dans l'espace de Karim.

**Le périmètre d'unité s'applique en plus du nom.** Une tâche m'est affectée dans une unité que je
ne peux plus voir : elle ne s'affiche pas. Une affectation survit à un changement de périmètre, pas
le droit de la lire.

## Le filtre de droit est celui des alertes

Quatre sources derrière une route. Une source dont l'appelant n'a pas la clé de lecture est retirée
entièrement — **lui montrer une tâche qu'il ne peut pas ouvrir serait pire que de ne rien montrer** :
il la verrait sans jamais pouvoir agir. Un test le vérifie avec un profil « lecture seule ».

### Une exception assumée : mon activité

« Mon activité » **n'exige pas** `audit.read`. Lire **ses propres** actions n'est pas lire le journal
d'audit ; exiger la clé — que presque personne n'a — viderait la section pour tout le monde, alors
que chacun a le droit de savoir ce qu'il a fait.

Le filtre porte sur l'**identifiant de compte**, jamais sur le nom : deux comptes peuvent porter le
même nom d'affichage, un identifiant non.

## Une seule route, sans paramètre

`GET /api/v1/workspace/me`. Elle ne prend ni nom ni identifiant, et c'est le point : une route qui
accepterait un destinataire permettrait de lire la charge de travail, les demandes et l'activité de
n'importe qui — ce n'est plus un écran personnel, c'est un outil de surveillance, et personne ne l'a
demandé. Un test vérifie qu'une tâche affectée à quelqu'un d'autre n'arrive ni chez un tiers, ni chez
celui qui l'a affectée.

## Il regroupe, il ne remplace pas

Chaque ligne mène à son écran d'origine ; **aucun bouton n'agit ici**. Dupliquer les gestes créerait
deux façons de traiter la même anomalie, dont une qui connaîtrait moins bien les règles.

L'ordre est celui d'une journée de travail : **le retard d'abord**, puis l'échéance la plus proche.
Une réclamation sans première réponse compte comme en retard **même sans échéance** — ce module n'en
a pas, et l'attente *est* l'urgence.

## Un défaut trouvé en chemin, et corrigé

`audit_logs.occurred_at` était le **seul `DateTimeOffset` du dépôt** sans `UtcInstant.Converter` —
le convertisseur que le reste du produit porte précisément parce que « le fournisseur SQLite refuse
de trier sur ce type […] et le défaut n'apparaît qu'après la mise en service ».

Conséquence : **toute requête du journal d'audit était intraduisible sous SQLite**, y compris
`AuditQueryService.GetAsync`, qui ordonne par cette colonne. Elle fonctionnait en production et
échouait en test — exactement ce que le convertisseur existe pour éviter.

Le convertisseur est posé. **La migration générée est vide** : côté PostgreSQL, Npgsql écrit un
`DateTime` UTC en `timestamp with time zone`, comme il écrivait le `DateTimeOffset`. Rien ne change
en base.

## Ce qui reste planifié dans ce domaine

| Sous-module | Pourquoi il n'est pas là |
|---|---|
| **Mes délégations** | le modèle de rôles n'a **aucune notion de délégation** ; un écran qui en montrerait serait un écran vide avec un titre |
| **Mes favoris** | « les derniers écrans ouverts » existent déjà à l'accueil, et ils sont propres **au poste**, pas au compte |
| **Messagerie interne** · **Mon agenda** | de vrais modules, hors agrégation — ils créeraient des données |
| **Mes préférences** | aucune préférence n'existe au niveau du compte ; celles du poste vivent dans `DesktopSettings` |

**Ma sécurité** est livrée (module 1.6, onglet 54, [fiche](ma-securite.md)) : connexions, postes
connectés et mot de passe. Les cinq autres suivent l'ordre du
[cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md).

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `workspace.self.read` | son propre espace |

**Une seule clé, semée dans tous les profils.** Cet écran ne montre que ce qui est déjà accessible à
celui qui le lit ; la borner reviendrait à cacher à quelqu'un ce qu'on attend de lui.

## Écran

Onglet 49, **premier écran du domaine « Mon Espace »** — avant les validations. On ouvre sa journée
avant ses approbations. Trois onglets internes : mes tâches, mes demandes, mes pièces et mon
activité.

Le **retard** est le seul chiffre qui passe en rouge : on a toujours des tâches, on ne devrait jamais
avoir de retard.

Un mot de passe à changer se dit dans l'en-tête — c'est le premier écran qu'ouvre quelqu'un qui vient
de se connecter, et le taire le ferait oublier jusqu'au blocage du compte.

## Tests

`tests/RaqmiSystem.Tests/WorkspaceTests.cs` — ce qui m'est affecté dans **deux modules** arrive dans
un seul écran, trié retard d'abord, chaque ligne pointant vers son onglet ; ce qui est affecté à
quelqu'un d'autre n'arrive ni chez un tiers ni chez celui qui a affecté ; une source dont je n'ai pas
la clé de lecture est retirée entièrement, l'écran répondant quand même.

## Reste à faire

1. **Mes délégations**, le jour où le modèle de rôles en portera une.
2. **Mes favoris** par compte, distincts des derniers écrans ouverts du poste.
3. **Mes préférences** (ma sécurité est livrée : voir `ma-securite.md`).
4. Messagerie interne et agenda — deux modules, pas des agrégations.
5. Étendre « mes tâches » aux interventions de maintenance (13) et aux checklists (22.4), qui n'ont
   pas de porteur nommé aujourd'hui.
