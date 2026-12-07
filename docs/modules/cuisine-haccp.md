# Cuisine, production & qualité (module 11.5)

## Objectif

Tenir les **fiches techniques** (ingrédients pris dans le référentiel du module Stocks, rendement
en portions, allergènes, instructions) et en calculer **à la demande le coût matière** au PMP
courant. Tenir le **journal HACCP des températures** : points de contrôle avec leur plage de
conformité, relevés horodatés au verdict figé. Malgré le titre, le module ne produit rien : ni
ordre de production, ni sortie de stock, ni point de vente (POS), ni écran cuisine (KDS).

Écran : onglet `KitchenTabItem` (« Cuisine, production & qualité »), vue
`Views/KitchenView.xaml` (onglets Fiches techniques, Relevés HACCP, Points de contrôle).

## Ce qui est livré

| Fonction | Route (`/api/v1/kitchen/...`) | Permission |
|---|---|---|
| Liste des fiches (`search`, `category`, `includeInactive`), détail | `GET recipes`, `GET recipes/{code}` | `kitchen.read` |
| Coût matière d'une fiche | `GET recipes/{code}/cost` | `kitchen.read` |
| Créer, modifier une fiche (ingrédients compris) | `POST recipes`, `PUT recipes/{code}` | `kitchen.write` |
| Activer, désactiver une fiche | `POST recipes/{code}/activate`, `.../deactivate` | `kitchen.write` |
| Liste des points de contrôle (`includeInactive`) | `GET checkpoints` | `kitchen.read` |
| Créer, modifier un point (libellé, seuils) | `POST checkpoints`, `PUT checkpoints/{code}` | `kitchen.write` |
| Activer, désactiver un point | `POST checkpoints/{code}/activate`, `.../deactivate` | `kitchen.write` |
| Relevés filtrés (`from`, `to`, `checkpointCode`, `nonCompliantOnly`) | `GET readings` | `kitchen.read` |
| Non-conformités d'une période | `GET readings/non-compliant` | `kitchen.read` |
| Enregistrer un relevé | `POST readings` | `kitchen.write` |

Les routes portent encore les clés historiques ; chaque politique accepte aussi la clé cible
correspondante, `fnb.kitchen.read` ou `fnb.kitchen.manage` (`PermissionRegistry`). Rôles du jeu
de sécurité (`SecuritySeeder`) : `exploitation.control` et `unit.manager` lisent et écrivent ;
`direction` et `reader` lisent ; `system.administrator` a tout. L'accueil signale les « Relevés
HACCP non conformes » du jour (`HomeWorkQueueCatalog`, `HomeProjection`).

## Données et cycle de vie

Schéma `kitchen`, créé par la migration `WaveInventory`.

- `RecipeSheet` : code, nom, catégorie (`Entree`, `Plat`, `Dessert`, `Boisson`,
  `SousPreparation`), rendement en portions (≥ 1), allergènes (texte libre, 300 caractères),
  instructions (4 000 caractères), actif. Le coût n'est **pas stocké**.
- `RecipeIngredient` : code d'article de stock (sans clé étrangère ; existence vérifiée via
  `IStockCostProvider`), quantité pour le rendement complet (3 décimales), note.
- `TemperatureCheckpoint` : code, libellé, plage `MinTemp` < `MaxTemp` en °C (une décimale,
  entre −100 et 500), actif.
- `TemperatureReading` : point, valeur, instant de mesure, auteur, **copie des seuils** du
  moment, verdict `IsCompliant`, action corrective. Ajout seul : aucune route ne modifie ni ne
  supprime un relevé ; une erreur se corrige par un nouveau relevé.

Il n'y a pas de cycle de vie à statuts : fiches et points sont seulement actifs ou inactifs, un
relevé est définitif dès sa création.

**Lien avec le stock.** Il est en lecture seule, par le contrat `IStockCostProvider` du module
Stocks : existence des articles à l'enregistrement d'une fiche, PMP courant pour le coût. Une
fiche ne déclenche **aucune consommation** : la sortie des matières se saisit dans Stocks
(`POST /api/v1/inventory/movements`, type `Consumption`), voir `docs/modules/stocks.md`.

## Règles

| Règle | Où |
|---|---|
| Coût d'une ligne = arrondi(quantité × PMP courant, 2) ; total = somme des lignes coûtées ; coût par portion = arrondi(total / rendement, 2) | `KitchenService.GetRecipeCostAsync` |
| Ingrédient sans PMP connu (jamais entré en stock, PMP ≤ 0) : `hasCost = false`, exclu du total, avertissement « minorant » | `KitchenService.GetRecipeCostAsync` |
| Le coût porte sa base (PMP courants, pas historiques) et son instant de calcul | `KitchenService.CostBasisNote` |
| Au moins un ingrédient, un article une seule fois par fiche (aussi en base), article connu du stock | `RecipeSheet.ReplaceIngredients`, `ux_recipe_ingredients_recipe_item`, `FindUnknownItemCodeAsync` |
| Codes de fiche et de point uniques | `ux_recipe_sheets_code`, `ux_temperature_checkpoints_code` |
| Conforme si `MinTemp ≤ valeur ≤ MaxTemp`, bornes incluses ; règle unique, reprise par l'écran | `TemperatureCheckpoint.IsWithinRange` |
| Seuils copiés dans le relevé : modifier un point ne réécrit jamais l'historique | `TemperatureReading`, `KitchenService.UpdateCheckpointAsync` |
| Relevé non conforme : action corrective obligatoire (500 caractères), aussi en base | `TemperatureReading`, `ck_temperature_readings_corrective_action` |
| Relevé refusé sur un point inactif ou daté dans le futur (tolérance 5 min) ; relevé antérieur admis (registre papier) | `KitchenService.CreateReadingAsync` |
| Bornes de la période de recherche converties en UTC | `KitchenService.ListReadingsAsync` |
| Audit de chaque écriture (`kitchen.*`) | `KitchenService.WriteAuditAsync` |

## Limites connues

1. **Pas de production** : pas d'ordre de production, pas de quantités produites, aucune sortie
   de stock tirée d'une fiche. Pas de POS (module 11.6 « Planifié » dans `ModuleCatalog.cs`), pas
   de KDS.
2. **Coût matière indicatif** : PMP courant et global du module Stocks (voir sa limite 1). La
   quantité d'un ingrédient doit être exprimée dans l'unité de l'article (aucune conversion),
   sans coefficient de perte ; aucun historique de coût n'est conservé.
3. **Pas de sous-recette** : la catégorie `SousPreparation` existe, mais un ingrédient est
   toujours un article de stock, jamais une autre fiche.
4. **Allergènes en texte libre**, sans nomenclature réglementaire. Menu engineering, gaspillage
   et traçabilité des lots, annoncés dans `docs/modules-catalog.md`, ne sont pas développés.
5. **HACCP limité aux températures** : pas de fréquence attendue, pas d'alerte de relevé
   manquant, pas d'autre type de contrôle (nettoyage, réception de marchandises).
6. **Pas de périmètre par unité** : fiches et points ne portent pas d'unité hôtelière ; tout
   utilisateur autorisé voit et modifie tout. La modification d'une fiche n'a pas de contrôle
   de concurrence.
7. **Relevé transcrit depuis le poste (corrigé le 2026-12-07)** : l'écran envoie l'heure locale
   avec son décalage (+01:00 à Alger) ; `CreateReadingAsync` l'enregistrait sans conversion, ce
   que Npgsql refuse sur une colonne `timestamptz`. L'instant est désormais converti en UTC
   (`KitchenServiceTests`, relevé transcrit) ; la preuve sur PostgreSQL réel reste à ajouter.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Kitchen` |
| Application | `src/RaqmiSystem.Application/Kitchen`, `src/RaqmiSystem.Infrastructure/Kitchen` |
| API | `src/RaqmiSystem.Api/Endpoints/KitchenEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831094736_WaveInventory.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/KitchenView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/KitchenTests.cs`, `tests/RaqmiSystem.Tests/KitchenServiceTests.cs`, `tests/RaqmiSystem.Tests/KitchenEndpointTests.cs` |

Les tests couvrent les règles des fiches (code, rendement, ingrédients uniques), le coût matière
(quantité × PMP, ingrédient sans coût exclu et signalé, fiche inconnue), le refus d'un article
inconnu du stock, le remplacement des ingrédients, les seuils figés dans les relevés, l'action
corrective obligatoire, le point inactif, la date future, les filtres de période et de
non-conformité, l'unicité du code d'un point, le profil en lecture seule et la conversion en UTC
d'un relevé transcrit à l'heure locale. Ils tournent sur SQLite ; ils ne couvrent pas PostgreSQL.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI, et décider si la
production doit consommer le stock.
