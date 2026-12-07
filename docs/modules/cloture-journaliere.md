# Clôture journalière (module 4.5)

## Objectif

**Verrouiller officiellement une journée d'exploitation** (date métier) pour une unité hôtelière,
et la **rouvrir avec un motif** quand une correction s'impose. La clôture refuse une journée dont
des recettes sont encore en brouillon ou soumises ; une journée clôturée n'accepte plus de saisie
de recette, et la date métier du PMS passe au lendemain. Ce module **ne passe pas le night
audit** : contrôles, nuitées et rapport vivent dans le PMS (voir plus bas).

Écran : onglet `ClosingTabItem` (« Clôture journalière & Night Audit » au catalogue des modules,
« Clôture journalière » sur l'onglet), vue `Views/ClosingView.xaml`.

## Ce qui est livré

| Fonction | Route (`/api/v1/closing/daily...`) | Permission |
|---|---|---|
| Liste des clôtures : période, unité | `GET ?from=&to=&hotelUnitCode=` | `lodging.closing.read` |
| Clôture d'une journée pour une unité | `GET /{businessDate}/{hotelUnitCode}` | `lodging.closing.read` |
| Clôturer, ou reclôturer une journée rouverte | `POST /close` | `lodging.closing.close` |
| Rouvrir avec motif | `POST /{id}/reopen` | `lodging.closing.reopen` |

Clés historiques équivalentes (alias 1:1, `PermissionRegistry`) : `closing.read`, `closing.close`,
`closing.reopen`. Rôles du jeu de sécurité : la lecture va à `direction`, `exploitation.control`,
`unit.manager` et `reader` ; la clôture à `exploitation.control` et `unit.manager` ; **la
réouverture au seul `exploitation.control`** (plus `system.administrator`). `cashier` passe le
night audit du PMS mais ne clôture pas ; `reception` ne fait ni l'un ni l'autre.

L'accueil « Mon Espace » propose la file « Journées à clôturer » (lecture
`lodging.front_office.read`, action `lodging.closing.close`, `HomeWorkQueueCatalog`).

## Données et cycle de vie

**`DailyClosing`** (`exploitation.daily_closings`) : date métier, unité, statut, clôturée le et
par, rouverte le et par, motif de réouverture, notes (1 000 caractères). **Une seule ligne par
journée et par unité** : une reclôture réutilise la ligne et garde la trace de la **dernière**
réouverture ; les précédentes ne restent qu'au journal d'audit.

```mermaid
stateDiagram-v2
    [*] --> Closed : POST close
    Closed --> Reopened : POST reopen avec motif
    Reopened --> Closed : POST close (reclôture)
```

### Frontière avec le night audit du PMS

| Acte | Où | Effet |
|---|---|---|
| Night audit | PMS, `POST /api/v1/lodging/night-audit/run` (`lodging.night_audit.execute`), onglet `PmsTabItem` | contrôles bloquants, pose des nuitées, trace `NightAuditRun` ; **ne crée aucune clôture** |
| Clôture journalière | ce module | crée ou reclôt `DailyClosing` ; **ne vérifie pas** qu'un night audit a été passé |
| Date métier PMS | `BusinessDay.Resolve`, lu par `LodgingService.ResolveBusinessDateAsync` | lendemain de la dernière journée `Closed` ; une réouverture la fait reculer |
| Verrou des recettes | `DailyRevenueService`, via `IDailyClosingReadService.IsClosedAsync` | création, modification et changement de statut refusés sur une journée `Closed` |
| Suivi | cockpit DEC, tableau de bord groupe | comptent les journées passées non clôturées (`Reopened` = non clôturée) |

## Règles

| Règle | Où |
|---|---|
| Unité obligatoire, existante et active | `DailyClosingService.CloseAsync` |
| Pas de clôture d'une journée future (date UTC du serveur, voir P1-12) | `DailyClosingService.CloseAsync` |
| Refus tant qu'une recette du jour et de l'unité est `Draft` ou `Submitted`, à la première clôture comme à la reclôture | `DailyClosingService.CloseAsync` |
| Journée déjà `Closed` : `409` | `DailyClosingService.CloseAsync` |
| Une clôture par journée et par unité : index unique `ix_daily_closings_business_date_hotel_unit_code` ; deux premières clôtures concurrentes : la seconde reçoit `409` | `DailyClosingConfiguration` ; `CloseAsync` |
| Statuts contraints en base (`ck_daily_closings_status`) ; unité en clé étrangère `Restrict` | `DailyClosingConfiguration` |
| Réouverture : seulement depuis `Closed`, motif obligatoire (500 caractères) | `DailyClosing.Reopen` |
| Reclôture : seulement depuis `Reopened` ; une note non vide remplace l'ancienne, une note vide la garde | `DailyClosing.CloseAgain` |
| Audit : `exploitation.daily_closing.closed` (avec `Reclosed`), `exploitation.daily_closing.reopened` (avec le motif) | `DailyClosingService.WriteAuditAsync` |
| Écran : boutons actifs selon `closing.close` et `closing.reopen` | `ClosingView.xaml.cs` |

## Limites connues

1. **Aucun lien contrôlé avec le night audit.** La clôture ne cherche pas de `NightAuditRun` pour
   la journée, et le night audit ne clôture pas. L'ordre des deux gestes repose sur l'utilisateur.
2. **Une seule précondition** : les recettes journalières. Ni caisse, ni folios ouverts, ni
   factures en brouillon, ni départs en retard ne bloquent la clôture.
3. **Verrou limité aux recettes.** Seul `DailyRevenueService` interroge `IsClosedAsync` ; la
   trésorerie, la facturation et le PMS n'empêchent pas une écriture datée d'une journée close.
4. **Pas d'ordre imposé** : une journée peut être clôturée alors que la veille ne l'est pas. La
   date métier PMS saute alors au lendemain de la clôture la plus récente ; le trou n'est que
   signalé (cockpit DEC, tableau de bord groupe).
5. **Réouverture sans limite d'ancienneté** : toute journée close, même ancienne, peut être
   rouverte ; seule la permission la restreint. La ligne ne garde que la dernière réouverture.
6. **Clôture unité par unité** : pas de clôture groupée de toutes les unités d'un hôtel.
7. **Indicateurs non rafraîchis** : le déclencheur `KpiRefreshTrigger.OnDailyClosing` est déclaré,
   mais la clôture n'appelle aucun recalcul.
8. **Périmètre d'unité partiel.** Le filtre de périmètre (`UnitScopeEndpointFilter`) cherche un
   paramètre nommé `hotelUnitCode` : il contrôle la clôture (corps), la liste filtrée par unité et,
   depuis le 2026-12-07, la lecture `GET /{businessDate}/{hotelUnitCode}` (son segment s'appelait
   `unitCode` et échappait au filtre ; `UnitScopeEndpointFilterTests`). Restent hors contrôle la
   réouverture par identifiant et la liste sans unité, qui rend toutes les unités.
9. **Concurrence peu protégée hors première clôture** : pas de jeton de concurrence sur
   `DailyClosing` ; la transaction de `CloseAsync` garde le niveau d'isolation par défaut (choix
   documenté dans le code) et la réouverture n'est pas transactionnelle. Non testé sous charge.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Closing/` |
| Application | `src/RaqmiSystem.Application/Closing/`, `src/RaqmiSystem.Infrastructure/Closing/` |
| API | `src/RaqmiSystem.Api/Endpoints/ClosingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs` (schéma `exploitation`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/ClosingView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/ClosingTests.cs`, `tests/RaqmiSystem.Tests/ClosingEndpointTests.cs` |

Les tests de domaine couvrent la création, la réouverture (motif, statut), la reclôture et ses
notes. Les tests HTTP tournent sur SQLite en mémoire : refus avec une recette soumise, réouverture
interdite sans `closing.reopen` puis reclôture et `409` sur une journée déjà close, refus d'une
journée future, blocage de la création, de la modification et de la soumission d'une recette.
Hors de cette liste, `LodgingNightAuditTests` vérifie que la date métier suit les clôtures et
`RbacPolicyMatrixTests` la politique de la route de liste. **Non couverts** : la lecture par date
et unité, les clôtures concurrentes sur PostgreSQL, l'écran.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et un scénario e2e
recettes, night audit, clôture, réouverture ; décider si la clôture doit exiger un night audit
passé et étendre le verrou aux autres modules datés.
