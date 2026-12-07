# Facturation et fichier clients (modules 8 et 9.2)

## Objectif

Tenir le **fichier clients** avec l'identification fiscale algérienne (NIF, RC, AI, NIS) et
produire les **factures de vente** : brouillon modifiable, **émission** qui alloue le numéro légal
et fige l'identité du client et de l'émetteur, règlement, annulation motivée **d'un brouillon**, et
**facture d'avoir** (totale ou partielle) pour corriger une facture émise — en pratique algérienne,
une facture émise ne se supprime ni ne s'annule. L'émission alimente le registre TVA ventes du
module Fiscalité (ligne `Vente`), l'avoir y écrit une ligne `Avoir` retranchée de la TVA collectée ;
pour les articles suivis en stock, l'émission sort la marchandise. Le module ne calcule **pas le
droit de timbre**.

Écrans : onglet `CustomersTabItem` (« Clients »), vue `Views/CustomersView.xaml` ; onglet
`InvoicesTabItem` (« Facturation »), vue `Views/InvoicesView.xaml`. Même domaine `Billing`, même
fichier d'endpoints. Le PMS (facturation du folio), le MICE, le CRM, les documents et les rapports
passent par `IBillingService`, jamais par les tables.

## Ce qui est livré

### Écran Clients (9.2)

| Fonction | Route (`/api/v1/billing/...`) | Permission |
|---|---|---|
| Liste, recherche sur le code ou le nom, inactifs en option | `GET customers?search=&includeInactive=` | `crm.customer.read` |
| Fiche d'un client | `GET customers/{code}` | `crm.customer.read` |
| Création | `POST customers` | `crm.customer.manage` |
| Modification | `PUT customers/{code}` | `crm.customer.manage` |
| Activation, désactivation | `POST customers/{code}/activate`, `.../deactivate` | `crm.customer.manage` |

Clés historiques équivalentes (alias 1:1, `PermissionRegistry`) : `customers.read`,
`customers.write`. Rôles du jeu de sécurité : `customers.read` va à `direction`,
`exploitation.control`, `unit.manager`, `reception` et `reader` ; `customers.write` à
`exploitation.control`, `unit.manager` et `reception`. `system.administrator` détient tout.

### Écran Facturation (8)

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Liste filtrée : période sur la date de facture, client, unité, statut | `GET billing/invoices?from=&to=&customerCode=&hotelUnitCode=&status=` | `billing.invoice.read` |
| Détail | `GET billing/invoices/{id}` | `billing.invoice.read` |
| Brouillon : lignes libres ou d'articles | `POST billing/invoices` | `billing.invoice.manage` |
| Remplacement des lignes d'un brouillon | `PUT billing/invoices/{id}/lines` | `billing.invoice.manage` |
| Émission ; magasin de sortie facultatif | `POST billing/invoices/{id}/issue` | `billing.invoice.issue`, plus `inventory.movement.record` si un magasin est indiqué |
| Règlement ; mode de paiement facultatif | `POST billing/invoices/{id}/pay` | `billing.invoice.manage`, plus `finance.receipt.manage` si un mode est indiqué |
| Annulation motivée d'un **brouillon** (une facture émise est refusée, `400`) | `POST billing/invoices/{id}/cancel` | `billing.invoice.manage` |
| **Facture d'avoir** totale (sans `lines`) ou partielle (`lines` : numéro de ligne de la facture et quantité) ; motif obligatoire | `POST billing/invoices/{id}/credit-notes` | `billing.invoice.issue` |
| Avoirs émis contre une facture | `GET billing/invoices/{id}/credit-notes` | `billing.invoice.read` |
| Détail d'un avoir | `GET billing/credit-notes/{id}` | `billing.invoice.read` |
| Catalogue d'articles pour la saisie | `GET catalog/articles` | `billing.invoice.read` |
| PDF d'une facture émise (module Documents) | `GET documents/invoices/{id}` | `billing.invoice.read` |
| PDF d'une facture d'avoir (« FACTURE D'AVOIR », référence à la facture corrigée, motif) | `GET documents/credit-notes/{id}` | `billing.invoice.read` |

Clés historiques équivalentes : `invoices.read`, `invoices.write`, `invoices.issue`. Rôles :
`invoices.read` va à `direction`, `exploitation.control`, `unit.manager`, `reception` et `reader` ;
`invoices.write` à `exploitation.control` et `unit.manager` ; **`invoices.issue` au seul
`exploitation.control`** (plus `system.administrator`). `cashier` et `hr.manager` n'ont aucun
accès à ces deux écrans.

## Données et cycle de vie

- **`Customer`** (`finance.customers`) : code unique en majuscules, nom, type (`Company`,
  `Individual`, `PublicEntity`), NIF, RC, AI, NIS, coordonnées, actif. Jamais supprimé : désactivé.
  Le profil CRM (`Crm.GuestProfile`) l'étend 1-1 sur le code.
- **`Invoice`** (`finance.invoices`) et **`InvoiceLine`** (`finance.invoice_lines`) : client,
  unité, date de facture (libre, antidatable), totaux HT, TVA et TTC stockés, numéro (nul en
  brouillon), instantanés du client et de l'émetteur, traces de règlement et d'annulation, lien
  vers l'encaissement de trésorerie, **cumul TTC des avoirs** (`credited_total_incl_vat`) ; le
  reste dû (`AmountDue`) est le TTC moins ce cumul.
- **`CreditNote`** (`finance.credit_notes`) et **`CreditNoteLine`** (`finance.credit_note_lines`) :
  facture d'avoir, émise dès sa création (pas de brouillon), numéro `AV-{année}-{séquence:D6}`
  (séquence propre, année d'émission), facture corrigée (identifiant, numéro, date), motif,
  instantanés client et émetteur **recopiés de la facture corrigée**, totaux positifs ; chaque
  ligne désigne la ligne de facture créditée (identifiant et numéro) et en recopie désignation,
  prix unitaire, taux et code article. Entité distincte de `Invoice` à dessein : les lecteurs des
  factures (créances, tableaux de bord, CRM, SIFEC, rapports) n'y voient pas un avoir comme une
  vente.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST invoices
    Draft --> Draft : PUT lines
    Draft --> Issued : issue, numéro FAC-AAAA-NNNNNN
    Draft --> Cancelled : cancel avec motif
    Issued --> Paid : pay
    Issued --> Issued : avoir partiel (reste dû diminué)
    Issued --> Credited : avoir qui solde la facture
    Paid --> Paid : avoir (total ou partiel)
```

Ce que fait l'**émission**, dans l'ordre : contrôles préalables (client présent, articles encore au
catalogue, magasin fourni si des lignes sortent du stock, identité de l'établissement complète),
instantanés, numéro, puis, **dans une seule transaction** (`Serializable` s'il y a une sortie de
stock) : la facture, la sortie de stock, la ligne `Vente` au registre TVA (date = jour d'émission,
base et TVA de la facture) et l'entrée d'audit. Voir la limite 3.

Le **règlement** sans mode de paiement passe la facture à `Paid` sans rien écrire en trésorerie et
le dit dans la réponse. Avec un mode, il crée et confirme un encaissement du montant TTC dans la
même transaction. Annuler ensuite cet encaissement en trésorerie **rouvre la facture** : `Issued`,
détachée, de nouveau réglable (trace `finance.invoice.reopened`) — ou `Credited` si un avoir l'a
entièrement corrigée entre-temps. Avec un mode de paiement, l'encaissement porte le **reste dû**
(TTC moins les avoirs déjà émis). L'**annulation** ne vaut que pour un brouillon : elle change le
statut et trace motif et auteur.

Ce que fait la **facture d'avoir**, dans **une seule transaction `Serializable`** : contrôle que la
facture est émise (`Issued`, `Paid`, ou annulée après émission sous l'ancienne règle — avoir de
régularisation), calcul des lignes, numéro `AV-`, cumul crédité et statut de la facture
(`Credited` quand une facture `Issued` est soldée ; une facture `Paid` reste `Paid`), ligne
`Avoir` au registre TVA ventes (date = jour d'émission de l'avoir, rattachée à la facture
d'origine, pièce = numéro de l'avoir, base et TVA de l'avoir) et audit
`finance.credit_note.issued`. Si le registre refuse la ligne, rien n'est écrit
(`CreditNoteServiceTests`). Montants : une part de ligne vaut quantité × prix unitaire arrondi au
centime, TVA = HT × taux arrondie, bornés au reste à créditer ; la part qui **solde** une ligne
prend exactement le reste (HT et TVA), si bien que le cumul des avoirs retombe au centime sur la
facture, y compris quand la TVA de la ligne avait été figée.

## Règles

| Règle | Où |
|---|---|
| Code client : majuscules, 40 caractères, unique (clé principale des factures) | `Customer.NormalizeCode` ; `InvoiceConfiguration` |
| NIF : exactement 15 chiffres s'il est saisi ; contrainte `ck_customers_nif_length` | `Customer.NormalizeNif` ; `CustomerConfiguration` |
| Particulier : l'écran masque NIF, RC, AI, NIS et ne les envoie pas | `CustomersView.xaml.cs` |
| Brouillon : au moins une ligne ; client et unité existants et actifs | `BillingService.CreateInvoiceAsync` |
| Ligne : quantité > 0 (3 décimales), prix ≥ 0 (2 décimales), TVA 0, 9 ou 19 % | `InvoiceLine` |
| TVA de ligne = HT × taux arrondi au centime ; TVA figée (ligne issue d'un TTC) tolérée à 1 centime | `InvoiceLine.ComputeVatAmount`, `RequirePinnedVatAmount` |
| Ligne d'article : désignation, prix et taux repris du catalogue s'ils sont omis, puis figés ; article inconnu ou inactif refusé | `BillingService.BuildLinesAsync` |
| Seul un brouillon se modifie | `Invoice.ReplaceLines` |
| Émission refusée sans paramètres globaux, ou sans NIF, RC, AI ou adresse de l'établissement | `BillingService.DescribeMissingIssuerIdentity` ; `Invoice.Issue` |
| Numéro `FAC-{année}-{séquence:D6}` ; année d'**émission** (UTC), séquence = max + 1 | `Invoice.FormatNumber`, `BillingService.NextIssueSequenceAsync` |
| Collision de numéro : index `ux_invoices_number` et `ux_invoices_issued_year_sequence` ; une reprise sans stock, sinon `409` | `BillingService.IssueInvoiceAsync`, `IssueWithStockOutflowAsync` |
| Identité du client et de l'émetteur figée à l'émission ; une facture émise s'affiche avec l'instantané | `Invoice.CaptureCustomerSnapshot`, `CaptureIssuerSnapshot` ; `BillingService.Map` |
| Stock insuffisant : rien n'est écrit, la facture reste un brouillon sans numéro | `BillingService.IssueWithStockOutflowAsync` |
| `Paid` seulement depuis `Issued` ; un seul encaissement par facture (`ux_invoices_cash_receipt_id`) | `Invoice.MarkPaid`, `AttachCashReceipt` |
| Règlement avec encaissement : `Serializable` et `UPDATE` conditionnel sur le statut ; course perdue = `409` | `BillingService.PayInvoiceAsync`, `TryClaimInvoiceStatusAsync` |
| Annulation : **brouillon seulement**, motif obligatoire (500 caractères) ; émise, payée ou avoirée = refus (« émettez une facture d'avoir ») | `Invoice.Cancel` |
| Avoir : facture numérotée (`Issued`, `Paid`, ou `Cancelled` avec numéro) ; motif obligatoire ; ligne inconnue, en double, quantité ≤ 0, plus de 3 décimales ou au-delà du reste à créditer = refus ; montant nul = refus | `CreditNote.IssueAgainst` |
| Numéro d'avoir `AV-{année}-{séquence:D6}`, séquence propre, année d'émission (UTC) ; index `ux_credit_notes_number` et `ux_credit_notes_issued_year_sequence` ; collision = `409` rejouable, rien d'écrit | `CreditNote.FormatNumber`, `BillingService.NextCreditNoteSequenceAsync` |
| Avoirs concurrents sur la même facture : `Serializable` + `UPDATE` conditionnel sur le statut ; course perdue = `409` | `BillingService.IssueCreditNoteAsync` |
| Cumul des avoirs ≤ TTC de la facture ; `Credited` quand toutes les quantités sont créditées | `Invoice.RegisterCreditNote` |
| Audit : `finance.customer.*`, `finance.invoice.created`, `.lines_updated`, `.issued`, `.paid`, `.cancelled`, `finance.credit_note.issued` ; `.reopened` par la trésorerie ; `documents.credit_note.rendered` au premier rendu du PDF d'avoir | `BillingService.WriteAuditAsync`, `TreasuryService.CancelReceiptAsync`, `DocumentService` |

## Limites connues

1. **Corrigé le 2026-12-08 (P1-1, P1-15)** : la facture d'avoir existe et une facture émise ne
   s'annule plus. Ce que l'avoir **ne fait pas**, à connaître :
   - **le stock** sorti à l'émission n'est pas réintégré (un retour de marchandise se saisit au
     module Stocks) ;
   - **aucun remboursement** n'est écrit en trésorerie : sur une facture `Paid`, l'avoir dit ce qui
     est dû au client, le décaissement reste à saisir ; une facture payée puis entièrement
     avoirée reste `Paid` ;
   - **pas de lien avec SIFEC** : l'avoir n'est pas transmis à la facturation électronique ;
   - **les tableaux de bord et rapports de chiffre d'affaires** (`FinanceKpiCalculator`,
     `GroupDashboardCalculator`, `ReportingService`) excluent une facture `Credited` mais ne
     retranchent pas un avoir **partiel** ; seules les créances (`ReceivablesService`), le CRM et
     le règlement lisent le reste dû. La balance âgée « à une date » retranche les avoirs émis
     **jusqu'à aujourd'hui**, pas seulement ceux antérieurs à la date ;
   - **identification figée** : l'avoir reprend le client et l'émetteur **de la facture
     corrigée**, pas le paramétrage du jour (à faire confirmer par l'expert-comptable) ;
   - **écran** : « Émettre un avoir » ne fait que l'avoir **total** ; l'avoir partiel passe par
     l'API. Les avoirs d'une facture ne sont pas listés à l'écran (seuls le cumul et le reste dû
     sont affichés), ni réimprimables autrement que par l'API `documents/credit-notes/{id}`.
2. **Factures émises annulées avant le 2026-12-08** : elles restent `Cancelled` avec leur ligne
   `Vente` au registre (TVA toujours déclarée). Aucune reprise automatique : à recenser
   (`status = 'Cancelled' AND number IS NOT NULL`) et à régulariser **par un avoir**, que la route
   admet sur ces factures. À décider avec l'expert-comptable, surtout si le mois est déjà déclaré.
3. **Corrigé le 2026-12-07** : la ligne `Vente` et l'audit `issued` sont écrits dans la
   transaction de l'émission ; un refus du registre laisse un brouillon sans numéro et le stock
   intact (`InvoiceIssuanceVatRegisterTests`). Reste sans preuve PostgreSQL : la retentative du
   numéro sur collision, qui tourne désormais dans cette transaction (points de sauvegarde
   automatiques d'EF Core).
4. **Numérotation par année seulement** : une séquence unique pour tout le groupe, pas par
   établissement ni par unité (P1-2).
5. **Droit de timbre non calculé** : seulement mentionné dans le texte du PDF (P1-3).
6. **Dates en UTC** (P1-12) : une facture émise le 1er janvier entre 0 h et 1 h (heure d'Alger)
   prend un numéro de l'année précédente et une date de 31 décembre au registre TVA.
7. **L'écran règle sans mode de paiement** : « Marquer payée » passe la facture à `Paid` sans
   encaissement en trésorerie (le serveur le signale). L'encaissement réel n'existe que par l'API.
   Ni paiement partiel, ni remboursement.
8. **NIF client facultatif**, même pour une entreprise ; l'émission ne l'exige pas et n'empêche pas
   de facturer un client désactivé après la création du brouillon.
9. **Concurrence partielle** : `Invoice` et `Customer` n'ont pas de jeton de concurrence. Seuls
   l'émission (index uniques), le règlement avec encaissement et l'avoir sont protégés ; la
   modification des lignes et l'annulation ne réaffirment pas le statut en base. Courses non
   testées.
10. **Périmètre d'unité partiel** : le filtre de périmètre (`UnitScopeEndpointFilter`) ne voit
    l'unité qu'à la création d'un brouillon et dans la liste filtrée par unité. La liste sans
    unité rend toutes les unités, et les actions par identifiant (lignes, émission, règlement,
    annulation, avoir) ne sont pas contrôlées (limites 1 et 2 de `docs/security.md`).
11. **Catalogue d'articles sans écran** : création et modification passent par l'API
    (`/catalog/articles`) ; le client lourd ne fait que le lire.
12. **Pas d'historique commercial** sur l'écran Clients, pourtant annoncé pour le module 9.2.
    Listes sans pagination.

## Preuves

### Écran Clients (`CustomersTabItem`)

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Billing/` |
| Application | `src/RaqmiSystem.Application/Billing/`, `src/RaqmiSystem.Infrastructure/Billing/` |
| API | `src/RaqmiSystem.Api/Endpoints/BillingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/CustomersView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BillingTests.cs`, `tests/RaqmiSystem.Tests/BillingEndpointTests.cs` |

### Écran Facturation (`InvoicesTabItem`)

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Billing/` |
| Application | `src/RaqmiSystem.Application/Billing/`, `src/RaqmiSystem.Infrastructure/Billing/` |
| API | `src/RaqmiSystem.Api/Endpoints/BillingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829152320_P1WaveOneHardening.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829214749_GlobalSettings.cs` (instantané de l'émetteur), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905201326_SalesChain.cs` (code article, TVA figée, lien d'encaissement), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20261208100000_CreditNotes.cs` (avoirs, cumul crédité, statut `Credited` ; écrite à la main, `dotnet ef` étant bloqué sur le poste — validée par `PostgresMigrationTests` en CI) |
| Desktop | `src/RaqmiSystem.Desktop/Views/InvoicesView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BillingTests.cs`, `tests/RaqmiSystem.Tests/BillingEndpointTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceIssuerIdentityTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceVatRegisterTests.cs`, `tests/RaqmiSystem.Tests/CreditNoteTests.cs`, `tests/RaqmiSystem.Tests/CreditNoteServiceTests.cs` |

Les tests de domaine couvrent le NIF, les totaux aux trois taux, la précision, la TVA figée, les
instantanés, le numéro et les transitions. Les tests HTTP tournent sur SQLite en mémoire : cycle
brouillon, émission, règlement sans encaissement ; émission refusée sans `invoices.issue` ou sans
identité de l'établissement ; nom figé après renommage ; numéros successifs selon l'année
d'émission. Hors de cette liste : `SalesInvoicingTests`, `SalesPaymentTests`, `SalesEndpointTests`
(sortie de stock, encaissement réel) et `Postgres/PostgresConstraintTests.cs` (unicité du numéro
sur PostgreSQL). `InvoiceIssuanceVatRegisterTests` vérifie la ligne du registre à l'émission et
l'absence de toute écriture quand le registre la refuse. `CreditNoteTests` couvre les règles de
l'avoir (total, partiel, avoirs successifs soldés au centime, dépassement refusé, facture payée,
encaissement annulé après avoir total, refus d'annuler une facture émise) ;
`CreditNoteServiceTests` la ligne `Avoir` au registre, la séquence propre, la déclaration du mois
diminuée de l'avoir et l'absence de toute écriture quand le registre la refuse ;
`BillingEndpointTests` le refus d'annulation (`400`), le droit d'émission exigé (`403`),
l'avoir (`201`) et son PDF. **Non couverts** : l'activation d'un client, les courses
concurrentes, l'écran, le rendu visuel du PDF d'avoir.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) sur les deux onglets, ajouter la preuve PostgreSQL en
CI et un scénario e2e brouillon, émission, règlement, avoir, déclaration TVA ; faire relire par un
expert-comptable les mentions du PDF d'avoir et les règles de la limite 1.
