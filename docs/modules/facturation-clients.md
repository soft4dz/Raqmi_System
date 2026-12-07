# Facturation et fichier clients (modules 8 et 9.2)

## Objectif

Tenir le **fichier clients** avec l'identification fiscale algérienne (NIF, RC, AI, NIS) et
produire les **factures de vente** : brouillon modifiable, **émission** qui alloue le numéro légal
et fige l'identité du client et de l'émetteur, règlement, annulation motivée. L'émission alimente
le registre TVA ventes du module Fiscalité et, pour les articles suivis en stock, sort la
marchandise. Le module ne produit **ni avoir, ni droit de timbre**.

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
| Annulation motivée d'un brouillon ou d'une facture émise | `POST billing/invoices/{id}/cancel` | `billing.invoice.manage` |
| Catalogue d'articles pour la saisie | `GET catalog/articles` | `billing.invoice.read` |
| PDF d'une facture émise (module Documents) | `GET documents/invoices/{id}` | `billing.invoice.read` |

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
  vers l'encaissement de trésorerie.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST invoices
    Draft --> Draft : PUT lines
    Draft --> Issued : issue, numéro FAC-AAAA-NNNNNN
    Draft --> Cancelled : cancel avec motif
    Issued --> Paid : pay
    Issued --> Cancelled : cancel avec motif
```

Ce que fait l'**émission**, dans l'ordre : contrôles préalables (client présent, articles encore au
catalogue, magasin fourni si des lignes sortent du stock, identité de l'établissement complète),
instantanés, numéro, puis, **dans une seule transaction** (`Serializable` s'il y a une sortie de
stock) : la facture, la sortie de stock, la ligne `Vente` au registre TVA (date = jour d'émission,
base et TVA de la facture) et l'entrée d'audit. Voir la limite 3.

Le **règlement** sans mode de paiement passe la facture à `Paid` sans rien écrire en trésorerie et
le dit dans la réponse. Avec un mode, il crée et confirme un encaissement du montant TTC dans la
même transaction. Annuler ensuite cet encaissement en trésorerie **rouvre la facture** : `Issued`,
détachée, de nouveau réglable (trace `finance.invoice.reopened`). L'**annulation** de la facture ne
fait que changer le statut et tracer motif et auteur.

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
| Annulation : brouillon ou émise, motif obligatoire (500 caractères) ; payée = refus | `Invoice.Cancel` |
| Audit : `finance.customer.*`, `finance.invoice.created`, `.lines_updated`, `.issued`, `.paid`, `.cancelled` ; `.reopened` par la trésorerie | `BillingService.WriteAuditAsync`, `TreasuryService.CancelReceiptAsync` |

## Limites connues

1. **Pas de facture d'avoir** (P1-1 de `docs/reorganisation/12-etat-des-lieux-decembre-2026.md`).
   La description du module 8 annonce des avoirs ; aucune route n'en crée.
2. **L'annulation d'une facture émise ne défait rien** : la ligne `Vente` du registre TVA reste
   (la TVA reste déclarée, P1-15), le stock sorti à l'émission n'est pas réintégré, le numéro reste
   consommé. Elle n'exige que `billing.invoice.manage` : `unit.manager` peut annuler une facture
   émise qu'il n'a pas le droit d'émettre.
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
   l'émission (index uniques) et le règlement avec encaissement sont protégés ; la modification des
   lignes et l'annulation ne réaffirment pas le statut en base. Non testé.
10. **Périmètre d'unité partiel** : le filtre de périmètre (`UnitScopeEndpointFilter`) ne voit
    l'unité qu'à la création d'un brouillon et dans la liste filtrée par unité. La liste sans
    unité rend toutes les unités, et les actions par identifiant (lignes, émission, règlement,
    annulation) ne sont pas contrôlées (limites 1 et 2 de `docs/security.md`).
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
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829152320_P1WaveOneHardening.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829214749_GlobalSettings.cs` (instantané de l'émetteur), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905201326_SalesChain.cs` (code article, TVA figée, lien d'encaissement) |
| Desktop | `src/RaqmiSystem.Desktop/Views/InvoicesView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BillingTests.cs`, `tests/RaqmiSystem.Tests/BillingEndpointTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceIssuerIdentityTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceVatRegisterTests.cs` |

Les tests de domaine couvrent le NIF, les totaux aux trois taux, la précision, la TVA figée, les
instantanés, le numéro et les transitions. Les tests HTTP tournent sur SQLite en mémoire : cycle
brouillon, émission, règlement sans encaissement ; émission refusée sans `invoices.issue` ou sans
identité de l'établissement ; nom figé après renommage ; numéros successifs selon l'année
d'émission. Hors de cette liste : `SalesInvoicingTests`, `SalesPaymentTests`, `SalesEndpointTests`
(sortie de stock, encaissement réel) et `Postgres/PostgresConstraintTests.cs` (unicité du numéro
sur PostgreSQL). `InvoiceIssuanceVatRegisterTests` vérifie la ligne du registre à l'émission et
l'absence de toute écriture quand le registre la refuse. **Non couverts** : l'annulation,
l'activation d'un client, les courses concurrentes, l'écran.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) sur les deux onglets, ajouter la preuve PostgreSQL en
CI et un scénario e2e brouillon, émission, règlement, déclaration TVA ; puis livrer l'avoir avec
contre-passation au registre (P1-1, P1-15).
