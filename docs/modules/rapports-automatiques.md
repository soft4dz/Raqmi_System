# Rapports automatiques (module 25)

## Objectif

Exécuter **à la demande** cinq rapports définis dans le code, afficher le résultat dans une
grille, l'exporter en CSV sur le poste et tracer chaque exécution dans un journal. Chaque rapport
délègue son calcul au module qui possède les chiffres : ce module n'a aucun chiffre à lui.

« Automatique » ne veut **pas** dire planifié. Le dépôt ne contient ni ordonnanceur, ni service
d'arrière-plan (aucun `BackgroundService` ni `IHostedService`), ni envoi par courriel. Un rapport
part toujours d'un clic sur « Exécuter le rapport » (`POST /reporting/run`). Ce qui est
automatique, c'est le calcul : il se refait à chaque exécution sur les données du moment, sans
saisie. Pas de concepteur de rapports, pas d'export PDF ni Excel.

Écran : onglet `ReportsTabItem` (« Rapports automatiques », ordre 25), vue
`src/RaqmiSystem.Desktop/Views/ReportsView.xaml`, groupe Pilotage.

## Ce qui est livré

| Fonction | Route (`/api/v1/reporting/...`) | Permission |
|---|---|---|
| Catalogue des rapports et de leurs paramètres | `GET catalog` | `reports.read` |
| Exécution d'un rapport (corps : `code`, `parameters`) | `POST run` | `reports.read` |
| Journal des 200 exécutions les plus récentes | `GET executions?reportCode=` | `reports.read` |
| Export CSV du dernier résultat | aucune route : export local | `reports.export`, vérifiée par l'écran |

Rôles du jeu de sécurité : `reports.read` et `reports.export` sont semées pour `direction`,
`exploitation.control` et `unit.manager` ; `system.administrator` les reçoit avec toutes les
clés ; `reader` n'a ni l'une ni l'autre (`Infrastructure/Security/SecuritySeeder.cs`). La
politique de `reports.read` accepte aussi la clé cible `pilotage.report.execute`.

Le catalogue livré (`src/RaqmiSystem.Domain/Reporting/ReportCatalog.cs`) :

| Code | Rapport | Paramètres | Calcul délégué à |
|---|---|---|---|
| `recettes-par-unite` | Recettes par unité | `from`, `to` ; `unitCode` facultatif | `IDailyRevenueService.ListAsync` |
| `encaissements-par-mode` | Encaissements par mode de paiement | idem | `ITreasuryService.ListReceiptsAsync` |
| `balance-agee` | Balance âgée des créances | `asOfDate` | `IReceivablesService.GetAgingBalanceAsync` |
| `tva-facturee` | TVA facturée par taux | `from`, `to` ; `unitCode` facultatif | `IBillingService.ListInvoicesAsync` |
| `occupation-par-unite` | Occupation par unité | `from`, `to`, `unitCode` | `ILodgingService.GetOccupancyAsync` |

À l'écran : liste du catalogue, champs de paramètres construits depuis le catalogue (sélecteur de
date ou d'unité), grille de résultat dont la ligne de total est mise en avant, bouton « Exporter
en CSV » et historique des exécutions. Le chargement se fait à la première ouverture de l'onglet,
puis sur « Actualiser ».

## Données et cycle de vie

Une seule table, `reporting.report_executions` (migration `WaveApprovalsReporting`) : une ligne
par exécution **réussie**, avec le code du rapport (60 caractères), les paramètres normalisés en
JSON (2 000 caractères), le nombre de lignes, la durée en millisecondes, l'auteur et l'heure
(`created_by`, `created_at`). Contraintes `ck_report_executions_row_count` et
`ck_report_executions_duration` (valeurs positives ou nulles) ; index sur `report_code` et
`created_at`.

Le **résultat n'est jamais stocké** : il est recalculé à chaque exécution. Le journal n'a ni
modification ni suppression (aucune route, aucune purge). Chaque exécution écrit aussi une ligne
d'audit `reporting.report.executed`. Pas de diagramme d'état : il n'y a pas de cycle de vie.

Sources lues par les rapports : recettes journalières, encaissements, factures et leurs lignes,
balance âgée du module Créances, occupation du module Hébergement.

## Règles

Fichier principal : `src/RaqmiSystem.Infrastructure/Reporting/ReportingService.cs`.

| Règle | Où |
|---|---|
| Code comparé sans casse ni espaces autour ; code inconnu : 404 | `ReportCatalog.Find`, `RunAsync` |
| Clé de paramètre inconnue : 400 (une valeur vide est ignorée avant ce contrôle) | `ParseParameters` |
| Paramètre requis absent, date hors `yyyy-MM-dd`, `from` après `to` : 400, rien n'est journalisé | `ParseParameters` |
| Code d'unité mis en majuscules, sans contrôle d'existence | `ParseParameters` |
| Recettes : statut Validée seulement ; par unité : Hébergement, Restauration, Boissons, Autres, Total | `BuildRevenueByUnitAsync` |
| Encaissements : statut Confirmé seulement ; par mode, avec nombre et montant | `BuildReceiptsByMethodAsync` |
| Balance âgée : factures émises non réglées, âge depuis la date de facture, par client | `BuildAgedBalanceAsync` |
| TVA : factures Émises et Payées datées dans la période ; base HT, TVA, TTC par taux | `BuildInvoicedVatAsync` |
| Occupation : jour par jour ; un refus de l'hébergement (unité inconnue, fenêtre > 366 j) est propagé | `BuildOccupancyByUnitAsync` |
| Total d'occupation = nuitées occupées / nuitées disponibles × 100 | `BuildOccupancyByUnitAsync` |
| Cellules invariantes : dates `yyyy-MM-dd`, montants au point avec 2 décimales | `FormatMoney`, `FormatDate` |
| Journal : 200 plus récentes, filtre facultatif par code ; lecture par fenêtres de 7, 31, 366 j | `LoadRecentExecutionsAsync` |
| CSV : séparateur virgule, UTF-8 avec BOM, champs commençant par `=`, `+`, `-` ou `@` préfixés | `Desktop/CsvExportHelper.cs` |
| Dates par défaut : 1er du mois pour `from`, aujourd'hui (heure locale) pour les autres | `ReportsView.BuildParameterInputs` |
| Unité facultative : choix « (Toutes les unités) » ; unité requise : choix imposé | `ReportsView.BuildParameterInputs` |

## Limites connues

1. **Rien n'est planifié ni envoyé**, malgré le nom. `docs/modules-catalog.md` annonce aussi des
   « rapports configurables » et des « exports PDF et Excel » : rien de cela n'est livré. La
   carte du poste (`ModuleCatalog.cs`) décrit, elle, le périmètre réel.
2. **`reports.read` ouvre les données de cinq modules sans leurs permissions.** `unit.manager`
   n'a ni `treasury.read` ni `receivables.read`, mais exécute « Encaissements par mode » et
   « Balance âgée ».
3. **Pas de périmètre d'unité.** L'unité voyage dans `parameters.unitCode`, que le filtre de
   périmètre ne lit pas ; sans unité, le rapport couvre toutes les unités (`docs/security.md`
   cite `/reporting`). La balance âgée n'a aucun filtre d'unité.
4. **L'export n'est gardé que par l'écran.** L'API rend les mêmes données à tout détenteur de
   `reports.read` ; `reports.export` ne protège que le bouton du poste.
5. **Catégories de recettes repliées.** Le rapport des recettes garde quatre colonnes fixes :
   toute catégorie paramétrée hors hébergement, restauration et boissons tombe dans « Autres ».
6. **Le rapport TVA lit les factures, pas le registre TVA** du module Fiscalité. Une facture
   émise puis annulée sort du rapport mais reste au registre (`docs/modules/fiscalite.md`,
   limite 4).
7. **Pas de plafond de période** pour les recettes, encaissements et TVA : tout est chargé en
   mémoire (l'occupation est bornée à 366 jours par l'hébergement).
8. **Sans chambre, le total d'occupation vaut 0** et non « — » (`ReportingService.cs:502`),
   contrairement à la règle des tableaux de bord.
9. **Le journal ne trace que les succès** : un refus ou une erreur n'y laisse rien. Le
   sélecteur d'unité ne propose que les unités actives.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Reporting` |
| Application | `src/RaqmiSystem.Application/Reporting`, `src/RaqmiSystem.Infrastructure/Reporting` |
| API | `src/RaqmiSystem.Api/Endpoints/ReportingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831080435_WaveApprovalsReporting.cs` (schéma `reporting`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/ReportsView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/ReportingCatalogTests.cs`, `tests/RaqmiSystem.Tests/ReportingExecutionTests.cs`, `tests/RaqmiSystem.Tests/ReportingEndpointTests.cs` |

Les tests du catalogue couvrent les cinq rapports, leurs paramètres et les invariants du journal.
Les tests d'exécution tournent sur SQLite en mémoire : statuts comptés par rapport, TVA par taux,
refus propagé de l'hébergement, paramètres refusés sans journal, ordre et plafond du journal. Les
tests d'endpoint couvrent le 401, le 403 sans `reports.read`, un parcours complet et le refus
d'une exécution invalide. Ne sont pas couverts : le périmètre d'unité, l'export CSV et
PostgreSQL.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et un scénario
transversal, et trancher les permissions sources et le périmètre d'unité (limites 2 et 3).
