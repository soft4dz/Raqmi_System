# Security baseline

## Implemented foundation

The repository now contains the first security foundation:

- Users
- Roles
- Permissions
- Role-permission mapping
- User-role mapping
- Audit log
- JWT authentication
- PostgreSQL schema preparation
- Initial security seeding command

## Rules from day one

- No default administrator password is committed to the repository.
- No API key, database password or license secret should be committed.
- Production configuration must be injected by environment variables or a secure secret store.
- Passwords are hashed with PBKDF2-SHA256 and a per-password salt.
- JWT signing requires a key of at least 32 bytes.
- Every authentication attempt is written to the audit log.
- A locked-out account can no longer renew a session it already had open: `POST /api/v1/auth/refresh`
  refuses it (`auth.refresh.failed`, reason `locked_out`) and the presented token is consumed.
- Permissions are checked server-side through JWT claims and authorization policies.
- Sign-in is limited per client address (`POST /api/v1/auth/login`, 20 attempts per minute by
  default, answer `429` with `Retry-After`). It complements the per-account lockout (5 failures,
  15 minutes), which does nothing against one password tried on every account or against unknown
  user names. The client address is the workstation's own, also behind a declared proxy (see
  "Adresse cliente et noms d'hôte" below); behind a proxy that is NOT declared, the limit is shared
  by the whole site: declare the proxy, or raise the limit.
- The client address written to the audit log, the session history and used by the sign-in limit
  comes from `X-Forwarded-For` only when the connection comes from a declared proxy; a client that
  sends the header itself keeps its real address.
- In production the API answers only to the host names of `AllowedHosts` (`RAQMI_ALLOWEDHOSTS`,
  written by the installation scripts); any other `Host` gets `400`.
- The audit purge (`POST /api/v1/audit/purge`) refuses a retention outside the bounds of the
  retention setting (`ApplicationSettings.MinimumAuditRetentionDays` to
  `MaximumAuditRetentionDays`, 30 to 3,650 days) and records itself (`audit.purged` on
  `audit.audit_logs`: who, from where, threshold, count) in the same transaction as the deletion.

## Environment variables

Use double underscores for nested .NET configuration keys:

~~~bash
RAQMI_POSTGRES__HOST=localhost
RAQMI_POSTGRES__PORT=5432
RAQMI_POSTGRES__DATABASE=raqmi_system
RAQMI_POSTGRES__USER=raqmi
RAQMI_POSTGRES__PASSWORD=change-me

RAQMI_JWT__ISSUER=RaqmiSystem
RAQMI_JWT__AUDIENCE=RaqmiSystem.Client
RAQMI_JWT__SIGNINGKEY=replace-with-a-random-secret-of-at-least-32-bytes
RAQMI_JWT__ACCESSTOKENMINUTES=60

# Optional - sign-in rate limit per client address (defaults shown)
RAQMI_SECURITY__LOGINRATELIMIT__PERMITLIMIT=20
RAQMI_SECURITY__LOGINRATELIMIT__WINDOWSECONDS=60

# Optional - proxies whose X-Forwarded-For / X-Forwarded-Proto are trusted, in addition to the
# loopback (127.0.0.0/8, ::1). One address or CIDR network per index.
RAQMI_SECURITY__FORWARDEDHEADERS__KNOWNPROXIES__0=10.0.0.5
RAQMI_SECURITY__FORWARDEDHEADERS__KNOWNNETWORKS__0=172.30.80.0/24

# Host names the API answers to, separated by ";" ("*" = any, the value of
# appsettings.Production.json when the variable is absent)
RAQMI_ALLOWEDHOSTS=localhost;127.0.0.1;raqmi-srv;192.168.1.10
~~~

## Database preparation

Start PostgreSQL locally:

~~~bash
docker compose up -d postgres
~~~

Apply the security SQL scripts if you want to initialize the database manually:

~~~bash
psql -h localhost -U raqmi -d raqmi_system -f database/postgres/001_security_schema.sql
psql -h localhost -U raqmi -d raqmi_system -f database/postgres/002_security_seed.sql
~~~

## Initial administrator

The first administrator is optional and must be provided through environment variables:

~~~bash
RAQMI_INITIAL_ADMIN_EMAIL=admin@example.local
RAQMI_INITIAL_ADMIN_PASSWORD=replace-with-a-strong-temporary-password
~~~

Then run the seed command:

~~~bash
dotnet run --project src/RaqmiSystem.Api/RaqmiSystem.Api.csproj -- --seed-security
~~~

The created administrator is marked with MustChangePassword = true.

## Anti-lockout guards on user administration

An administration screen must never be able to put the installation into a state nobody can get it
out of. Three rules are enforced by `UserAdministrationService` - in the service, not in the user
interface, so no HTTP client can go around them. Each one is refused with `400 Bad Request` and an
explicit message:

1. A user cannot deactivate their own account.
2. A user cannot remove from their own roles the one that carries `users.write`.
3. The last ACTIVE holder of `users.write` can be neither deactivated nor stripped of it, by
   anyone. In other words, the installation always keeps at least one active account able to
   administer users.

Rule 3 is not theoretical: an access token is a permission snapshot taken at sign-in and is not
revoked when the account behind it is deactivated, so a just-deactivated administrator keeps a
usable token until it expires - and is exactly the caller able to close the door behind them.

Administrators never choose another person's password. Creating an account and resetting a password
both generate a CSPRNG temporary password, persist only its hash, flag the account
`MustChangePassword`, and return the secret exactly once in the HTTP response (there is no
email/SMTP infrastructure in this repository yet). It is never written to the audit log.

## API endpoints

| Endpoint | Protection |
|---|---|
| GET /health | Public |
| GET /health/database | Public health check |
| POST /api/v1/auth/login | Public login |
| GET /api/v1/me | Authenticated |
| GET /api/v1/security/permissions | users.read |
| GET /api/v1/security/roles | users.read |
| GET /api/v1/security/permission-migration-report | roles.read (ou admin.role.read) |
| GET /api/v1/security/users | users.read |
| GET /api/v1/security/users/{id} | users.read |
| POST /api/v1/security/users | users.write |
| PUT /api/v1/security/users/{id} | users.write |
| POST /api/v1/security/users/{id}/activate | users.write |
| POST /api/v1/security/users/{id}/deactivate | users.write |
| PUT /api/v1/security/users/{id}/roles | users.write |
| GET /api/v1/security/users/{id}/units | users.read |
| PUT /api/v1/security/users/{id}/units | users.write |
| POST /api/v1/security/users/{id}/unlock | users.write |
| POST /api/v1/security/users/{id}/reset-password | users.write |
| POST /api/v1/auth/refresh | Public (valid refresh token required) |
| POST /api/v1/account/change-password | Authenticated (own account) |
| GET /api/v1/account/security | workspace.self.read (own account) |
| GET /api/v1/account/sessions | workspace.self.read (own account) |
| POST /api/v1/account/sessions/{id}/revoke | workspace.self.read (own sessions only) |
| POST /api/v1/account/sessions/revoke-others | workspace.self.read (own account) |
| POST /api/v1/account/sessions/current/revoke | Authenticated (logout) |
| GET /api/v1/account/preferences | workspace.self.read (own account) |
| PUT /api/v1/account/preferences | workspace.self.read (own account) |
| GET /api/v1/account/favorites | workspace.self.read (own account) |
| PUT /api/v1/account/favorites | workspace.self.read (own account) |
| GET /api/v1/approvals/delegations | workspace.self.read (own delegations; all with workflow.delegation.manage) |
| POST /api/v1/approvals/delegations | workspace.self.read (own account; another delegator requires workflow.delegation.manage) |
| POST /api/v1/approvals/delegations/{id}/revoke | workspace.self.read (delegator, or workflow.delegation.manage) |
| GET /api/v1/messaging/conversations | messaging.conversation.use (own conversations only) |
| POST /api/v1/messaging/conversations | messaging.conversation.use (active recipients; linked dossier must be in every recipient's unit scope) |
| GET /api/v1/messaging/conversations/{id}/messages | messaging.conversation.use (participants only, administrators included: 404 otherwise) |
| POST /api/v1/messaging/conversations/{id}/messages | messaging.conversation.use (participants only) |
| POST /api/v1/messaging/conversations/{id}/messages/{messageId}/withdraw | messaging.conversation.use (author only) |
| POST /api/v1/messaging/conversations/{id}/read | messaging.conversation.use (participants only) |
| GET /api/v1/messaging/unread-count | messaging.conversation.use (own account) |
| GET /api/v1/messaging/recipients | messaging.conversation.use (active accounts) |
| GET /api/v1/workspace/agenda?from=&to= | workspace.agenda.use (own events; each ERP deadline source also needs its module's read key and the unit in scope; 93 days at most) |
| POST /api/v1/workspace/agenda/events | workspace.agenda.use (own account) |
| PUT /api/v1/workspace/agenda/events/{id} | workspace.agenda.use (author only, administrators included: 404 otherwise) |
| DELETE /api/v1/workspace/agenda/events/{id} | workspace.agenda.use (author only, administrators included: 404 otherwise) |
| GET /api/v1/workspace/agenda/reminders/due-count | workspace.agenda.use (own account) |
| GET /api/v1/audit | audit.read |
| POST /api/v1/audit/purge | security.seed |
| GET /api/v1/revenue/sample-summary | revenue.read |

Les routes des domaines P0 (Finance, PMS, Achats/Stocks, RH) exigent depuis le lot 2.1 la clé cible
`domaine.ressource.action` correspondante ; la clé historique reste acceptée (voir ci-dessous).

## Modèle de permissions `domaine.ressource.action`

Lot 2.1 de la réorganisation fonctionnelle (`docs/reorganisation/07-plan-migration.md`, phase 2). La
table de correspondance est le code : `src/RaqmiSystem.Domain/Identity/PermissionRegistry.cs`.

### Principe

- Chaque clé cible s'écrit `préfixe.ressource.action` (`finance.entry.post`) et porte l'identifiant
  stable de son domaine fonctionnel (`"03"`), sa ressource, son action, une description et la liste des
  **clés historiques qui la couvrent**.
- Les 83 clés historiques restent dans `PermissionCatalog`, avec leur valeur et leur constante : le
  client WPF et le garde de readiness les référencent par nom. Le registre s'y ajoute (92 constantes
  nouvelles ; `hr.payroll.close`, déjà au format cible, est sa propre cible).
- Conventions d'action : `read` consulter ; `manage` créer, modifier, activer ou désactiver un
  référentiel ou un document en brouillon (le `write` historique) ; puis un verbe propre pour chaque
  acte qui engage l'établissement — `post`, `close`, `reverse`, `approve`, `issue`, `validate`,
  `execute`, `decide`, `reconcile`, `inspect`, `process`, `export`, `record`, `remind`, `overbook`,
  `override`, `move`, `change_rate`, `seed`, `admin`.
- Une politique d'autorisation par clé du catalogue, générée dans `Program.cs` à partir de
  `PermissionRegistry.AcceptedClaims` ; `SecurityContextExtensions.HasPermission` (leviers optionnels
  comme la surréservation) applique la même règle. Le JWT ne change pas : un claim `permission` par
  clé détenue, aucun claim dérivé.

### Règle d'équivalence

| Clé demandée par la route | Claims acceptés | Exemple |
|---|---|---|
| Clé cible | elle-même **ou** une clé historique qui la couvre | `finance.entry.post` ← `accounting.post` |
| Clé historique **1:1** (ne couvre qu'une cible) | exactement la politique de sa cible | `accounting.post` ↔ `finance.entry.post` |
| Clé historique **composite** (couvre plusieurs cibles) | elle-même seulement | `users.write` n'est satisfaite ni par `admin.user.create` seule ni par les trois clés fines |

Une clé historique vaut donc toutes les clés fines qu'elle couvre ; une clé fine seule ne vaut jamais
la clé composite. C'est ce qui interdit l'extension silencieuse : sur une route restée sur
`users.write` (le socle n'est pas dans le lot P0), un rôle qui ne détient que `admin.user.create` reçoit
403. Les huit alias PMS que `Program.cs` déclarait un par un (`lodging.reserve` acceptait
`lodging.write`, `lodging.checkout` acceptait `lodging.checkin`…) sont exprimés comme des couvertures
ordinaires — `lodging.write` et `lodging.reserve` couvrent tous deux `lodging.reservation.create` — avec
le même effet ; `lodging.change_rate`, `lodging.override_restriction` et `lodging.overbooking` n'héritent
toujours de rien.

### Mappings composites (1:n)

| Clé historique | Clés cibles couvertes |
|---|---|
| `users.write` | `admin.user.create`, `admin.user.update`, `admin.user.deactivate` |
| `accounting.write` | `finance.chart.manage`, `finance.entry.manage`, `finance.party.manage` |
| `treasury.write` | `finance.bank_account.manage`, `finance.receipt.manage`, `finance.payment_order.manage` |
| `lodging.write` | `lodging.reservation.create`, `lodging.reservation.cancel`, `lodging.reservation.noshow`, `lodging.room.manage`, `lodging.rate.manage`, `lodging.night_audit.execute` |
| `lodging.checkin` | `lodging.checkin.execute`, `lodging.checkout.execute`, `lodging.stay.move`, `lodging.folio.manage` |
| `inventory.write` | `inventory.item.manage`, `inventory.movement.record`, `inventory.count.manage` |
| `purchasing.write` | `purchasing.supplier.manage`, `purchasing.order.manage` |
| `hr.write` | `hr.employee.manage`, `hr.time.manage` |

### Alias 1:1

| Préfixe historique | Clés cibles (domaine) |
|---|---|
| `users.read`, `roles.*`, `security.seed`, `units.*`, `settings.*` | `admin.user.read`, `admin.role.read`, `admin.role.update`, `admin.security.seed`, `admin.unit.read`, `admin.unit.manage`, `admin.settings.read`, `admin.settings.update` (02) |
| `revenue.*` | `finance.revenue.read`, `finance.revenue.record`, `finance.revenue.validate` (03) |
| `treasury.read`, `treasury.approve` | `finance.treasury.read`, `finance.payment_order.approve` (03) |
| `accounting.read/post/reverse/reconcile/close/admin` | `finance.accounting.read`, `finance.entry.post`, `finance.entry.reverse`, `finance.party.reconcile`, `finance.period.close`, `finance.accounting.admin` (03) |
| `budget.*`, `receivables.*` | `finance.budget.read`, `finance.budget.manage`, `finance.budget.approve`, `finance.receivable.read`, `finance.receivable.remind` (03) |
| `customers.*`, `crm.*` | `crm.customer.read`, `crm.customer.manage`, `crm.guest.read`, `crm.guest.manage`, `crm.loyalty.post` (04) |
| `invoices.*` | `billing.invoice.read`, `billing.invoice.manage`, `billing.invoice.issue` (05) |
| `lodging.read`, clés fines PMS, `closing.*` | `lodging.front_office.read`, `lodging.reservation.create/cancel/noshow/overbook`, `lodging.room.manage`, `lodging.rate.manage`, `lodging.night_audit.execute`, `lodging.checkout.execute`, `lodging.stay.move`, `lodging.stay.change_rate`, `lodging.restriction.override`, `lodging.closing.read/close/reopen` (06) |
| `tariffs.*` | `revenue.rate.read`, `revenue.rate.manage` (07) |
| `housekeeping.*` | `housekeeping.task.read`, `housekeeping.task.manage`, `housekeeping.room.inspect` (08) |
| `mice.*` | `mice.event.read`, `mice.event.manage` (09) |
| `kitchen.*` | `fnb.kitchen.read`, `fnb.kitchen.manage` (10) |
| `inventory.read`, `inventory.validate` | `inventory.stock.read`, `inventory.count.validate` (11) |
| `purchasing.read/approve/receive` | `purchasing.order.read`, `purchasing.order.approve`, `purchasing.receipt.execute` (12) |
| `hr.read`, `hr.payroll`, `hr.payroll.close` | `hr.employee.read`, `hr.payroll.process`, `hr.payroll.close` (13) |
| `approvals.*` | `workflow.request.read`, `workflow.request.decide` (01), `workflow.circuit.manage` (02) |
| `dashboard.read`, `reports.*`, `kpi.admin` | `pilotage.dashboard.read`, `pilotage.report.execute`, `pilotage.report.export`, `pilotage.kpi.admin` (20) |
| `audit.read`, `maintenance.*`, `sync.read` | `audit.log.read`, `system.backup.read`, `system.backup.execute`, `system.workstation.read` (22) |

### Rôles système

`SecuritySeeder` accorde à chaque rôle système une clé cible **si et seulement si** l'une de ses clés
historiques la couvre — équivalence stricte, aucune extension, et les clés historiques restent
accordées. Les clés cibles sont des lignes de `security.permissions` insérées par le seeder sur une base
déjà en service (aucune migration de schéma) ; un second passage ne change rien. La règle
`RoleCatalog.ApprovalDeciderRoles` tient sur `approvals.decide` et sur `workflow.request.decide`.

`workflow.delegation.manage` (01, lot « Mes délégations ») est une clé cible **sans clé historique** :
aucun rôle système ne la reçoit par équivalence, seul le profil administrateur (toutes les clés) la
détient. Elle permet de créer la délégation de validation d'un absent et de révoquer celle de
n'importe quel compte ([fiche](modules/mes-delegations.md)).

`messaging.conversation.use` (01, lot « Messagerie interne ») est elle aussi une clé cible **sans
clé historique**, mais **semée dans tous les profils** : chacun peut écrire à un collègue. Elle
n'ouvre la lecture que des conversations dont le compte est participant ; aucune clé, pas même
celles de l'administrateur, ne lit les messages des autres. Le journal d'audit n'en garde jamais
le texte ([fiche](modules/messagerie-interne.md)).

`workspace.agenda.use` (01, lot « Mon agenda ») est de la même sorte : clé cible sans clé
historique, semée dans tous les profils. Elle n'ouvre que les événements personnels du compte —
aucune clé, pas même celles de l'administrateur, ne lit l'agenda d'un autre — et **n'ouvre aucune
échéance de l'ERP par elle-même** : chaque source exige encore la clé de lecture de son module et
l'unité dans le périmètre. Le journal d'audit ne garde ni le titre, ni le lieu, ni la note d'un
événement ([fiche](modules/mon-agenda.md)).

Les quatre clés des **sessions de caisse** (03, point P1-13) sont des clés cibles sans clé
historique, semées par profil : `finance.cash_session.read` (caissier, responsable d'unité,
exploitation et contrôle, direction), `finance.cash_session.operate` (caissier, responsable
d'unité), `finance.cash_session.validate` (responsable d'unité, exploitation et contrôle) et
`finance.cash_register.manage` (responsable d'unité). La réception n'en reçoit aucune. Le caissier
ne valide jamais sa propre session, ce que la base tient aussi (`ck_cash_sessions_validator`)
([fiche](modules/sessions-de-caisse.md)).

### Rôles personnalisés : rapport puis migration

Le seeder ne touche jamais un rôle personnalisé (risque R02). Procédure :

1. `GET /api/v1/security/permission-migration-report` (`roles.read`) : pour chaque rôle non système,
   les clés historiques détenues, les clés cibles déjà détenues et les **clés cibles manquantes**
   (strictement celles que ses clés historiques couvrent).
2. Accorder les clés manquantes au rôle, sans retirer les clés historiques.
3. Vérifier `IsMigrated = true` dans le rapport.

Ne pas retirer les clés historiques d'un rôle personnalisé tant que le client WPF évalue
`PermissionCatalog.<ConstanteHistorique>` pour ses boutons (`HasPermission`) : le serveur accepterait la
clé cible, l'écran resterait en lecture seule. Le garde anti-verrouillage de l'administration des
utilisateurs raisonne aussi sur `users.write` ; il suivra le retag du socle.

### Règle de retrait

Une clé historique ne peut être retirée du catalogue, des politiques et des rôles qu'après **une version
de compatibilité** complète pendant laquelle elle était marquée obsolète, avec une **télémétrie d'usage
nulle** sur cette version (aucun JWT émis ne la portait, aucune route ne l'exigeait, aucun rôle
personnalisé ne la détenait d'après le rapport). Le retrait est un lot dédié qui met à jour le registre,
le client WPF, le garde de readiness et cette page. Les tests `RbacPermissionRegistryTests`,
`RbacPolicyMatrixTests`, `SecuritySeederTests` et `PermissionCatalogTests` fixent l'état courant.

## Périmètre utilisateur ↔ unité

Lot **A6a** de la réorganisation (`docs/reorganisation/10-plan-comprime.md`) : modèle, claims, filtre
d'API, administration et rôle `reception`. Le contrôle **dans chaque service métier** est le lot A6b, qui
n'est pas livré ; les deux limites du filtre décrites plus bas en découlent.

### Modèle

Table `security.user_unit_assignments` (`UserUnitAssignment`) : un utilisateur, un code d'unité (clé
étrangère vers `organization.hotel_units.code`, suppression de l'unité refusée), une validité optionnelle
(`valid_from`, `valid_to` exclu), qui a affecté et quand. Unicité (utilisateur, unité) tenue par un index
unique. L'entité et sa configuration EF sont livrées ; le `DbSet` et la migration correspondante sont à
générer à l'intégration (les tests construisent le schéma par `EnsureCreated`).

Sémantique, volontairement asymétrique pour rester compatible avec l'existant :

- **aucune affectation = périmètre global**. Les rôles système et tous les comptes créés avant ce lot
  n'ont aucune ligne et voient tout, exactement comme avant. Le périmètre se restreint par un acte
  d'administration explicite et audité, jamais par défaut ;
- **au moins une affectation = périmètre restreint** aux affectations en validité à l'instant où le jeton
  est émis. Un compte dont toutes les affectations sont expirées n'a accès à **aucune** unité : une
  restriction qui expire ne redevient jamais globale par accident.

### Jeton

`IUnitScope { IsGlobal, AllowedUnitCodes, Allows(code) }` est photographié dans le JWT à la connexion et
**relu en base à chaque `POST /api/v1/auth/refresh`** : une affectation retirée disparaît du jeton
suivant, comme un rôle retiré en fait disparaître les permissions. Le jeton ne porte que des codes.

| Périmètre | Claims portés |
|---|---|
| global | `scope=global` |
| restreint | un claim `unit=<CODE>` par unité autorisée (majuscules) ; jamais de claim `scope` |
| restreint, aucune unité en validité | `scope=none` |
| jeton émis avant ce lot | aucun claim de périmètre : lu **global** jusqu'à son expiration (`AccessTokenMinutes`) |

La réponse de connexion et `GET /api/v1/me` exposent `unitScope { isGlobal, units[] }` ; le client WPF
l'affiche dans le bandeau de session (« Toutes les unités », la liste des codes, ou « Aucune unité ») —
affichage seulement, le serveur fait autorité sur chaque route.

### Filtre d'API (`UnitScopeEndpointFilter`, groupe `/api/v1`)

Après authentification et autorisation, pour un appelant au périmètre **restreint** (un appelant global
n'est jamais filtré), le filtre lit :

1. la valeur de route `hotelUnitCode` ;
2. le paramètre de requête `hotelUnitCode` (clé et valeur comparées sans casse) ;
3. dans chaque argument lié à la route, une propriété publique `HotelUnitCode` de type chaîne — la forme
   de tous les corps de création (recette, réservation, type de chambre, événement…).

Chaque code trouvé doit être dans le périmètre, sinon **403** avec `ErrorResponse` :
`{ "message": "L'unite hoteliere 'X' n'est pas dans votre perimetre (unites autorisees : A, B). …" }`.

**Préfixes exemptés** : `/api/v1/auth/*`, `/api/v1/me`, `/api/v1/health/*`, `/api/v1/security/*`,
`/api/v1/organization/*`, `/api/v1/settings`. Se connecter, lire son contexte, administrer les comptes
(dont leurs affectations) et les unités elles-mêmes ne dépendent pas du périmètre de l'administrateur.

**Préfixes effectivement couverts** (routes portant `hotelUnitCode` en route, en requête ou dans le
corps) :

| Module | Préfixes sous `/api/v1` |
|---|---|
| PMS | `/lodging/availability`, `/lodging/front-desk`, `/lodging/room-types`, `/lodging/rooms` (liste, création, `{id}/out-of-order`, `{id}/out-of-service`), `/lodging/reservations` (liste, création), `/lodging/occupancy`, `/lodging/room-blocks`, `/lodging/policy`, `/lodging/restrictions`, `/lodging/overbooking`, `/lodging/business-date`, `/lodging/forecast`, `/lodging/tape-chart`, `/lodging/arrivals`, `/lodging/departures`, `/lodging/in-house`, `/lodging/no-shows`, `/lodging/night-audit`, `/lodging/extras`, `/lodging/packages`, `/lodging/cancellation-policies`, `/lodging/yield-rules` |
| Tarifs | `/tariffs/plans` (liste, création), `/tariffs/resolve` |
| Housekeeping | `/housekeeping/board`, `/housekeeping/day-sheet`, `/housekeeping/tasks` (liste, génération), `/housekeeping/minibar/items`, `/housekeeping/minibar/consumptions` |
| MICE | `/mice/spaces` (liste, `{hotelUnitCode}/{code}`), `/mice/events` (liste, création), `/mice/allotments` (liste, création) |
| CRM | `/crm/satisfaction`, `/crm/satisfaction/nps`, `/crm/interactions` |
| Exploitation et finance | `/revenue/daily` (liste, `summary`, création), `/closing/daily`, `/treasury/receipts` (liste, `summary`, création, modification), `/billing/invoices` (liste, création), `/budget/plans` (liste, création), `/budget/variance` |
| Stocks, RH, pilotage, système | `/inventory/warehouses` (création, modification), `/hr/employees` (liste, création, modification), `/kpis/thresholds`, `/sync/stations/heartbeat` |

**Deux limites, assumées, que seul le contrôle dans les services métier (A6b) lèvera :**

1. **Une liste appelée sans paramètre d'unité n'est pas filtrée.** `GET /api/v1/revenue/daily` sans
   `hotelUnitCode` rend aujourd'hui toutes les unités, à un compte restreint comme à un compte global. Le
   filtre refuse ce qui est *demandé* hors périmètre ; il ne restreint pas ce qui n'est pas précisé.
   **Levée le 2026-12-10 pour les tableaux de bord directionnel et PDG** :
   `GET /api/v1/pilotage/directional-dashboard` (et son détail et son export),
   `GET /api/v1/revenue/daily/dashboard`, `GET /api/v1/pilotage/group-dashboard/v2` (et son détail et
   son export) et la première route `GET /api/v1/pilotage/group-dashboard` lisent le périmètre du jeton
   (`IUnitScope`) dans le service et ne rendent que les unités autorisées, même sans `hotelUnitCode`
   (`DirectionalDashboardEndpointTests`, `GroupOverviewEndpointTests`) ; les totaux du PDG ne
   comptent que ces unités, et les indicateurs sans unité (décaissements, sorties engagées, GOP)
   n'y sont calculés que pour un compte global. **Restent non filtrés** : le cockpit DEC
   (`/pilotage/dec-cockpit`) et les listes ci-dessus.
2. **Une route qui n'identifie l'unité qu'après chargement n'est pas couverte.** Tout ce qui est adressé
   par identifiant — `/lodging/reservations/{id}/…` (arrivée, départ, annulation, folio),
   `/billing/invoices/{id}/…`, `/treasury/receipts/{id}`, `/revenue/daily/{id}` (dont soumission et
   validation), `/inventory/movements|transfers|counts`, `/lodging/deposits`, `/mice/events/{id}/…`,
   `/housekeeping/tasks/{id}/…` — et les modules dont la requête ne porte pas d'unité (`/accounting`,
   `/approvals`, `/purchasing`, `/kitchen`, `/maintenance`, `/reporting`, `/crm/guests|segments|loyalty|campaigns`,
   `/hr` hors employés, `/audit`, `/kpis` en lecture).

Le filtre est la première ligne, pas la dernière. `UnitScopeEndpointFilterTests` le prouve sur la route, la
requête et le corps (accepté, refusé, casse), sur un périmètre global, sur `scope=none`, sur les
exemptions et sur une requête anonyme ; il fige aussi la limite 1 pour qu'A6b la change sciemment.

### Administration du périmètre

| Route | Permission | Effet |
|---|---|---|
| `GET /api/v1/security/users/{id}/units` | `users.read` | `{ userId, userName, isGlobal, units[{ hotelUnitCode, assignedAt, assignedBy, validFrom, validTo }] }` ; 404 si le compte n'existe pas |
| `PUT /api/v1/security/users/{id}/units` | `users.write` | Remplacement **complet** du périmètre (`{ "units": ["HOTELA"] }`, codes normalisés en majuscules, doublons fondus). `units: []` rend le compte **global** ; champ absent → 400 ; code inconnu → 400 et **rien** n'est enregistré, pas même les codes valides ; une unité conservée garde sa date d'affectation ; audit `security.user.units_changed` avec l'avant et l'après |

Le changement s'applique au **prochain jeton** du compte (connexion ou rafraîchissement). Dans le client
WPF, `UsersView` propose les unités (actives et désactivées ; `units.read` requis pour les lister, sinon
l'écran le dit et le reste du module fonctionne) sous les rôles du compte sélectionné, et confirme avant
d'enregistrer en montrant l'avant et l'après.

### Rôle système `reception`

Le comptoir du PMS, jusqu'ici tenu par `cashier` — qui porte aussi la caisse (`treasury.write`,
`revenue.write`) et le night audit. `reception` reçoit strictement `settings.read`, `lodging.read`,
`lodging.checkin`, `lodging.reserve`, `lodging.checkout`, `lodging.room_move`, `lodging.noshow`,
`lodging.cancel`, `customers.read`, `customers.write`, `crm.read`, `housekeeping.read`, `invoices.read`,
`treasury.read`, plus les clés cibles que ces clés historiques couvrent (règle d'équivalence du seeder).
Ni caisse, ni `lodging.night_audit`, ni émission de facture, jamais `approvals.decide` :
`RoleCatalog.ApprovalDeciderRoles` est inchangé, et `cashier` n'a pas été modifié
(`SecuritySeederTests`, `RbacPolicyMatrixTests`).

## Session du client lourd

`POST /api/v1/auth/login` rend un jeton d'accès (`RAQMI_JWT__ACCESSTOKENMINUTES`, 60 min par défaut),
sa date d'expiration et un jeton de rafraîchissement à usage unique (rotation à chaque
`POST /api/v1/auth/refresh`, voir `RefreshTokenEndpointTests`). Le client WPF (`RaqmiApiClient`)
conserve les trois et applique, à chaque appel authentifié, la politique de
`RaqmiSystem.Application.Security.TokenRenewalPolicy` (testée sans WPF par `ApiClientSessionTests`) :

1. **Renouvellement proactif** : si le jeton d'accès expire dans moins de deux minutes, il est renouvelé
   avant l'envoi de la requête. Une session de travail ne s'interrompt donc plus toutes les 60 minutes.
2. **Sur `401`** : un seul renouvellement via `/auth/refresh`, puis un seul rejeu de la requête. Un second
   `401` est rendu tel quel, jamais de boucle.
3. **Renouvellement refusé** (`401`/`403`/`400` sur `/auth/refresh` : jeton expiré, déjà consommé,
   révoqué par un changement de mot de passe, compte désactivé) : la session est fermée et
   `SessionExpiredException` — une `InvalidOperationException`, que chaque écran affiche déjà — porte le
   message « Votre session a expiré. Reconnectez-vous pour continuer. ». Une panne transitoire du
   renouvellement (`5xx`) ne ferme pas la session : le prochain appel réessaiera.
4. **Concurrence** : un seul renouvellement en vol par client. Des appels parallèles qui reçoivent le
   même `401` attendent puis réutilisent le jeton fraîchement obtenu — sans cela, la rotation à usage
   unique rejetterait les renouvellements suivants comme des réutilisations et ferait tomber la session.

Chaque appel du client est borné à **30 secondes** (`RaqmiApiClient.DefaultRequestTimeout`, surchargeable
par la variable `RAQMI_DESKTOP_HTTP_TIMEOUT_SECONDS`, de 5 à 300 s) : une coupure réseau est annoncée à
l'opérateur en une demi-minute au lieu des 100 secondes par défaut de `HttpClient`.

Ce délai est appliqué **par appel** (`RequestDeadline`, `HttpClient.Timeout` étant laissé infini) et
non comme plafond global : une seule exception l'utilise, le déclenchement d'une sauvegarde
(`POST /maintenance/backups/trigger`), qui attend `BackupPolicy.TriggerRequestTimeout` (17 minutes,
soit les 15 minutes que le serveur accorde à `pg_dump` plus deux de marge). Un poste qui raccrochait
au bout de 30 s coupait la requête, et le serveur tuait alors le dump en cours.

**Sessions.** Chaque jeton de rafraîchissement porte sa session (`session_id`, héritée à chaque
rotation) et le poste déclaré à la connexion (clé d'installation, nom de machine, version) ; chaque
jeton d'accès porte la session dans le claim `session_id`. « Ma sécurité » (module 1.6,
`docs/modules/ma-securite.md`) liste les sessions du compte et en ferme une, ou toutes sauf la
courante. Fermer une session révoque sa famille de jetons : le poste ne peut plus renouveler, et son
jeton d'accès en cours reste valable jusqu'à son expiration.

La déconnexion (`LogoutAsync`) ferme la session côté serveur (`POST /account/sessions/current/revoke`,
cinq secondes au plus, échec ignoré) puis localement. Le changement de mot de passe révoque toutes les
sessions du compte, y compris celle du poste qui le demande : elle prend fin au plus tard à
l'expiration de son jeton d'accès.

## Adresse cliente et noms d'hôte (P1-14, P1-10)

**Adresse cliente.** `UseForwardedHeaders` est le premier middleware de l'API
(`Security/ForwardedHeadersSetup.cs`). Il remplace l'adresse de la connexion par celle de
`X-Forwarded-For`, et le schéma par celui de `X-Forwarded-Proto`, **seulement** quand la connexion
vient d'un proxy de confiance : le bouclage local (`127.0.0.0/8`, `::1`, valeurs d'ASP.NET Core)
plus les adresses de `Security:ForwardedHeaders:KnownProxies` et les réseaux CIDR de
`Security:ForwardedHeaders:KnownNetworks`. Conséquences :

- derrière Caddy (pile Docker), le journal d'audit, l'historique des connexions, les sessions et la
  limite de connexion voient l'adresse du poste, et la limite compte chaque poste à part ;
- un poste qui joint l'API directement et envoie lui-même `X-Forwarded-For` n'est pas cru : il ne
  peut ni signer l'audit d'une autre adresse, ni changer d'adresse à chaque essai pour échapper à la
  limite ;
- `ForwardLimit = 1` : seule la dernière adresse de la chaîne, celle qu'a ajoutée le proxy de
  confiance, est retenue ; ce qu'un client a glissé avant est ignoré. Caddy écarte de toute façon
  l'en-tête reçu d'un client tant que `trusted_proxies` n'est pas réglé (`deploy/Caddyfile`) ;
- `X-Forwarded-Host` n'est pas traité : le nom d'hôte reste celui que filtre `AllowedHosts` ;
- une entrée illisible dans ces listes arrête le démarrage au lieu d'être ignorée.

Pile Docker : le réseau `edge` de `docker-compose.prod.yml` ne porte que Caddy et l'API, sur un
sous-réseau fixe (`RAQMI_PROXY_SUBNET`, par défaut `172.30.80.0/24`) déclaré à l'API ; la passerelle
Docker de ce réseau (l'hôte) en fait partie, comme le bouclage en installation sur site. Installation
sur site : pas de proxy, l'en-tête est donc ignoré ; un proxy sur une autre machine se déclare par
`RAQMI_SECURITY__FORWARDEDHEADERS__KNOWNPROXIES__0`.

**Noms d'hôte.** `appsettings.Production.json` garde `AllowedHosts: "*"` pour ne casser aucune
installation : la valeur restrictive dépend de chaque hôtel et vient de l'installation.
`deploy/onpremise/install-server.ps1` écrit `RAQMI_ALLOWEDHOSTS` dans `raqmi.env.ps1` (localhost,
nom et adresses IPv4 du serveur, nom DNS complet en domaine, plus `-AllowedHosts` pour un alias) ;
`update-server.ps1 -AllowedHosts auto` l'ajoute à un serveur déjà installé ; la pile Docker le lit
dans `RAQMI_ALLOWED_HOSTS` (`.env`). Un `Host` hors liste reçoit `400 Invalid Hostname`. Détails :
`docs/deployment-onpremise.md` et `docs/deployment.md`.

Tests : `ForwardedHeadersTests` (adresse retenue par l'audit et par la limite derrière un proxy de
confiance, réseau déclaré, bouclage, en-tête d'un client direct ignoré, chaîne d'adresses, entrée
invalide).

## Next security tasks

- Lot A6b : faire respecter le périmètre utilisateur ↔ unité dans chaque service métier (listes sans
  paramètre d'unité, routes adressées par identifiant), en s'appuyant sur `IUnitScopeProvider`.
- Retaguer les domaines hors P0 (socle, CRM, MICE, Housekeeping, F&B, Pilotage, Système) vers les clés
  cibles, puis faire évaluer les clés cibles par le client WPF.
