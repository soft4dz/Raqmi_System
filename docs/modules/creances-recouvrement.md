# Créances & recouvrement (module 9)

## Objectif

Donner la **balance âgée** des factures clients émises et non réglées, **consigner les relances**
qu'un agent a déjà faites (téléphone, courriel, courrier, visite), et résumer le **risque d'un
client** : encours, plus ancienne facture, historique des relances. Le module ne crée aucune
donnée financière : balance et risque sont recalculés à chaque appel depuis `finance.invoices`. Il
n'envoie rien, ni courriel, ni SMS, ni courrier.

Écran : onglet `ReceivablesTabItem` (« Créances & recouvrement »), vue `Views/ReceivablesView.xaml`
(volets « Balance âgée », « Relances », « Risque client »).

## Ce qui est livré

| Fonction | Route (`/api/v1/receivables/...`) | Permission |
|---|---|---|
| Balance âgée à une date (`asOfDate`, aujourd'hui par défaut ; `customerCode`) | `GET aging` | `finance.receivable.read` |
| Liste des relances (`customerCode`, `invoiceNumber`, `from`, `to`, `level`) | `GET reminders` | `finance.receivable.read` |
| Détail d'une relance | `GET reminders/{id}` | `finance.receivable.read` |
| Consignation d'une relance déjà effectuée | `POST reminders` | `finance.receivable.remind` |
| Risque d'un client | `GET customers/{code}/risk` | `finance.receivable.read` |

Chaque clé cible a une clé historique équivalente (`PermissionRegistry`, correspondance 1:1) :
`receivables.read` et `receivables.write`. Rôles du jeu de sécurité (`SecuritySeeder`) :
`direction`, `exploitation.control` et `reader` reçoivent la lecture ; seul `exploitation.control`
consigne des relances ; `system.administrator` reçoit tout. `unit.manager`, `cashier` et
`reception` n'ont pas accès à l'écran.

La balance âgée alimente aussi la file d'accueil « Créances à plus de 90 jours »
(`HomeWorkQueueCatalog`) et le rapport de balance âgée (`ReportingService.BuildAgedBalanceAsync`).

## Données et cycle de vie

- **Pas de table de créances.** Une créance est une facture au statut `Issued` ; son montant dû
  est son total TTC (`TotalInclVat`).
- `finance.reminders`, seule table propre au module : client (clé étrangère vers
  `finance.customers`), numéro de facture, niveau (`First`, `Second`, `FormalNotice`), canal
  (`Phone`, `Email`, `Letter`, `InPerson`), date de l'action (`sent_at`), notes. Le numéro de
  facture n'est pas une clé étrangère : `invoices.number` est vide tant que la facture est en
  brouillon (`ReminderConfiguration`). Une relance ne se modifie ni ne se supprime.
- Tranches d'âge : non échu (0 jour ou moins), 1 à 30, 31 à 60, 61 à 90, plus de 90 jours,
  comptées depuis la **date de facture**.

Le cycle de vie qui compte est celui de la facture, tenu par la facturation :

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Issued : émission
    Issued --> Paid : règlement
    Issued --> Cancelled : annulation
    Draft --> Cancelled : annulation
    note right of Issued : seule une facture Issued est une créance et peut être relancée
```

## Règles

| Règle | Où |
|---|---|
| Seules les factures `Issued` comptent ; brouillon, payée et annulée sont exclues | `ReceivablesService.GetAgingBalanceAsync`, `GetCustomerRiskAsync` |
| Balance à date : factures datées au plus tard ce jour ; le risque compte aussi les factures datées dans le futur | `ReceivablesService.GetAgingBalanceAsync`, `GetCustomerRiskAsync` |
| Âge = date d'arrêté − date de facture ; tranches ≤ 0, ≤ 30, ≤ 60, ≤ 90, > 90 | `AgingCalculator.AgeInDays`, `ClassifyAge` |
| Chaque réponse dit ce qui est compté et sur quelle base d'âge | `ReceivablesService` (`ScopeDescription`, `AgingBasisDescription`) |
| Relance : la facture doit exister et être `Issued` ; le client est lu sur la facture | `ReceivablesService.CreateReminderAsync` |
| Date de relance ni future, ni antérieure à la date de facture | `ReceivablesService.CreateReminderAsync` |
| Un même niveau une seule fois par facture : 409, garanti en base | `CreateReminderAsync` ; index `ux_reminders_invoice_number_level` |
| Niveau et canal définis ; numéro de facture en majuscules, 30 caractères au plus | constructeur `Reminder` ; `ck_reminders_level`, `ck_reminders_channel` |
| Risque : encours, tranches, plus ancienne facture, nombre de relances, dernière relance, niveau le plus haut | `ReceivablesService.GetCustomerRiskAsync` |
| Confirmation explicite avant de consigner une mise en demeure | `ReceivablesView.xaml.cs` (`ConfirmFormalNotice`) |
| Audit de chaque relance (`finance.receivable.reminder_recorded`) | `ReceivablesService.WriteAuditAsync` |

## Limites connues

1. **Âge compté depuis la date de facture** : la facture ne porte ni échéance ni conditions de
   paiement en donnée (le PDF n'imprime qu'une mention générique), et le client n'a pas de
   plafond de crédit. « Non échu » veut seulement dire « daté du jour d'arrêté ou plus tard ».
2. **Pas de règlement partiel** : une facture est due en entier ou réglée en entier. Pas d'avoir
   non plus (P1-1 de `docs/reorganisation/12-etat-des-lieux-decembre-2026.md`).
3. **Une balance à une date passée n'est pas un instantané** : elle filtre sur le statut actuel.
   Une facture émise avant cette date et réglée depuis n'y figure plus.
4. **Pas de filtre d'unité** : `GET aging` et le risque couvrent toutes les unités, et le filtre de
   périmètre ne s'applique pas faute de `hotelUnitCode` (`docs/security.md`). Un utilisateur
   restreint à une unité voit les créances de toutes.
5. **L'ordre des niveaux n'est pas imposé** : une mise en demeure peut être consignée sans
   première relance. Une relance consignée par erreur ne peut être ni corrigée ni retirée.
6. **Aucun envoi, aucune relance automatique**, aucune lettre générée : le module trace, il
   n'agit pas.
7. Annuler en trésorerie l'encaissement d'une facture réglée **ne la remet pas en créance**
   (voir `docs/modules/tresorerie.md`).
8. « Aujourd'hui » est la date UTC (date d'arrêté par défaut, contrôle de date future, risque) :
   décalage d'un jour possible autour de minuit, heure d'Alger (P1-12).
9. **Aucun test d'endpoint dédié** à `/receivables` : seul `RbacPolicyMatrixTests` appelle
   `GET aging`, pour l'autorisation. Les refus de date et les filtres de la liste ne sont pas
   testés. La balance charge toutes les factures ouvertes en mémoire, sans pagination.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Receivables` |
| Application | `src/RaqmiSystem.Application/Receivables`, `src/RaqmiSystem.Infrastructure/Receivables` |
| API | `src/RaqmiSystem.Api/Endpoints/ReceivablesEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260830192522_WaveAccounting.cs` (table `finance.reminders`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/ReceivablesView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/ReceivablesAgingTests.cs`, `tests/RaqmiSystem.Tests/ReceivablesServiceTests.cs` |

`ReceivablesAgingTests` couvre les bornes exactes des tranches, l'âge négatif d'une facture
future, la normalisation et la validation d'une relance, et l'ordre des niveaux.
`ReceivablesServiceTests` (service sur SQLite en mémoire) couvre la répartition en tranches,
l'exclusion des factures non émises ou postérieures à la date, le niveau en double refusé, la
facture inexistante ou non émise refusée et l'agrégation du risque client.

Reste à faire pour **Production Ready** : jouer le protocole de smoke test
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI, des tests
d'endpoint et un scénario e2e (facture émise, balance, relance, règlement, sortie de la balance),
puis introduire échéance et conditions de paiement et filtrer la balance par unité.
