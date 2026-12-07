# Groupes & MICE (module 10.6)

## Objectif

Vendre les **salles de réception** au créneau : événement, **devis** chiffré, **déroulé
opérationnel (BEO)** et facture produite par le module Facturation. Tenir des **blocs de
chambres** pour les groupes (allotements) et y loger les participants par **rooming list**, en
passant par le PMS. Une salle n'est pas une chambre : elle n'entre ni dans la disponibilité ni dans
le taux d'occupation. Le module ne fait ni contrat de groupe, ni tarif de groupe, ni capacité par
disposition de salle.

Écran : onglet `MiceTabItem` (« Groupes & MICE »), vue `Views/MiceView.xaml` ; la partie
allotements et rooming lists est dans `Views/MiceView.Allotments.cs`.

## Ce qui est livré

| Fonction | Route (`/api/v1/mice/...`) | Permission |
|---|---|---|
| Salles : liste, avec le nombre d'événements à venir | `GET spaces?hotelUnitCode=&includeInactive=` | `mice.read` |
| Salles : création, modification | `POST` / `PUT spaces/{hotelUnitCode}/{code}` | `mice.write` |
| Salles : activation, désactivation | `POST spaces/{hotelUnitCode}/{code}/activate`, `.../deactivate` | `mice.write` |
| Événements : liste, détail | `GET events?hotelUnitCode=&from=&to=&functionSpaceCode=&includeCancelled=`, `GET events/{id}` | `mice.read` |
| Événement : création (brouillon), modification des détails | `POST events`, `PUT events/{id}` | `mice.write` |
| Événement : déplacement (salle, date, horaires) | `POST events/{id}/reschedule` | `mice.write` |
| Événement : confirmation, annulation | `POST events/{id}/confirm`, `.../cancel` | `mice.write` |
| Devis (lignes) et BEO (déroulé) | `PUT events/{id}/lines`, `PUT events/{id}/schedule` | `mice.write` |
| Facturation de l'événement | `POST events/{id}/invoice` | `mice.write` **et** `invoices.write` |
| Allotements : liste | `GET allotments?hotelUnitCode=&from=&to=&includeClosed=` | `mice.read` |
| Allotement : création, modification | `POST allotments`, `PUT allotments/{id}` | `mice.write` **et** `lodging.write` |
| Allotement : confirmation, libération, annulation | `POST allotments/{id}/confirm`, `release`, `cancel` | `mice.write` **et** `lodging.write` |
| Rooming list : lecture, envoi (crée les réservations) | `GET` / `PUT allotments/{id}/rooming-list` | `mice.read` / `mice.write` **et** `lodging.write` |

Rôles du jeu de sécurité (`SecuritySeeder`) : `mice.read` va à `direction`,
`exploitation.control`, `unit.manager` et `reader` ; `mice.write` à `exploitation.control` et
`unit.manager`, qui détiennent aussi `invoices.write` et `lodging.write`. `system.administrator`
reçoit tout. La double exigence empêche `mice.write` de servir de détour vers la facturation ou
l'inventaire chambres.

L'écran couvre salles, événements (création, confirmation, annulation, devis, BEO, facturation),
allotements (création, confirmation, libération, annulation) et rooming lists. Il ne permet ni de
modifier les détails d'un événement, ni de le déplacer, ni de modifier un allotement.

## Données et cycle de vie

Les tables sont **physiquement dans le schéma `lodging`** : `function_spaces`, `event_bookings`,
`event_booking_lines`, `event_schedule_items` (migration `WaveMiceEvents`) et `room_allotments`
(migration `RoomAllotments`, qui ajoute aussi `allotment_id` et `guest_name` à
`lodging.reservations`). Références uniques par unité (salle, événement, allotement).

Un événement porte une date, une heure de début (heure murale de l'hôtel, pas UTC), une durée de
15 minutes à 7 jours, un montage et un démontage de 0 à 24 h. La **fenêtre d'occupation**
(`occupied_from`, `occupied_to`) en est dérivée et stockée : c'est elle que compare le garde.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST events (tient déjà la salle)
    Draft --> Confirmed : confirm
    Draft --> Cancelled : cancel, motif
    Confirmed --> Cancelled : cancel, motif (refusé si facturé)
    Confirmed --> Confirmed : invoice (facture brouillon, devis gelé)
```

Un allotement tient N chambres d'un **type**, de l'arrivée au départ (exclu), jusqu'à une date de
release facultative, antérieure ou égale à l'arrivée.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST allotments (tient déjà les chambres)
    Draft --> Confirmed : confirm
    Draft --> Released : release (rend le solde)
    Confirmed --> Released : release
    Draft --> Cancelled : cancel, motif
    Confirmed --> Cancelled : cancel, motif
    Released --> Cancelled : cancel, motif
```

Le solde tenu est soustrait à la recherche de disponibilité **et** au garde de création de
réservation par un calcul unique du PMS (`LodgingService.GetAllotmentHoldsAsync`, voir
`docs/modules/pms-hebergement.md`, § 2). Une rooming list prend, pour chaque ligne, la première
chambre libre du type sur la période, puis crée la réservation par
`ILodgingService.CreateReservationAsync` ; les lignes refusées sont rendues avec leur motif.

## Règles

| Règle | Où |
|---|---|
| Une salle, un événement à la fois, sur la fenêtre montage + événement + démontage ; bornes strictes ; brouillon et confirmé bloquent | `MiceService.Overlaps`, `EventBooking.ApplySlot` |
| Contrôle de chevauchement et écriture dans une transaction `Serializable` ; conflit → 409 | `MiceService.CreateEventAsync`, `RescheduleEventAsync` |
| Effectif ≤ capacité de la salle ; salle désactivée refusée pour un nouvel événement | `CreateEventAsync`, `UpdateEventAsync`, `RescheduleEventAsync` |
| Client existant et actif, unité existante | `MiceService.ValidateCustomerAsync`, `ResolveUnitAsync` |
| Devis : TVA 0, 9 ou 19 % (règle de la facturation), quantité > 0, prix ≥ 0, arrondi au centime | `EventBookingLine`, `InvoiceLine.RequireAllowedVatRate` |
| Facture : événement confirmé, au moins une ligne, une seule fois ; brouillon créé par la facturation | `MiceService.InvoiceEventAsync`, `EventBooking.AttachInvoice` |
| Devis gelé après facturation ; BEO toujours modifiable ; événement annulé non modifiable | `EventBooking.ReplaceLines`, `ReplaceSchedule`, `RequireOpen` |
| Bloc ≤ chambres actives du type (à la création) ; jamais réduit sous la nuit la plus chargée | `CreateAllotmentAsync`, `UpdateAllotmentAsync`, `GetPeakPickupAsync` |
| Solde par bloc et par nuit, jamais compensé entre blocs ; rendu après la date de release | `LodgingService.GetAllotmentHoldsAsync`, `RoomAllotment.IsHoldingOn` |
| Vente sur bloc : chambre physique libre, séjour dans les dates du bloc, solde disponible | `LodgingService.EnsureBlockHasRoomAsync` |
| Libérer rend le solde, pas les nuitées vendues ; annuler exige zéro réservation rattachée | `RoomAllotment.Release`, `MiceService.CancelAllotmentAsync` |
| Audit à chaque écriture, dans la même sauvegarde que le changement : `mice.function_space.*`, `mice.event.*`, `mice.allotment.*` | `MiceService.WriteAuditAsync` |

## Limites connues

1. **Corrigé le 2026-12-07** : chaque écriture laisse sa ligne au journal - salles
   (`lodging.function_spaces` : création, modification, activation), événements
   (`lodging.event_bookings` : création, modification, déplacement, confirmation, annulation, devis,
   BEO, facturation) et allotements (`lodging.room_allotments` : création, modification,
   confirmation, libération, annulation). Une rooming list crée ses séjours par le PMS, qui trace
   chacun (`lodging.reservation.created`). Une écriture refusée ne laisse aucune ligne.
2. **Une seule capacité par salle**, pas par disposition (simplification écrite dans
   `EventSetupStyle`).
3. **Événement facturé définitivement non annulable** : le message invite à annuler la facture
   d'abord, mais rien ne détache la facture de l'événement (`InvoiceId` n'est jamais effacé).
4. **Facturation non atomique** : la facture est enregistrée par la facturation, puis l'événement
   à part, sans transaction ni claim ; deux appels simultanés peuvent créer deux factures.
5. **Un bloc ne vérifie pas la disponibilité** : seule la création compare au nombre de chambres
   actives du type ; un bloc peut être posé ou agrandi sur des nuits déjà vendues.
6. **Un bloc ne s'annule plus dès qu'une réservation y a été rattachée**, même annulée : le
   contrôle compte toutes les réservations portant `allotment_id` et aucune route ne les détache.
   Seule la libération reste possible.
7. **Pas de tarif de groupe** : chaque chambre est tarifée comme une vente individuelle du client
   porteur (convention ou plan par défaut, voir `docs/modules/tarifs-conventions.md`).
8. **Rooming list non atomique** : chaque ligne crée sa réservation ; un envoi peut réussir en
   partie.
9. **Pas de clés étrangères** de `event_bookings` et `room_allotments` vers unité, client, salle,
   type de chambre ou facture : l'intégrité ne tient qu'aux contrôles du service.
10. **Erreurs de base mal classées** : `CreateEventAsync` et `RescheduleEventAsync` rendent toute
    `DbUpdateException` comme « espace déjà occupé », et un échec de sérialisation levé au
    `COMMIT` sous PostgreSQL n'est pas rattrapé.
11. **Date du jour** : l'état « tient encore » d'un bloc est calculé sur la date locale du serveur
    à l'affichage, sur la date UTC dans le PMS.
12. **Périmètre par unité partiel** : `UnitScopeEndpointFilter` ne filtre pas les routes par
    identifiant (`events/{id}`, `allotments/{id}`) ni les listes sans unité.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Mice` |
| Application | `src/RaqmiSystem.Application/Mice`, `src/RaqmiSystem.Infrastructure/Mice` |
| API | `src/RaqmiSystem.Api/Endpoints/MiceEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831142752_WaveMiceEvents.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831224551_RoomAllotments.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/MiceView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/MiceServiceTests.cs`, `tests/RaqmiSystem.Tests/MiceEndpointTests.cs`, `tests/RaqmiSystem.Tests/RoomAllotmentTests.cs` |

Les tests tournent sur SQLite : chevauchements (montage, démontage, créneaux contigus), capacité,
référence, salle désactivée, devis, BEO, facturation et gel du devis ; par l'API, profil en
lecture, double exigence `invoices.write`, double vente refusée ; pour les allotements, égalité
entre recherche et création, consommation, release, libération, annulation refusée, rooming list ;
pour l'audit, une ligne par écriture de salle, d'événement et de bloc, aucune sur un refus.
Ni les routes d'allotement par l'API, ni la concurrence sous PostgreSQL ne sont testées.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), traiter les limites 3 à 6, ajouter
les tests d'endpoint des allotements et la preuve PostgreSQL en CI.
