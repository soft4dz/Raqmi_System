# Budget & prévisions (module 6)

## Objectif

Fixer, pour une unité hôtelière et un exercice, des **objectifs mensuels de recettes** par catégorie
de recettes, faire **approuver** ce budget pour le figer, puis le **confronter au réalisé** mois par
mois et catégorie par catégorie. Le réalisé est lu dans les recettes journalières **validées**. Le
module ne budgète que des recettes : ni charges, ni prévision glissante, ni révision d'un budget
approuvé.

Écran : onglet `BudgetTabItem` (« Budget & prévisions »), vue `Views/BudgetView.xaml` (volets
« Plan budgétaire » et « Réalisé et écarts »).

## Ce qui est livré

| Fonction | Route (`/api/v1/budget/...`) | Permission |
|---|---|---|
| Liste des plans (`year`, `hotelUnitCode`, `status`) | `GET plans` | `finance.budget.read` |
| Détail d'un plan et de ses lignes | `GET plans/{id}` | `finance.budget.read` |
| Création d'un plan, lignes facultatives | `POST plans` | `finance.budget.manage` |
| Renommage | `PUT plans/{id}` | `finance.budget.manage` |
| Remplacement de toute la grille | `PUT plans/{id}/lines` | `finance.budget.manage` |
| Saisie d'une cellule (mois, catégorie) | `POST plans/{id}/lines` | `finance.budget.manage` |
| Suppression d'une ligne | `DELETE plans/{id}/lines/{lineId}` | `finance.budget.manage` |
| Approbation, clôture | `POST plans/{id}/approve`, `POST plans/{id}/close` | `finance.budget.approve` |
| Budget contre réalisé (`year`, `hotelUnitCode` requis ; `month` facultatif) | `GET variance` | `finance.budget.read` |

Chaque clé cible a une clé historique équivalente (`PermissionRegistry`, correspondance 1:1) :
`budget.read`, `budget.write`, `budget.approve`. Rôles du jeu de sécurité (`SecuritySeeder`) :
`direction` reçoit la lecture et l'approbation, qu'aucun autre rôle métier ne détient ;
`exploitation.control` et `unit.manager` reçoivent la lecture et la gestion ; `reader` reçoit la
lecture ; `system.administrator` reçoit tout. `cashier` et `reception` n'ont pas accès à l'écran.

L'écran utilise la liste, la création, le remplacement de la grille, l'approbation et le rapport
d'écarts : il édite la grille entière puis la remplace. Le renommage et la clôture n'existent que
dans l'API ; les routes cellule par cellule ne servent qu'aux autres clients.

## Données et cycle de vie

Deux tables du schéma `budgeting` :

- `budget_plans` : exercice (2000 à 2999), unité, libellé, statut, approbation et clôture
  horodatées. Un seul plan par exercice et par unité (`ux_budget_plans_year_hotel_unit`).
- `budget_lines` : mois (1 à 12), catégorie, objectif. Un seul objectif par plan, mois et catégorie
  (`ux_budget_lines_plan_month_category`). La catégorie est le code d'une catégorie de recettes
  paramétrée (clé étrangère vers `exploitation.revenue_categories`).

```mermaid
stateDiagram-v2
    [*] --> Draft : création
    Draft --> Draft : renommer, saisir ou retirer des lignes
    Draft --> Approved : approve, au moins une ligne
    Approved --> Closed : close
    Closed --> [*]
```

Les plans `Approved` ou `Closed` alimentent aussi la bibliothèque de KPI
(`KpiFactLoader.LoadBudgetTargetsAsync`) et le tableau de bord groupe (`GroupDashboardService`) ;
un brouillon n'y entre pas.

## Règles

| Règle | Où |
|---|---|
| Un plan par exercice et par unité ; une création concurrente reçoit un 409 | `BudgetService.CreatePlanAsync` ; `ux_budget_plans_year_hotel_unit` |
| Création refusée pour une unité inconnue ou inactive | `BudgetService.CreatePlanAsync` |
| Seul un brouillon se modifie : un budget approuvé est figé, règle portée par le domaine | `BudgetPlan.EnsureEditable` |
| Approbation refusée sur un plan sans ligne | `BudgetPlan.Approve` |
| Clôture après approbation seulement ; aucun retour en arrière | `BudgetPlan.Close` |
| Une cellule (mois, catégorie) porte un seul objectif ; une grille qui la répète est refusée | `BudgetPlan.SetLine`, `BudgetPlan.ReplaceLines` |
| Objectif positif ou nul, au plus deux décimales ; mois de 1 à 12 | `BudgetLine.RequireAmount`, `RequireMonth` ; `ck_budget_lines_*` |
| Catégorie inconnue refusée ; une catégorie désactivée reste acceptée | `BudgetService.ValidateCategories` |
| Réalisé = recettes journalières `Validated` de l'unité, rangées par date métier | `BudgetService.GetVarianceAsync` |
| Écart = réalisé − budget, arrondi au centime ; pourcentage `null` si le budget vaut 0 | `BudgetVarianceCalculator.Calculate`, `Percentage` |
| Rapport : 12 mois (ou le mois demandé) × catégories applicables à l'unité, plus toute catégorie présente au plan ou au réalisé | `BudgetService.ResolveReportCategoriesAsync`, `BudgetVarianceCalculator` |
| Pas de plan pour l'exercice et l'unité : 404, jamais une grille de zéros | `BudgetService.GetVarianceAsync` |
| Le rapport porte le statut du plan, pour distinguer un brouillon d'un engagement | `BudgetVarianceResponse.PlanStatus` |
| Audit à chaque écriture (`budget.plan.*`) | `BudgetService.WriteAuditAsync` |

## Limites connues

1. **Recettes seulement** : pas de budget de charges, d'investissement ni de trésorerie. Le mot
   « prévisions » se limite aux objectifs saisis : aucune prévision glissante, aucun atterrissage.
2. **Un budget approuvé ne se révise pas** : ni réouverture, ni version, ni avenant. Une erreur
   découverte après approbation n'a aucun chemin de correction dans l'application.
3. **Réalisé limité aux recettes journalières validées** : ni folios PMS, ni factures, ni
   encaissements. Une recette saisie mais pas encore validée n'apparaît pas dans les écarts.
4. Un plan couvre **une unité** : ce module ne saisit pas de budget au niveau du groupe.
5. **Périmètre d'unité partiel** : `GET plans` sans `hotelUnitCode` rend toutes les unités, et les
   routes `plans/{id}/...` ne contrôlent pas l'unité (`docs/security.md`). Un utilisateur restreint
   qui porte `budget.write` peut modifier le brouillon d'une autre unité s'il en connaît
   l'identifiant.
6. **Pas de jeton de concurrence** sur `budget_plans` : une modification de lignes chargée avant
   une approbation concurrente peut être enregistrée après elle. Le cas n'est pas testé.
7. Clôture et renommage **absents de l'écran** (voir plus haut) : clore un exercice exige un appel
   direct à l'API.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Budgeting` |
| Application | `src/RaqmiSystem.Application/Budgeting`, `src/RaqmiSystem.Infrastructure/Budgeting` |
| API | `src/RaqmiSystem.Api/Endpoints/BudgetEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260830192522_WaveAccounting.cs` (schéma `budgeting`), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905200553_RevenueCategories.cs` (catégories paramétrables) |
| Desktop | `src/RaqmiSystem.Desktop/Views/BudgetView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BudgetingTests.cs`, `tests/RaqmiSystem.Tests/BudgetEndpointTests.cs` |

`WaveAccounting` crée les deux tables avec une contrainte limitée à quatre catégories figées ;
`20260905200553_RevenueCategories.cs` la remplace par la clé étrangère vers les catégories
paramétrées. Ce second fichier n'est pas cité dans `screens.json`.

`BudgetingTests` couvre le cycle de vie du plan, les bornes des lignes, l'unicité des cellules et
le calcul des écarts (exactitude, mois isolé, pourcentage indéfini, catégories conservées). Les
tests d'endpoint (SQLite en mémoire) couvrent le gel après approbation (renommage, cellule et
grille refusés), la clé d'approbation distincte, le second plan refusé en 409, le refus d'un plan
vide ou d'une cellule en double, le réalisé limité aux recettes validées et le refus d'une
catégorie inconnue. Ne sont pas couverts : la clôture par HTTP, le périmètre d'unité et les
écritures concurrentes.

Reste à faire pour **Production Ready** : jouer le protocole de smoke test
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et un scénario e2e
(création, grille, approbation, recette validée, écart), puis décider d'un chemin de révision d'un
budget approuvé et exposer la clôture dans l'écran.
