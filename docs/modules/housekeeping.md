# Housekeeping & chambres (module 10.2)

## Objectif

Tenir l'**état ménage** de chaque chambre (propre, sale, contrôlée, hors service), produire la
**feuille du jour** à partir des réservations, la répartir entre les agents, faire **contrôler**
les chambres par un superviseur et porter les consommations du **minibar** sur le folio du séjour.
Le module possède l'axe propreté ; l'occupation est lue dans les réservations du PMS, jamais
copiée. Il ne gère ni la lingerie, ni les objets trouvés, ni la maintenance technique.

Écran : onglet `HousekeepingTabItem` (« Housekeeping & chambres »), vue
`Views/HousekeepingView.xaml`, en trois onglets : tableau des chambres, planning des équipes,
minibar.

## Ce qui est livré

| Fonction | Route (`/api/v1/housekeeping/...`) | Permission |
|---|---|---|
| Tableau des chambres à une date (état, occupation, tâche) | `GET board?hotelUnitCode=&date=` | `housekeeping.read` |
| Feuille du jour et charge par agent | `GET day-sheet?hotelUnitCode=&date=` | `housekeeping.read` |
| Déclaration manuelle de l'état d'une chambre | `POST rooms/{roomId}/condition` | `housekeeping.write` ; l'état `Inspected` exige aussi `housekeeping.inspect` |
| Tâches : liste filtrée, détail | `GET tasks?from=&to=&hotelUnitCode=&status=&assignedTo=`, `GET tasks/{id}` | `housekeeping.read` |
| Création manuelle d'une tâche | `POST tasks` | `housekeeping.write` |
| Génération de la feuille du jour | `POST tasks/generate` | `housekeeping.write` |
| Affecter, démarrer, terminer, annuler | `POST tasks/{id}/assign`, `start`, `complete`, `cancel` | `housekeeping.write` |
| Contrôle : accepter ou refuser | `POST tasks/{id}/inspect` | `housekeeping.inspect` |
| Carte minibar : liste | `GET minibar/items?hotelUnitCode=&includeInactive=` | `housekeeping.read` |
| Carte minibar : création, modification, activation | `POST minibar/items`, `PUT minibar/items/{id}`, `POST .../activate`, `.../deactivate` | `housekeeping.write` |
| Consommations : liste | `GET minibar/consumptions?from=&to=&hotelUnitCode=&reservationId=` | `housekeeping.read` |
| Consommation enregistrée et portée au folio | `POST minibar/consumptions` | `housekeeping.write` |

Rôles du jeu de sécurité (`SecuritySeeder`) : `housekeeping.read` va à `direction`,
`exploitation.control`, `unit.manager`, `cashier`, `reception` et `reader` ;
`housekeeping.write` à `exploitation.control`, `unit.manager` et `cashier` (pour porter le
minibar au folio au départ) ; `housekeeping.inspect` à `exploitation.control` et `unit.manager`
seulement. `system.administrator` reçoit tout.

L'écran n'utilise ni la création manuelle d'une tâche (nettoyage de fond) ni la liste des tâches
sur une période : ces deux routes ne servent qu'à l'API.

## Données et cycle de vie

Schéma `housekeeping` (migration `WaveHousekeeping`) :

- `room_conditions` : au plus une ligne par chambre (`ux_room_conditions_room_id`), créée à la
  première déclaration ; une chambre sans ligne est lue **Propre** par présomption, et le tableau
  le signale (`RoomBoardRow.ConditionRecorded`) ;
- `housekeeping_tasks` : une tâche par chambre, date et type (`ux_housekeeping_tasks_room_date_type`),
  type `Departure`, `Stayover`, `Vacant` ou `DeepClean`, numéro de chambre figé à la planification ;
- `minibar_items` : carte par unité, code unique dans l'unité ;
- `minibar_consumptions` : code, libellé et prix **figés** au moment de la saisie, total stocké.

```mermaid
stateDiagram-v2
    [*] --> Pending : generate ou POST tasks
    Pending --> InProgress : start (agent affecté)
    InProgress --> Cleaned : complete (chambre Propre)
    Cleaned --> Inspected : inspect accepté (chambre Contrôlée)
    Cleaned --> Rejected : inspect refusé, motif (chambre Sale)
    Rejected --> InProgress : start (nouveau passage)
    Pending --> Cancelled : cancel, motif
    InProgress --> Cancelled : cancel, motif
    Cleaned --> Cancelled : cancel, motif
    Rejected --> Cancelled : cancel, motif
    Inspected --> [*]
    Cancelled --> [*]
```

L'affectation ne change pas l'état ; elle reste possible tant que la tâche n'est pas close.

**Génération de la feuille** (`GenerateDayTasksAsync`), pour chaque chambre active de l'unité :
hors service → ignorée ; un séjour se termine ce jour → `Departure` ; un client arrivé (`CheckedIn`)
occupe la nuit → `Stayover` ; chambre libre déclarée sale → `Vacant` ; sinon rien. Relancer ne
double rien : la clé est (chambre, type), tâches annulées comprises.

**Lien avec le PMS.** Le PMS écrit lui-même l'état ménage lors de ses événements de séjour et
d'inventaire, par `LodgingService.ApplyRoomConditionAsync` : la liste des événements et leur effet
est dans `docs/modules/pms-hebergement.md`, § 4.7. En retour, il lit cet état pour l'afficher : une
chambre est « prête » à l'arrivée si elle est propre ou contrôlée, et le night audit signale une
chambre occupée déclarée hors service. L'état ménage n'empêche aucune vente ni aucune arrivée.

## Règles

| Règle | Où |
|---|---|
| Une tâche ne démarre qu'affectée, depuis `Pending` ou `Rejected` | `HousekeepingTask.Start` |
| Seule une tâche `Cleaned` se contrôle ; un refus exige un motif | `HousekeepingTask.Inspect`, `ck_housekeeping_tasks_rejection_reason` |
| Annulation : motif obligatoire, refusée sur une tâche close | `HousekeepingTask.Cancel`, `ck_housekeeping_tasks_cancel_reason` |
| Transition refusée par l'entité → 409 | `HousekeepingService.MutateTaskAsync` |
| Durée = minutes entre le dernier démarrage et la fin, jamais négative | `HousekeepingTask.MarkCleaned` |
| La tâche et l'état de la chambre changent dans le même enregistrement | `HousekeepingService.MutateTaskAsync` |
| Hors service : motif obligatoire ; tout autre état efface motif et date de retour | `RoomCondition.Apply`, `ck_room_conditions_out_of_order_reason` |
| Tableau, feuille, génération : unité existante et active ; séjours annulés ou no-show ignorés | `HousekeepingService.RequireActiveHotelUnitAsync`, `GetRoomBoardAsync` |
| Minibar : prix strictement positif, deux décimales ; quantité > 0 | `MinibarItem`, `MinibarConsumption`, `ck_minibar_*` |
| Consommation : séjour `CheckedIn`, article actif de la même unité ; ligne de folio `Extra` et consommation validées ensemble | `HousekeepingService.RecordMinibarConsumptionAsync`, `ILodgingService.AddFolioChargeAsync` |
| Audit `housekeeping.task.*`, `housekeeping.room_condition.set`, `housekeeping.minibar_*` | `HousekeepingService.WriteAuditAsync` |

## Limites connues

1. **Lingerie et objets trouvés** : absents, bien qu'annoncés par `docs/modules-catalog.md`
   (ligne 10.2).
2. **« Hors service » n'est ici qu'un affichage** : déclaré depuis cet écran, il ne retire pas la
   chambre de la vente. Seul un blocage du PMS le fait (`LodgingService.Housekeeping.cs`).
3. **Corrigé le 2026-12-07** : déclarer l'état `Inspected` par `POST rooms/{roomId}/condition`
   exige `housekeeping.inspect` en plus de `housekeeping.write` (403 sinon,
   `HousekeepingEndpointTests`) ; le contrôle ne se contourne plus par l'API.
4. **Pas de garde de concurrence sur les tâches** : le commentaire de `MutateTaskAsync` annonce
   une garde optimiste sur `UpdatedAt`, mais aucun jeton n'est configuré ; deux décisions
   simultanées sur une même tâche, la dernière écrite l'emporte.
5. **Conflits d'unicité rendus en 500** : l'audit est écrit avant le `try` qui attend la
   violation d'unicité, et son enregistrement envoie déjà la ligne ; deux générations ou deux
   premières déclarations simultanées sortent en erreur serveur au lieu de 409.
6. **Agent = nom libre**, ni compte utilisateur ni collaborateur RH.
7. **Génération manuelle seulement** ; une réservation sans chambre affectée n'apparaît ni au
   tableau ni à la feuille.
8. **`GET tasks` sans bornes rend tout l'historique** : `MaxTaskWindowDays` (92 jours) est déclaré
   mais jamais appliqué.
9. **Date de consommation par défaut = date UTC du serveur**, pas la date métier de l'hôtel,
   contrairement à ce qu'annonce `RecordMinibarConsumptionRequest`.
10. **Aucune correction de consommation** dans ce module : elle passe par le folio du PMS.
11. **Périmètre par unité partiel** : `UnitScopeEndpointFilter` ne filtre pas les routes par
    identifiant (`tasks/{id}`, `rooms/{roomId}`, `minibar/items/{id}`) ni les listes sans unité.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Housekeeping` |
| Application | `src/RaqmiSystem.Application/Housekeeping`, `src/RaqmiSystem.Infrastructure/Housekeeping` |
| API | `src/RaqmiSystem.Api/Endpoints/HousekeepingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831092255_WaveHousekeeping.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/HousekeepingView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/HousekeepingTests.cs`, `tests/RaqmiSystem.Tests/HousekeepingEndpointTests.cs` |

`HousekeepingTests` couvre le cycle de vie des tâches, l'état des chambres et le minibar en
mémoire. `HousekeepingEndpointTests` passe par l'API sur SQLite : génération depuis les
réservations et relance sans doublon, chambres hors service écartées, cycle qui pilote l'état de
la chambre, consommation portée au folio au prix figé, permission d'inspection, y compris pour la
déclaration directe `Inspected`. Ni la concurrence, ni PostgreSQL ne sont testés.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), corriger les limites 4, 5, 8 et 9, ajouter la
preuve PostgreSQL en CI.
