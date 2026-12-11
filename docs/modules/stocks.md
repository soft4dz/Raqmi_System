# Stocks & consommations (module 11)

## Objectif

Tenir, par magasin, le **registre des mouvements de stock** (entrées, sorties, transferts,
ajustements, ventes) et en déduire le **stock courant**, sa **valeur au coût moyen pondéré (PMP)**
et les **alertes sous le seuil**. Le module conduit aussi les **inventaires physiques** : un
comptage validé génère les ajustements. Il ne tient ni stock par lot, ni codes-barres, ni
écriture comptable.

Écran : onglet `InventoryTabItem` (« Stocks & consommations »), vue `Views/InventoryView.xaml`
(onglets Stock courant, Mouvements, Articles & magasins, Inventaires).

## Ce qui est livré

| Fonction | Route (`/api/v1/inventory/...`) | Permission |
|---|---|---|
| Liste des magasins (`includeInactive`) | `GET warehouses` | `inventory.stock.read` |
| Stock courant valorisé d'un magasin | `GET warehouses/{code}/stock` | `inventory.stock.read` |
| Créer, modifier un magasin | `POST warehouses`, `PUT warehouses/{code}` | `inventory.item.manage` |
| Activer, désactiver un magasin | `POST warehouses/{code}/activate`, `.../deactivate` | `inventory.item.manage` |
| Liste des articles (`search`, `includeInactive`) | `GET items` | `inventory.stock.read` |
| Créer, modifier un article | `POST items`, `PUT items/{code}` | `inventory.item.manage` |
| Activer, désactiver un article | `POST items/{code}/activate`, `.../deactivate` | `inventory.item.manage` |
| Registre filtré (`from`, `to`, `warehouseCode`, `itemCode`, `kind`) | `GET movements` | `inventory.stock.read` |
| Saisie d'une entrée, d'une consommation ou d'un ajustement | `POST movements` | `inventory.movement.record` |
| Transfert entre deux magasins | `POST transfers` | `inventory.movement.record` |
| Articles sous le seuil | `GET low-stock` | `inventory.stock.read` |
| Inventaires : liste (`warehouseCode`, `status`), détail | `GET counts`, `GET counts/{id}` | `inventory.stock.read` |
| Ouvrir un inventaire, saisir ses lignes | `POST counts`, `PUT counts/{id}/lines` | `inventory.count.manage` |
| Valider un inventaire (génère les ajustements) | `POST counts/{id}/validate` | `inventory.count.validate` |

Chaque politique accepte aussi la clé historique qui la couvre (`PermissionRegistry`) :
`inventory.read` (lecture), `inventory.write` (référentiel, mouvements, saisie d'inventaire),
`inventory.validate` (validation). Rôles du jeu de sécurité (`SecuritySeeder`) :
`exploitation.control` reçoit les trois ; `unit.manager` lecture et écriture, **pas la
validation** ; `direction` lecture et validation ; `reader` lecture ; `system.administrator` tout.
L'accueil signale « Inventaires à valider » et « Articles sous le minimum »
(`HomeWorkQueueCatalog`).

Le module publie deux contrats, servis par la même classe `InventoryService` :
`IStockOperationService` (entrées des réceptions d'achat, sorties de vente à l'émission d'une
facture) et `IStockCostProvider` (PMP d'un article, lu par Achats, Cuisine et le catalogue
d'articles).

## Données et cycle de vie

Schéma `inventory`, créé par la migration `WaveInventory` ; le type `Sale` est ajouté par
`SalesChain`.

- `Warehouse` : code, libellé, unité hôtelière, actif. Désactivé, jamais supprimé.
- `StockItem` : code, désignation, unité de mesure libre, catégorie (`Alimentaire`, `Boisson`,
  `Entretien`, `Equipement`, `Autre`), seuil d'alerte (0 = aucune alerte). **Aucune quantité.**
- `StockMovement` : le registre, en ajout seul. Quantité toujours positive, le sens vient du type.
- `InventoryCount` et `InventoryCountLine` : un magasin, une date, une quantité comptée par article.

| Type de mouvement | Sens | Origine |
|---|---|---|
| `PurchaseEntry` | + | réception d'un bon de commande, ou saisie directe (coût unitaire exigé) |
| `Consumption` | − | saisie directe |
| `TransferOut` / `TransferIn` | − / + | `POST transfers` : deux moitiés liées par `TransferGroupId` |
| `InventoryAdjustment` | ± | validation d'inventaire, ou ajustement manuel (`AdjustmentIsIncrease`) |
| `Sale` | − | émission d'une facture avec magasin de sortie ; jamais saisi à la main |

```mermaid
stateDiagram-v2
    [*] --> Draft : POST counts
    Draft --> Draft : PUT counts/{id}/lines
    Draft --> Validated : POST counts/{id}/validate
    Validated --> [*]
```

À la validation, chaque ligne dont le compté diffère du stock théorique produit un mouvement
`InventoryAdjustment` daté du jour de l'inventaire, de référence `INV-{aaaammjj}-{8 caractères}`.
L'inventaire validé est immuable : il est la pièce justificative de ces ajustements.

## Règles

| Règle | Où |
|---|---|
| Stock = somme signée du registre par (magasin, article), recalculée à chaque lecture | `StockMovement.IsInbound`, `InventoryService.CurrentStockAsync` |
| Stock jamais négatif : toute sortie relit le solde et écrit dans **une transaction Serializable** ; le perdant d'une course reçoit `409` sans rien écrire | `InventoryService.CreateMovementAsync`, `TransferAsync`, `RegisterSaleAsync` |
| PMP = Σ(quantité × coût) / Σ quantité des seules entrées `PurchaseEntry`, tous magasins et toutes dates, arrondi à 2 décimales ; les sorties ne le changent pas | `InventoryService.LoadAverageCostsAsync` |
| Valeur d'une ligne = arrondi(quantité × PMP, 2) ; total du magasin calculé côté serveur | `InventoryService.GetWarehouseStockAsync` |
| Alerte si seuil > 0 et stock **strictement** inférieur ; article et magasin actifs | `InventoryService.IsBelowMinimum`, `GetLowStockAsync` |
| Quantités ≤ 3 décimales et > 0, coûts ≤ 2 décimales et ≥ 0 ; entrée d'achat sans coût refusée, aussi en base | `StockMovement`, `StockMovementConfiguration` (`ck_stock_movements_*`) |
| Transfert : deux magasins distincts, deux moitiés dans la même transaction | `StockMovement.CreateTransferPair`, `InventoryService.TransferAsync` |
| Une moitié de transfert ou une vente ne passent pas par `POST movements` | `InventoryService.CreateMovementAsync` |
| Mouvement : magasin et article existants et actifs ; réception d'achat : magasin actif, article seulement existant | `ValidateMovementReferencesAsync`, `RegisterPurchaseReceiptAsync` |
| Un seul inventaire `Draft` par magasin ; un article une seule fois par inventaire | `InventoryService.CreateCountAsync`, `InventoryCount.ReplaceLines` |
| Saisie et validation d'inventaire : transaction Serializable et `UPDATE ... WHERE status = 'Draft'` ; un double clic ne génère qu'un jeu d'ajustements | `InventoryService.TryClaimDraftCountAsync` |
| Vente idempotente : une référence (numéro de facture) déjà sortie n'est pas ressortie | `InventoryService.RegisterSaleAsync` |
| Audit de chaque écriture (`inventory.*`) | `InventoryService.WriteAuditAsync` |

## Limites connues

1. **PMP global et historique** : moyenne de toutes les entrées d'achat depuis l'origine, tous
   magasins confondus. Ce n'est pas un CUMP recalculé à chaque entrée sur le stock restant : un
   ancien prix pèse indéfiniment. Transferts et ajustements n'ont pas de coût. Méthode à faire
   valider par un expert-comptable.
2. **Stock théorique lu à la validation**, sur tout le registre, pas à la date de l'inventaire :
   un mouvement enregistré entre le comptage et la validation fausse l'ajustement. Le magasin
   n'est pas gelé pendant le comptage.
3. **Un inventaire ouvert ne se ferme qu'en le validant** : aucune route d'abandon. Vider ses
   lignes ne libère pas le magasin, contrairement au message de refus. Le contrôle « un seul
   inventaire ouvert » n'est pas atomique (aucun index unique).
4. **Lots et péremption saisis, pas suivis** : pas de stock par lot, pas d'alerte de péremption,
   pas de FEFO. Pas de codes-barres.
5. **Pas de périmètre par unité** : listes et mouvements ne sont pas filtrés selon les unités de
   l'utilisateur ; le filtre d'unité de l'API ne voit que le `HotelUnitCode` du corps d'un magasin.
6. **Entrée directe hors achats** : une entrée saisie dans Stocks n'est liée à aucun bon de
   commande et n'écrit rien au registre TVA ; seule la réception d'achat le fait.
7. **Annuler une facture émise ne réintègre pas** les quantités vendues :
   `BillingService.CancelInvoiceAsync` n'écrit aucun mouvement.
8. **Pas de pagination** du registre ; « date du jour » d'une réception ou d'une vente prise en
   UTC (voir `docs/reorganisation/12-etat-des-lieux-decembre-2026.md`, P1-12).
9. **Aucune écriture comptable** des mouvements ni valorisation de clôture (P1-6).
10. L'écran affiche le type `Sale` sans libellé français (`InventoryLabels.Kind`).

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Inventory` |
| Application | `src/RaqmiSystem.Application/Inventory`, `src/RaqmiSystem.Infrastructure/Inventory` |
| API | `src/RaqmiSystem.Api/Endpoints/InventoryEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831094736_WaveInventory.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905201326_SalesChain.cs` (mouvement `Sale`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/InventoryView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/InventoryTests.cs`, `tests/RaqmiSystem.Tests/InventoryServiceTests.cs`, `tests/RaqmiSystem.Tests/InventoryEndpointTests.cs`, `tests/RaqmiSystem.Tests/InventoryStockConcurrencyTests.cs` |

Les tests couvrent le sens de chaque type, la précision des quantités et des coûts, le refus
d'une sortie excédentaire, le PMP pondéré et arrondi, le transfert sans moitié orpheline, les
alertes, les ajustements générés par la validation, l'inventaire unique et figé, les droits
(lecteur, écrivain sans validation, anonyme) et, dans `InventoryStockConcurrencyTests`, **deux
sorties ou deux transferts simultanés** : un seul gagnant, stock jamais négatif. Ces tests
tournent sur SQLite (fichier ou mémoire) : la course n'est pas rejouée sur PostgreSQL. La sortie
de vente n'est testée que depuis la facturation (`SalesEndpointTests.cs`).

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI (dont la course
de concurrence), et faire valider la méthode de valorisation.
