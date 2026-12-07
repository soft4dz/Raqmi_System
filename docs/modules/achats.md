# Achats & approvisionnements (module 12)

## Objectif

Tenir le **référentiel fournisseurs**, saisir les **bons de commande**, les faire **approuver**
(numéro définitif `BC-{année}-{séquence}`) et enregistrer les **réceptions**, partielles ou
totales. Une réception crée les entrées en stock et la ligne du registre TVA achats. Le module
s'arrête là : ni demande d'achat, ni consultation ou devis, ni facture fournisseur, donc **aucun
rapprochement à trois voies**.

Écran : onglet `PurchasingTabItem` (« Achats & approvisionnements »), vue
`Views/PurchasingView.xaml` (onglets Bons de commande, Réception, Fournisseurs).

## Ce qui est livré

| Fonction | Route (`/api/v1/purchasing/...`) | Permission |
|---|---|---|
| Liste des fournisseurs (`search`, `includeInactive`), fiche | `GET suppliers`, `GET suppliers/{code}` | `purchasing.order.read` |
| Créer, modifier un fournisseur | `POST suppliers`, `PUT suppliers/{code}` | `purchasing.supplier.manage` |
| Activer, désactiver un fournisseur | `POST suppliers/{code}/activate`, `.../deactivate` | `purchasing.supplier.manage` |
| Liste des bons (`from`, `to`, `supplierCode`, `warehouseCode`, `status`), détail | `GET orders`, `GET orders/{id}` | `purchasing.order.read` |
| Créer un brouillon | `POST orders` | `purchasing.order.manage` |
| Réécrire les lignes d'un brouillon | `PUT orders/{id}/lines` | `purchasing.order.manage` |
| Approuver (alloue le numéro, fige les lignes) | `POST orders/{id}/approve` | `purchasing.order.approve` |
| Réceptionner une livraison | `POST orders/{id}/receive` | `purchasing.receipt.execute` |
| Annuler avec motif | `POST orders/{id}/cancel` | `purchasing.order.manage` |

Chaque politique accepte aussi la clé historique qui la couvre (`PermissionRegistry`) :
`purchasing.read`, `purchasing.write` (fournisseurs, saisie, annulation), `purchasing.approve`,
`purchasing.receive`. Rôles du jeu de sécurité (`SecuritySeeder`) : `exploitation.control`
reçoit les quatre ; `unit.manager` lecture, saisie et réception, **pas l'approbation** ;
`direction` lecture et approbation ; `reader` lecture ; `system.administrator` tout. L'accueil
signale « Commandes d'achat à approuver » et « Commandes à réceptionner »
(`HomeWorkQueueCatalog`).

## Données et cycle de vie

Schéma `purchasing`, créé par la migration `WaveInventory` ; le taux et le montant de TVA des
lignes sont ajoutés par `FiscaliteModule`.

- `Supplier` : code, nom, type (`Company`, `Individual`, `PublicEntity`), NIF (15 chiffres s'il
  est renseigné), RC, AI, NIS, adresse, ville, téléphone, courriel, actif.
- `PurchaseOrder` : fournisseur, magasin de livraison (code du module Stocks, sans clé
  étrangère), date de commande, statut, total HT, traces d'approbation et d'annulation.
- `PurchaseOrderLine` : article de stock, désignation figée, quantité, prix unitaire HT, total
  HT, taux de TVA (0, 9 ou 19 ; 19 par défaut), montant de TVA, quantité reçue cumulée.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST orders
    Draft --> Draft : PUT orders/{id}/lines
    Draft --> Approved : approve (numéro BC)
    Draft --> Cancelled : cancel (motif)
    Approved --> Cancelled : cancel, si rien n'est reçu
    Approved --> PartiallyReceived : receive (partiel)
    Approved --> Received : receive (tout reçu)
    PartiallyReceived --> PartiallyReceived : receive
    PartiallyReceived --> Received : receive (solde)
    Received --> [*]
    Cancelled --> [*]
```

**Ce que fait une réception** (`PurchasingService.ReceiveOrderAsync`), dans une seule
transaction Serializable :

1. le bon cumule les quantités reçues ligne par ligne ; toute sur-réception est refusée ;
2. le module Stocks écrit une entrée `PurchaseEntry` par ligne reçue, dans le magasin du bon,
   référence = numéro du bon, au **prix unitaire commandé**, avec lot et péremption facultatifs
   (`IStockOperationService.RegisterPurchaseReceiptAsync`, voir `docs/modules/stocks.md`) ;
3. une ligne de source `Achats` est ajoutée au **registre TVA achats** du module Fiscalité
   (`IVatRegisterService.RegisterPurchaseAsync`) : pièce = numéro du bon, date = jour de la
   réception, nom et NIF du fournisseur, base HT et TVA de **ce qui est reçu maintenant**, pas du
   total commandé.

Un refus du module Stocks annule tout, cumul compris. L'usage du registre (import par lot,
déclaration, G50) est décrit dans `docs/modules/fiscalite.md`.

## Règles

| Règle | Où |
|---|---|
| Numéro `BC-{année}-{séquence:D6}` alloué à l'approbation, selon l'année d'approbation ; max + 1 protégé par l'index unique `ux_purchase_orders_approved_year_sequence`, une seule nouvelle tentative | `PurchasingService.ApproveOrderAsync`, `PurchaseOrder.Approve` |
| Au moins une ligne à la création, à la réécriture et à l'approbation | `CreateOrderAsync`, `UpdateOrderLinesAsync`, `PurchaseOrder.Approve` |
| Fournisseur actif exigé à la création, revérifié à l'approbation ; articles connus du stock vérifiés via `IStockCostProvider` | `PurchasingService.DescribeUnknownItemsAsync` |
| Lignes figées après approbation (`409`) | `PurchaseOrder.ReplaceLines`, `UpdateOrderLinesAsync` |
| Total ligne = arrondi(quantité × prix, 2) ; TVA de ligne par la règle de la facturation | `PurchaseOrderLine`, `InvoiceLine.ComputeVatAmount` |
| Quantités ≤ 3 décimales et > 0 ; prix ≤ 2 décimales et ≥ 0 | `PurchaseOrderLine` |
| Réception : ligne du bon, quantité > 0, jamais plus que le reste ; tout est vérifié avant la moindre écriture ; cumul ≤ commandé aussi en base | `PurchaseOrder.RegisterReceipt`, `ck_purchase_order_lines_quantities` |
| Annulation : motif obligatoire (≤ 500 caractères), refusée dès qu'une unité est reçue | `PurchaseOrder.Cancel` |
| Réécriture, réception, annulation : transaction Serializable et `UPDATE ... WHERE status` atomique | `PurchasingService.TryClaimOrderAsync` |
| NIF fournisseur : 15 chiffres, aussi en base | `Supplier`, `ck_suppliers_nif_length` |
| Audit de chaque écriture (`purchasing.*`) | `PurchasingService.WriteAuditAsync` |

## Limites connues

1. **Pas de demande d'achat, de consultation ni de facture fournisseur** : `IPurchasingService`
   s'arrête aux fournisseurs, commandes et réceptions. Aucun rapprochement commande / réception /
   facture, aucun suivi des écarts de prix.
2. **TVA déductible née de la réception**, au prix commandé, pas de la facture du fournisseur.
   À faire valider par un expert-comptable (même réserve dans `docs/modules/fiscalite.md`).
3. **L'écran n'envoie pas de taux de TVA** : toute ligne saisie depuis le poste prend 19 % ;
   0 et 9 % ne passent que par l'API. La réponse ne restitue ni le taux ni le montant de TVA
   des lignes (`PurchaseOrderLineResponse`).
4. **Pas de solde d'un reliquat** : un bon partiellement reçu ne peut être ni annulé ni clos ;
   il reste `PartiallyReceived` si le fournisseur ne livre jamais le reste.
5. **En-tête figé dès la création** : fournisseur, magasin et date d'un brouillon ne se modifient
   pas (`PurchaseOrder.UpdateHeader` existe, aucune route ne l'appelle).
6. **Magasin vérifié seulement à la réception** : un bon peut être approuvé pour un magasin
   inexistant ou désactivé ; la réception est alors refusée.
7. **L'approbation ne réaffirme pas le statut en base** : ni transaction, ni
   `UPDATE ... WHERE status = 'Draft'`, ni jeton de concurrence. Seule une collision de numéro
   est détectée ; une approbation qui croise une annulation ou une seconde approbation du même
   bon peut écraser le statut ou le numéro déjà écrits.
8. **Pas de périmètre par unité** (ni bon ni fournisseur ne porte d'unité), pas de pagination ;
   dates de réception et de pièce TVA prises en UTC (P1-12 de
   `docs/reorganisation/12-etat-des-lieux-decembre-2026.md`).
9. **Aucune écriture comptable** n'est produite par une réception (P1-6).

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Purchasing` |
| Application | `src/RaqmiSystem.Application/Purchasing`, `src/RaqmiSystem.Infrastructure/Purchasing` |
| API | `src/RaqmiSystem.Api/Endpoints/PurchasingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831094736_WaveInventory.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905214542_FiscaliteModule.cs` (`vat_rate`, `vat_amount`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/PurchasingView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/PurchasingTests.cs`, `tests/RaqmiSystem.Tests/PurchasingServiceTests.cs`, `tests/RaqmiSystem.Tests/PurchasingEndpointTests.cs` |

Les tests couvrent la numérotation à l'approbation, le gel des lignes, le cumul des réceptions
partielles et le statut qui en découle, le refus de sur-réception sans aucune entrée de stock,
l'annulation (motif, refus après réception), le fournisseur désactivé, l'entrée au coût commandé
et l'annulation complète quand le stock refuse (service sur SQLite en mémoire, stock simulé par
`PurchasingStockStubs.cs`), puis le cycle brouillon → approbation → réception avec trois droits
distincts (endpoints). Ils ne vérifient **pas** la ligne écrite au registre TVA achats, ni les
courses concurrentes (approbation, réception), ni PostgreSQL.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI, tester la ligne
du registre TVA à la réception, protéger l'approbation comme les autres transitions et proposer
le taux de TVA à l'écran.
