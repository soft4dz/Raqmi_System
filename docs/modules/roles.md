# Rôles & permissions — module 1.2

> Onglet 51 · permissions `roles.read` (lecture) / `roles.write` (écriture)

## Ce qui manquait

Le module 1 (« Administration & utilisateurs ») **affecte** des rôles à des comptes. Il n'a jamais
permis d'en **fabriquer** un : les huit rôles du produit étaient semés par `SecuritySeeder`, et
c'était tout. Un hôtel qui voulait « une réception de nuit, comme la réception mais sans le
planning » n'avait aucun moyen de l'obtenir — il fallait modifier le code du semeur et redéployer.

Deux clés existaient pourtant déjà au catalogue des permissions, `roles.read` et `roles.write`,
**sans qu'aucune route ne les porte**. Ce module ne crée rien : il donne leur emploi à ce qui
dormait, et aucune migration n'a été nécessaire (`security.roles` et `security.role_permissions`
datent du schéma initial).

## Deux clés, et non une — c'est tout l'intérêt

| Clé | Ce qu'elle ouvre |
|---|---|
| `users.read` / `users.write` | comptes, et **affectation** de rôles existants |
| `roles.read` / `roles.write` | **fabrication** des rôles et de ce qu'ils accordent |

Confier `users.write` à un responsable d'unité lui permet d'affecter les rôles existants. Sans la
séparation, cela lui donnerait aussi de quoi **se tailler un rôle qui contourne ses propres
limites** — et personne ne le verrait passer.

## Deux espèces de rôle, qui n'obéissent pas aux mêmes règles

### Rôles système — lecture seule, et ce n'est pas une précaution excessive

Les huit rôles de `RoleCatalog` portent `IsSystem = true`. `SecuritySeeder` **réécrit leur jeu de
permissions à chaque exécution, et ne révoque jamais rien**. Une permission retirée depuis cet écran
reviendrait donc au prochain `--seed-security`, sans que personne ne s'en aperçoive.

Offrir cette modification serait offrir un mensonge. L'écran la refuse, et propose à la place :

### La duplication, seule façon honnête de « modifier » un rôle système

`Dupliquer depuis` crée un rôle **personnalisé** portant les permissions d'un rôle existant, rôle
système compris. La copie est modifiable ; l'original reste intact ; le semeur ne touche jamais les
rôles personnalisés (`PermissionMigrationReportService` est bâti sur cette promesse).

### Rôles personnalisés

Créer, renommer, re-permissionner, retirer du service. La **clé** (`Name`) est la seule chose qui ne
bouge jamais : elle figure dans chaque trace d'audit et dans les instantanés d'étape gelés à
l'ouverture d'un circuit de validation (`ApprovalStep`). La renommer casserait en silence des
circuits déjà ouverts. Seuls le libellé et la description suivent.

## Aucune suppression

Un rôle se **retire du service**. Il n'accorde plus rien et n'est plus proposé, mais les comptes
gardent leur affectation historique et la piste d'audit garde son sens. C'est la règle du produit
(cinq `MapDelete` dans toute l'API), et elle vaut particulièrement ici : un rôle supprimé
laisserait, des années plus tard, des traces d'audit citant une clé que plus rien n'explique.

## Les trois gardes anti-verrouillage

Toutes côté **serveur** (`RoleAdministrationService`), jamais dans l'écran : griser un bouton
n'arrête personne qui tient un client HTTP.

1. **Une clé de permission inconnue fait tomber la demande en bloc.** Jamais de silence sur une clé
   ignorée : un rôle qui accorde moins que ce qui a été demandé est la faute que personne ne
   remarque avant qu'un exploitant soit refusé sur un geste qu'on lui avait annoncé.
2. **Personne ne peut se retirer son propre dernier chemin vers `roles.write`.** Garde nominative :
   l'installation peut rester administrable par quelqu'un d'autre pendant que l'appelant, lui, s'est
   fermé la porte — et il ne peut plus se la rouvrir, puisque se l'accorder demande la clé qu'il
   vient de perdre.
3. **Le dernier chemin actif vers `roles.write` ou `users.write` ne peut être coupé par personne**,
   ni en révoquant la permission, ni en retirant le rôle du service.

### Pourquoi la troisième garde est vérifiée *après* la mutation

Un comptage préalable suivi d'un commit ne suffit pas : deux demandes concurrentes, chacune retirant
`users.write` d'un rôle différent, liraient toutes les deux « un autre rôle l'accorde encore »,
passeraient toutes les deux, et l'installation se retrouverait sans aucun.

La mutation est donc **appliquée et écrite d'abord**, dans une transaction `Serializable`, puis
l'invariant est relu **à travers** cette écriture — il répond alors sur l'état qui va être validé, et
non sur celui qui le précédait. Un invariant violé annule l'ensemble. PostgreSQL abandonne l'une des
deux transactions concurrentes (SQLSTATE 40001) ; cet abandon est traduit en 409 rejouable, jamais en
500.

C'est un mécanisme **différent** de celui du module 1, qui revendique sa ligne par un `UPDATE`
conditionnel en une instruction. La raison : ce qui doit tenir ici est un **comptage sur des lignes
que la transaction vient de modifier**, ce qu'aucune clause `WHERE` sur une seule ligne n'exprime.

## Routes

| Méthode | Route | Clé |
|---|---|---|
| `GET` | `/api/v1/security/roles?includeInactive=` | `users.read` **ou** `roles.read` |
| `GET` | `/api/v1/security/roles/{name}` | `roles.read` |
| `POST` | `/api/v1/security/roles` | `roles.write` |
| `PUT` | `/api/v1/security/roles/{name}` | `roles.write` |
| `PUT` | `/api/v1/security/roles/{name}/permissions` | `roles.write` |
| `POST` | `/api/v1/security/roles/{name}/activate` | `roles.write` |
| `POST` | `/api/v1/security/roles/{name}/deactivate` | `roles.write` |

La route de collection sert **deux écrans** : le sélecteur de rôles de l'administration des comptes
(`users.read`) et la gestion des rôles (`roles.read`). C'est la même collection — deux
représentations concurrentes de la même route auraient été une ambiguïté de routage autant qu'une
incohérence de modèle. Ce qui reste réservé à `roles.read`, c'est le **détail** d'un rôle : les
permissions qu'il accorde. Affecter un rôle ne demande pas de savoir ce qu'il ouvre.

Un rôle est adressé par sa **clé**, jamais par son identifiant : c'est ce que porte l'index unique,
ce que parle déjà l'affectation de rôles, et ce qu'une trace d'audit reste lisible avec des années
plus tard.

`PUT …/permissions` **remplace** l'ensemble : un champ `permissions` absent est refusé en 400, parce
qu'il se lirait « retire-les toutes » — lecture bien trop destructrice d'un corps mal formé. Tout
retirer reste possible, en le demandant par un tableau vide.

## Forme d'une clé de rôle

Minuscules, chiffres, séparateurs `.` ou `-` qui ne se doublent ni ne terminent la clé, 80
caractères au plus : `reception.nuit`, `delegue-achats`. Les huit clés système sont **réservées**
même si le rôle correspondant n'a pas encore été semé — un rôle personnalisé qui usurperait une clé
système serait écrasé au prochain semis.

## Audit

Chaque mutation écrit sous `security.roles` : `role.created`, `role.updated`,
`role.permissions.replaced`, `role.activated`, `role.deactivated`. Le détail du remplacement
**nomme les permissions retirées** — ce sont les seules qui ne se voient nulle part ailleurs, et
celles qui couperont un accès demain.

## Ce que le module ne fait pas

Dit ici plutôt que découvert à l'usage :

- **aucune délégation restreinte** : on ne peut pas accorder à un rôle le droit de n'accorder qu'un
  sous-ensemble de permissions. Qui détient `roles.write` peut composer n'importe quel rôle ;
- **aucun héritage entre rôles** : un rôle ne dérive pas d'un autre. La duplication copie une fois,
  au moment de la création, et les deux rôles divergent ensuite librement ;
- **aucune expiration datée** d'une affectation : un rôle accordé le reste jusqu'à ce que quelqu'un
  le retire ;
- **aucun effet immédiat sur les sessions ouvertes** : les permissions voyagent dans le jeton
  d'accès. Un compte dont le rôle change les voit changer à sa prochaine connexion — l'écran le dit
  dans la confirmation plutôt que de laisser croire à une coupure instantanée ;
- **les rôles personnalisés ne peuvent pas décider d'une validation** : `ApprovalStep` n'accepte que
  les rôles de `RoleCatalog.ApprovalDeciderRoles`, et cette règle vit dans le domaine. Une étape qui
  exigerait un rôle n'ayant jamais `approvals.decide` serait indécidable à vie.

## Tests

`tests/RaqmiSystem.Tests/RoleAdministrationTests.cs` — SQLite et non le fournisseur InMemory, qui
n'implémente pas les transactions : un test qui y passerait ne prouverait rien de ce que le service
fait vraiment.
