# Mes délégations (module 1.9)

Pendant une absence, confier ses validations à un collègue sans lui prêter tous ses droits.
Quatrième des six sous-modules planifiés de « Mon espace » à être livré
([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md), § 5, décisions 3
et 4).

## Ce qu'une délégation donne, et rien de plus

Une délégation prête au délégataire, sur une période, **un rôle d'étape de validation** du délégant,
ou tous ses rôles de validation. Elle ne donne aucune autre permission : ni lecture supplémentaire,
ni saisie, ni accès à un écran que le délégataire n'ouvrait pas déjà.

Pendant la période, le délégataire voit dans « Workflows & validations » les demandes dont l'étape
courante exige le rôle prêté, avec la mention **« par délégation de X »**. Sa décision est tracée
**« Y pour le compte de X »** : dans la décision (`approval_decisions.on_behalf_of`) et dans le
journal d'audit (`OnBehalfOf`, `DelegationId`).

Hors période, une délégation n'ouvre rien. Révoquée, elle n'ouvre plus rien.

## Règles

- **Les validations seulement** (décision 3). Aucune autre permission ne se délègue.
- **90 jours au plus**, du premier au dernier jour inclus, en journées d'Alger. Une délégation ne
  commence pas dans le passé.
- **Pas de chaîne.** Seuls les rôles de validation détenus **en propre** se délèguent : un rôle reçu
  par délégation ne se délègue pas à son tour.
- **Pas de chevauchement.** Un même délégant ne peut pas avoir deux délégations qui couvrent le même
  rôle (ou tous les rôles) le même jour, même vers deux collègues différents (409).
- **Le délégataire** est un compte actif, différent du délégant, qui décide **déjà** des validations
  (`approvals.decide`). Il doit voir toutes les unités du délégant : un compte limité à un hôtel ne
  reçoit pas les validations d'un directeur qui voit tout le groupe.
- **Révocable à tout moment** par le délégant ou un administrateur, jamais par le délégataire (400).
  Une délégation terminée ou déjà révoquée ne se révoque plus (409).
- **Un administrateur** (clé `workflow.delegation.manage`) peut créer la délégation d'un absent et
  révoquer celle de n'importe quel compte. Sans la clé, agir pour un autre est refusé (403).
- Le délégataire est **prévenu par une notification** à la création et à la révocation.

## Celui qui ouvre une demande ne la valide pas

Décision 4 du cahier des charges. Aucune règle ne l'empêchait jusqu'ici : un compte qui avait le
rôle de l'étape pouvait valider sa propre demande. Désormais, pour toute demande (pas seulement
celles décidées par délégation) :

- celui qui l'a **ouverte** (`ApprovalInstance.CreatedBy`) ne la valide pas lui-même ;
- personne ne la valide **pour son compte** : un délégataire qui reçoit ses rôles ne peut pas
  décider les demandes qu'il a ouvertes ;
- ses propres demandes ne figurent jamais dans ses validations en attente.

Si un délégant a lui-même ouvert la demande, le délégataire ne peut pas la décider par cette
délégation. Il peut le faire par une autre, ou avec un rôle qu'il détient en propre. Une demande
ouverte par le système (`system`) n'exclut personne.

## Données

Table `approvals.approval_delegations` (migration `20261210000400_ApprovalDelegations`) :

| Colonne | Rôle |
|---|---|
| `delegator_user_id`, `delegate_user_id` | délégant et délégataire, clés étrangères vers les comptes (suppression refusée tant qu'une délégation les nomme) |
| `role` | rôle d'étape prêté, ou nul pour tous les rôles de validation |
| `starts_on`, `ends_on` | période, jours inclus |
| `reason` | motif, 200 caractères au plus |
| `revoked_at`, `revoked_by` | révocation |

Trois contraintes de contrôle tiennent la ligne même hors du domaine : deux comptes distincts, une fin
qui ne précède pas le début, un rôle nul ou parmi les rôles d'étape connus. Les 90 jours et le
non-chevauchement relèvent du service (ils dépendent du jour de la saisie et des autres lignes).

Colonne `on_behalf_of` ajoutée à `approvals.approval_decisions` : le délégant pour le compte duquel
la décision a été prise, nulle pour une décision en propre.

## API

| Route | Clé | Effet |
|---|---|---|
| `GET /api/v1/approvals/delegations` | `workspace.self.read` | délégations données et reçues (toutes pour un administrateur), choix de l'écran |
| `POST /api/v1/approvals/delegations` | `workspace.self.read` (+ `workflow.delegation.manage` pour un autre délégant) | crée une délégation |
| `POST /api/v1/approvals/delegations/{id}/revoke` | `workspace.self.read` | révoque, si l'appelant est le délégant ou un administrateur |

Le délégant vient du jeton. Le champ `delegatorUserName` n'est lu que pour agir au nom d'un absent,
et seulement avec `workflow.delegation.manage`.

## Audit

| Action | Quand |
|---|---|
| `approvals.delegation.created` | création, avec délégant, délégataire, rôle, période, motif |
| `approvals.delegation.revoked` | révocation |
| `approvals.instance.step_approved` / `rejected` | chaque décision ; `OnBehalfOf` et `DelegationId` pour une décision par délégation |

## Écran

Onglet 57, sous **Mon espace › Mon travail › Mes délégations**.

- À gauche, **Nouvelle délégation** : délégataire, rôle (ou tous les rôles de validation), période,
  motif. Le sélecteur « Délégant », pour choisir le compte absent, n'apparaît qu'avec la clé
  `workflow.delegation.manage`. Un compte sans rôle de validation en propre lit pourquoi il ne peut
  rien déléguer.
- À droite, la liste : sens (donnée, reçue, ou autre compte pour un administrateur), délégant,
  délégataire, rôle, période, statut. Par défaut, les délégations actives et à venir ;
  « Afficher l'historique » ajoute les terminées et les révoquées.
- Création et révocation demandent confirmation.

Dans « Workflows & validations », la colonne **Délégation** de la liste des demandes en attente
signale celles qu'on décide par délégation, et la confirmation de décision le rappelle.

## Jeu de démonstration

`tools/demo-seed/parts/70-pilotage.ps1` ouvre désormais ses demandes avec le compte administrateur.
Sans cela, la règle de la décision 4 aurait empêché les directeurs de valider les demandes qu'ils
ouvraient eux-mêmes. Il pose aussi une délégation de sept jours, de la Direction vers le Contrôle,
pour le rôle `direction`.

Il active enfin le circuit CIR-PAIEMENT, qu'il créait sans l'activer. Un circuit naît inactif :
aucune demande ne s'ouvrait (« 0 demandes ouvertes » dans le journal du jeu) et les files de
validation restaient vides.

## Écarts assumés par rapport au cahier des charges

- Clé `workflow.delegation.manage` au lieu de `approvals.delegations.manage`, pour rejoindre la
  famille `workflow.*` du registre des permissions.
- Le délégataire doit déjà décider des validations : la délégation prête un rôle d'étape, pas
  l'accès à l'écran.
- La révocation par le délégataire est refusée (400).

## Hors périmètre

- Déléguer autre chose que les validations (décision 3).
- La réponse automatique d'absence : elle viendra avec la messagerie interne.

## Tests

- `ApprovalDelegationTests` (domaine) :
  - bornes, rôle canonique, motif, et « tous les rôles » ;
  - refus à la construction ;
  - statut au jour dit, révocation unique ;
  - chevauchements (cinq cas) ;
  - règle de l'ouvreur, en propre et pour le compte de, et ouvreur système.
- `ApprovalDelegationEndpointTests` :
  - le délégataire décide pour le compte du délégant, avec les deux noms, la notification et l'audit ;
  - une délégation à venir ou révoquée n'ouvre rien, une seconde révocation répond 409 ;
  - l'auteur d'une demande ne la valide ni en propre ni par délégation ;
  - un rôle reçu ne se redélègue pas ;
  - les règles de création sont dites au délégant ;
  - le délégataire doit voir toutes les unités du délégant ;
  - agir pour un absent exige `workflow.delegation.manage` ;
  - l'écran reçoit ses choix selon ce que le compte peut déléguer ;
  - sans jeton, les routes répondent 401.
- `PostgresConstraintTests` : les trois contraintes de contrôle et la clé étrangère du délégataire,
  sur un vrai PostgreSQL.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent.
