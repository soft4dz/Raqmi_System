# Journal d'audit (modules 22 et 30)

## Objectif

Tracer les actes sensibles posés à travers l'API (connexions, changements de droits, écritures
métier, paramétrage, sauvegardes) et les rendre consultables en lecture seule. Le même écran sert la
vue métier (22, « Audit & contrôle interne ») et la vue technique (30, « Journalisation &
traçabilité »). Le module ne propose aucun contrôle interne automatisé : il enregistre et affiche.

Écran : onglet `AuditTabItem` (« Journal d'audit »), vue inline dans `MainWindow.xaml` (code dans
`MainWindow.xaml.cs`), domaines cibles 15 et 22. La purge se déclenche depuis l'écran
Paramétrage global (`SettingsView`, bloc « Entretien »).

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Recherche paginée, du plus récent au plus ancien | `GET audit?from=&to=&userId=&action=&page=&pageSize=` | `audit.read` |
| Purge des entrées plus anciennes qu'un seuil | `POST audit/purge?olderThanDays=` | `security.seed` |

Les politiques acceptent aussi les clés cibles qui couvrent ces clés historiques (`audit.log.read`,
`admin.security.seed` ; `PermissionRegistry.AcceptedClaims`). Rôles du jeu de sécurité
(`SecuritySeeder`) : `audit.read` va à `system.administrator`, `direction` et
`exploitation.control` ; `security.seed` n'est donné qu'à `system.administrator`.

Côté écran : filtres Du / Au / Action, bouton « Actualiser », export CSV des lignes affichées
(`CsvExportHelper.BuildAuditLogCsv`). La règle de la purge (plancher de 30 jours, trace
`audit.purged` dans la même transaction) est décrite dans `docs/security.md`, section « Rules from
day one ».

## Données et cycle de vie

Entité `AuditLog` (`Domain/Audit/AuditLog.cs`), table `audit.audit_logs` (index sur `occurred_at`,
`user_id`, `action`) :

| Champ | Contenu |
|---|---|
| `UserId`, `UserName` | auteur, tiré du jeton (`SecurityContextExtensions.ToOperationContext`) |
| `Action`, `EntityName`, `EntityId` | ex. `auth.login.failed` / `security.users` / id |
| `IpAddress` | `HttpContext.Connection.RemoteIpAddress` (voir limite 1) |
| `DetailsJson` | détail en `jsonb` (ex. avant/après d'un paramétrage) |
| `OccurredAt` | horodatage UTC posé par le serveur (`AuditLogWriter.WriteAsync`) |

Pas de statut : une entrée est écrite une fois, jamais modifiée par l'application, et ne disparaît
que par la purge.

**Qui écrit.** `IAuditLogWriter` est injecté dans les services de 26 dossiers d'`Infrastructure`
(identité, authentification, paramétrage, organisation, recettes, clôture, trésorerie, facturation,
documents, catalogue, tarifs, hébergement, housekeeping, MICE, CRM, comptabilité, budget, créances,
approbations, reporting, maintenance, KPI, RH et paie, stocks, achats, cuisine, fiscalité), plus la
réinitialisation de mot de passe (`SecurityEndpoints.cs`) et la purge elle-même. Exemples
d'actions : `auth.login.success`, `auth.login.locked_out`, `auth.refresh.failed`,
`settings.application.updated`, `maintenance.backup.triggered`, `audit.purged`.

## Règles

| Règle | Où |
|---|---|
| `page` ≥ 1 et `pageSize` ≥ 1 (défauts 1 et 50), `from` ≤ `to`, sinon 400 | `AuditEndpoints.cs` → `MapGet` |
| Dates converties en UTC avant la requête ; tri par `OccurredAt` décroissant | `AuditQueryService.ApplyFilters` / `SearchAsync` |
| Filtre `action` : égalité exacte après `Trim` ; filtre `userId` exact | `AuditQueryService.ApplyFilters` |
| Purge : `olderThanDays` absent ou hors des bornes de la rétention (30 à 3 650 jours) → 400 | `AuditEndpoints.cs` → `MapPost("/purge")` |
| Seuil = `UtcNow − olderThanDays` ; suppression des entrées strictement antérieures | `AuditQueryService.PurgeOlderThanAsync` |
| Suppression et trace `audit.purged` (seuil, nombre) dans une seule transaction | `AuditQueryService.PurgeOlderThanAsync` |
| `Action` et `EntityName` obligatoires | `AuditLog` → `RequireValue` |
| Écran : confirmation avant purge, alerte si la rétention affichée diffère de l'enregistrée | `SettingsView.xaml.cs` → `PurgeAuditButton_Click` |
| Onglet visible avec `audit.read` | `MainWindow.Navigation.cs` → `ApplyModuleAccess` |

## Limites connues

1. **Adresse IP fausse derrière Caddy** (P1-14) : l'API n'appelle pas `UseForwardedHeaders`. En
   déploiement conteneurisé (`docker-compose.prod.yml`, `deploy/Caddyfile`), chaque entrée porte
   l'adresse du proxy. En on-premise Windows (sans proxy), c'est bien l'adresse du poste.
2. **Pas d'archivage automatique** : la rétention du Paramétrage (`AuditRetentionDays`) ne sert
   qu'à pré-remplir la purge manuelle. Le serveur n'impose que le plancher de 30 jours.
3. **L'écran ne montre qu'une page** : 100 entrées au plus, sans pagination ; pas de filtre par
   utilisateur alors que l'API l'accepte ; le détail `DetailsJson` n'est ni affiché ni exporté.
4. **Filtre Action exact** : l'aide « ex. Login » (`MainWindow.xaml`) ne trouve rien, les actions
   s'écrivent `auth.login.success`. L'export CSV écrit l'heure UTC sans le dire, alors que la grille
   affiche l'heure locale.
5. **`pageSize` sans maximum** : un client peut demander tout le journal d'un coup. (La borne haute
   de `olderThanDays`, dont l'absence rendait une erreur 500, est en place depuis le 2026-12-07.)
6. **Journal modifiable en base** : le rôle `raqmi_app` a `UPDATE` et `DELETE` sur le schéma `audit`
   (`deploy/postgres/create-app-role.sql`). La piste n'est protégée que par l'application.
7. **Pas de cloisonnement par unité** : un compte restreint qui détient `audit.read` voit toutes
   les unités (`docs/security.md`, limite 2 du filtre de périmètre).
8. **Couverture incomplète** : la supervision des postes n'écrit rien au journal par choix ; les
   refus d'autorisation (403) et la consultation du journal ne sont pas tracés. (Le module MICE, qui
   n'écrivait rien, est tracé depuis le 2026-12-07.)
9. **Contrôles internes non livrés** : le catalogue (`docs/modules-catalog.md`, module 22) les
   annonce ; seule la consultation existe.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Audit` |
| Application | `src/RaqmiSystem.Application/Security/IAuditQueryService.cs`, `src/RaqmiSystem.Application/Security/IAuditLogWriter.cs`, `src/RaqmiSystem.Infrastructure/Audit` |
| API | `src/RaqmiSystem.Api/Endpoints/AuditEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260828132618_InitialSchema.cs` |
| Desktop | `src/RaqmiSystem.Desktop/MainWindow.xaml` |
| Tests | `tests/RaqmiSystem.Tests/AuthenticationServiceTests.cs`, `tests/RaqmiSystem.Tests/UserAdministrationEndpointTests.cs`, `tests/RaqmiSystem.Tests/SettingsEndpointTests.cs` |

Les trois tests cités vérifient l'écriture du journal comme effet de bord (connexions,
administration des comptes, paramétrage). Deux tests ajoutés le 2026-12-07 couvrent la purge et ne
sont **pas encore cités** dans `screens.json` : `tests/RaqmiSystem.Tests/AuditPurgeEndpointTests.cs`
(SQLite : refus sous 30 jours sans rien supprimer ni tracer, 403 pour un lecteur) et
`tests/RaqmiSystem.Tests/Postgres/PostgresAuditPurgeTests.cs` (PostgreSQL réel en CI : seules les
entrées anciennes disparaissent, la trace porte l'auteur, l'adresse et le nombre). Aucun test ne
couvre la route de consultation `GET /audit` ni ses filtres.

Reste à faire pour **Production Ready** : tester `GET /audit` (filtres, bornes, 403), lire
l'adresse transmise par le proxy (P1-14), jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) et ajouter le scénario E2E.
