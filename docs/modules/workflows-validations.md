# Workflows et validations (module 22.2)

## Objectif

Configurer des **circuits de validation** (étapes ordonnées, chacune exigeant un rôle système) et
faire **décider, étape par étape**, les demandes ouvertes sur un sujet. Un seul sujet existe
aujourd'hui : l'**ordre de paiement** de la trésorerie, dont l'approbation est refusée tant que sa
demande n'est pas approuvée, dès qu'un circuit actif couvre ce type. Le module ne notifie
personne, ne gère ni délai ni délégation, et n'approuve pas lui-même l'ordre de paiement.

Écran : onglet `ApprovalsTabItem` (« Workflows & validations » au catalogue, « Validations » sur
l'onglet), vue `Views/ApprovalsView.xaml`, en trois sous-onglets : « En attente de ma décision »,
« Circuits », « Historique ».

## Ce qui est livré

| Fonction | Route (`/api/v1/approvals/...`) | Permission |
|---|---|---|
| Liste des circuits : type de sujet, inactifs en option | `GET circuits?subjectType=&includeInactive=` | `approvals.read` |
| Détail d'un circuit | `GET circuits/{code}` | `approvals.read` |
| Création d'un circuit (né inactif) | `POST circuits` | `approvals.write` |
| Modification du libellé et des étapes | `PUT circuits/{code}` | `approvals.write` |
| Activation, désactivation | `POST circuits/{code}/activate`, `.../deactivate` | `approvals.write` |
| Historique : type, référence, statut, période d'ouverture | `GET instances?subjectType=&subjectReference=&status=&from=&to=` | `approvals.read` |
| Détail d'une demande | `GET instances/{id}` | `approvals.read` |
| Mes décisions en attente, filtrées sur les rôles du jeton | `GET instances/pending` | `approvals.decide` |
| Ouverture d'une demande (bouton de l'écran Trésorerie) | `POST instances` | `approvals.write` |
| Approuver ou rejeter l'étape courante | `POST instances/{id}/approve`, `.../reject` | `approvals.decide` |

Ces routes portent encore les **clés historiques**. Chacune est l'alias 1:1 d'une clé cible
(`workflow.request.read`, `workflow.circuit.manage`, `workflow.request.decide`,
`PermissionRegistry`) : la politique accepte l'une ou l'autre. Rôles du jeu de sécurité :
`approvals.read` va à `direction`, `exploitation.control`, `unit.manager`, `cashier`,
`hr.manager` et `reader` ; `approvals.write` au seul `exploitation.control` ; `approvals.decide` à
`direction`, `exploitation.control` et `unit.manager`. `system.administrator` détient tout ;
`reception` n'a rien. L'accueil « Mon Espace » reprend la file « Validations en attente de ma
décision » (`HomeWorkQueueCatalog`).

## Données et cycle de vie

- **`ApprovalCircuit`** et **`ApprovalStep`** (schéma `approvals`) : code unique en majuscules,
  libellé, type de sujet (`PaymentOrder` seulement), actif ; étapes de rang 1 à n, libellé, rôle
  requis. Un circuit est un **modèle** : il naît inactif, s'active s'il a au moins une étape.
- **`ApprovalInstance`** : type et référence du sujet (chaîne opaque, ici l'identifiant de
  l'ordre), code et libellé du circuit, statut, clôturée le et par. Ses **étapes sont copiées à
  l'ouverture** (`ApprovalInstanceStep`) : modifier ou désactiver le circuit ne les touche plus.
- **`ApprovalDecision`** : rang, libellé de l'étape, décideur, sens, commentaire, date. Ajoutée,
  jamais modifiée.

```mermaid
stateDiagram-v2
    [*] --> InProgress : POST instances, circuit actif
    InProgress --> InProgress : approve, étape non finale
    InProgress --> Approved : approve, dernière étape
    InProgress --> Rejected : reject avec commentaire
```

**La porte** : avant d'approuver un ordre de paiement, `TreasuryService` demande
`IApprovalGate.IsApprovedAsync`. Sans circuit actif pour le type, la réponse est oui (une
installation qui n'a rien configuré fonctionne comme avant). Avec un circuit actif, seule une
demande `Approved` pour cet ordre ouvre la porte. L'ordre doit ensuite être approuvé en
trésorerie, avec `treasury.approve`.

## Règles

| Règle | Où |
|---|---|
| Circuit né inactif ; activation avec au moins une étape ; un circuit actif ne peut être vidé | `ApprovalCircuit.Activate`, `ReplaceSteps` |
| Un seul circuit actif par type de sujet ; vérification non atomique, l'ouverture prend alors le plus petit code | `ApprovalService.SetCircuitActiveAsync`, `OpenInstanceAsync` |
| Type de sujet non modifiable après création | `ApprovalCircuit.UpdateDetails` |
| Rangs attribués de 1 à n dans l'ordre fourni, jamais par l'appelant | `ApprovalCircuit.ReplaceSteps` |
| Rôle requis parmi `RoleCatalog.ApprovalDeciderRoles` (`system.administrator`, `direction`, `exploitation.control`, `unit.manager`) | `ApprovalStep.RequireAllowedRole` |
| Instantané des étapes à l'ouverture | constructeur d'`ApprovalInstance` |
| Ouverture : circuit actif, référence obligatoire (100 caractères), une seule demande en cours par sujet (`ux_approval_instances_open_subject`, filtrée sur `InProgress`) | `ApprovalService.OpenInstanceAsync` ; `ApprovalInstanceConfiguration` |
| Décision sur l'étape courante seulement (plus petit rang non décidé) ; rôle du décideur lu dans les claims du jeton, sans tenir compte de la casse | `ApprovalInstance.Decide` ; `ApprovalsEndpoints.GetRoleClaims` |
| Celui qui a ouvert la demande (`CreatedBy`) ne la décide pas, ni en propre ni par délégation, et personne ne la décide pour son compte ; ses demandes ne remontent pas dans sa file « En attente » (décision 4 du [cahier des charges de Mon espace](../reorganisation/14-cahier-des-charges-mon-espace.md)) | `ApprovalInstance.Decide`, `IsOpenedBy` ; `ApprovalService.ListPendingAsync` |
| Décision par délégation : le rôle de l'étape peut venir d'une délégation active du délégant ; la décision garde les deux noms (`on_behalf_of`) ([fiche](mes-delegations.md)) | `ApprovalService.DecideAsync` ; `ApprovalDelegationLookup` |
| Rejet : commentaire obligatoire (500 caractères), clôt la demande | `ApprovalDecision` ; `ApprovalInstance.Decide` |
| Demande close immuable : `409` | `ApprovalService.DecideAsync` |
| Concurrence : transaction `Serializable`, `UPDATE` conditionnel sur `InProgress`, index unique `ux_approval_decisions_instance_rank` | `ApprovalService.DecideAsync`, `TryClaimOpenInstanceAsync` |
| Audit : `approvals.circuit.created`, `.updated`, `.activated`, `.deactivated` ; `approvals.instance.opened`, `.step_approved`, `.rejected` | `ApprovalService.WriteAuditAsync` |

## Limites connues

1. **Un seul sujet** : l'ordre de paiement. Budgets, achats, annulations de facture ne passent par
   aucun circuit.
2. **Désactiver le circuit rouvre la porte pour tous les ordres**, y compris ceux dont la demande
   a été rejetée : sans circuit actif, `IsApprovedAsync` répond oui. `approvals.write` suffit, et
   `exploitation.control` le détient avec `treasury.approve` : un même rôle peut contourner le
   circuit. Seul le journal d'audit en garde la trace.
3. **Séparation des tâches partielle** : celui qui a ouvert la demande ne la décide plus (lot « Mes
   délégations »), mais une même personne peut encore décider plusieurs étapes si elle porte les
   rôles requis, et rien n'empêche le décideur d'être celui qui a saisi l'ordre sans ouvrir la
   demande.
4. **Rôles système seulement** : une étape ne peut exiger qu'un des quatre rôles décideurs. Un
   utilisateur qui ne porte que des rôles personnalisés, même dotés d'`approvals.decide`, ne voit
   aucune demande dans sa file et ne peut rien décider.
5. **Ouverture manuelle** : rien n'ouvre la demande à la création de l'ordre ; il faut le bouton de
   l'écran Trésorerie et `approvals.write`. Après un rejet, une nouvelle demande peut être ouverte
   pour le même ordre.
6. **Sujet non vérifié, peu lisible** : l'API ne contrôle pas que la référence désigne un ordre
   existant, et la file « En attente » n'affiche que cette référence, sans montant ni bénéficiaire.
7. **Pas de périmètre d'unité** : une demande ne porte pas d'unité. Un décideur au périmètre
   restreint voit et décide les demandes de toutes les unités (`docs/security.md`, limite 2).
8. **Ni notification, ni délai, ni relance, ni escalade.** La délégation de validation existe depuis
   le module 1.9 ([fiche](mes-delegations.md)).
9. **Historique** : filtre de période sur la date d'ouverture, en jour UTC ; listes sans pagination,
   tri fait en mémoire.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Approvals/` |
| Application | `src/RaqmiSystem.Application/Approvals/`, `src/RaqmiSystem.Infrastructure/Approvals/` |
| API | `src/RaqmiSystem.Api/Endpoints/ApprovalsEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831080435_WaveApprovalsReporting.cs` (schéma `approvals`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/ApprovalsView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/ApprovalsTests.cs`, `tests/RaqmiSystem.Tests/ApprovalsEndpointTests.cs`, `tests/RaqmiSystem.Tests/ApprovalsGateTests.cs` |

Les tests de domaine couvrent les rangs, les rôles admis, l'activation, l'instantané, l'ordre des
étapes, le rôle du décideur, le commentaire de rejet et l'immuabilité. Les tests HTTP tournent sur
SQLite en mémoire : circuit à deux étapes de l'ouverture à l'approbation d'un ordre de paiement,
rejet, une seule demande en cours par sujet, droits d'écriture, rôle non décideur refusé,
instantané relu depuis la base, porte ouverte sans circuit puis fermée jusqu'à l'approbation.
Hors de cette liste : `TreasuryApprovalGateTests` (branchement réel côté trésorerie),
`HomeApprovalsPendingByRoleTests` et `SecuritySeederTests`. **Non couverts** : la désactivation
d'un circuit portant des demandes rejetées, les décisions concurrentes sur PostgreSQL, l'écran.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et un scénario e2e
ordre de paiement, demande, décisions, approbation en trésorerie ; trancher le rattachement du
module (domaine 01 ou service transversal) et décider du sort des ordres déjà rejetés quand un
circuit est désactivé.
