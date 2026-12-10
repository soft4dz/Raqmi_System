# Pilotage : tableau de bord, dashboard PDG et cockpit DEC (modules 24, 24.2 et 24.4)

## Objectif

Trois écrans de **lecture** pour la direction, sous la même permission `dashboard.read`. Le
**tableau de bord directionnel** montre, pour une date et une période (jour, mois à date, année
à date), les indicateurs du moteur KPI, les alertes du jour et une ligne par unité du périmètre
du compte. Le **dashboard PDG** consolide le groupe sur une période et la compare à la même période
N-1. Le **cockpit DEC** liste ce qui attend une action ce jour-là. Aucun des trois n'écrit ni ne
possède de table (seul le tableau directionnel exporte, en xlsx et PDF) : ils relisent les modules recettes, clôture, trésorerie,
facturation, hébergement et budget.

Écrans :

- onglet `DashboardTabItem` (« Tableau de bord directionnel », ordre 24), vue
  `src/RaqmiSystem.Desktop/Views/DirectionalDashboardView.xaml`, détail d'unité
  `Views/DirectionalUnitDetailWindow.xaml`, courbes `Controls/TrendChart.cs` ;
- onglet `GroupDashboardTabItem` (« Tableau de bord PDG », ordre 24.2), vue
  `src/RaqmiSystem.Desktop/Views/GroupDashboardView.xaml` ;
- onglet `DecCockpitTabItem` (« Cockpit DEC », ordre 24.4), vue
  `src/RaqmiSystem.Desktop/Views/DecCockpitView.xaml`.

La bibliothèque d'indicateurs (`/api/v1/kpis`) est un écran distinct, décrit dans
`docs/modules/bibliotheque-kpi.md`. Le tableau directionnel en réutilise les calculateurs
(`LodgingKpiCalculator`, `FinanceKpiCalculator`) ; le PDG et le cockpit DEC n'y passent pas.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Tableau directionnel : tuiles, alertes, unités, séries | `GET pilotage/directional-dashboard?date=&period=day\|mtd\|ytd&hotelUnitCode=` | `dashboard.read` |
| Tableau directionnel : détail d'une unité à une date | `GET pilotage/directional-dashboard/units/{hotelUnitCode}?date=` | `dashboard.read` |
| Tableau directionnel : export Excel ou PDF | `GET pilotage/directional-dashboard/export?format=xlsx\|pdf&date=&period=&hotelUnitCode=` | `dashboard.read` |
| Saisie des recettes d'une date (ancienne route, conservée pour Mon Espace) | `GET revenue/daily/dashboard?date=` | `dashboard.read` |
| Dashboard PDG : groupe sur une période, comparé à N-1 | `GET pilotage/group-dashboard?from=&to=` | `dashboard.read` |
| Cockpit DEC : files de travail et santé des unités | `GET pilotage/dec-cockpit?date=` | `dashboard.read` |

Rôles du jeu de sécurité : `dashboard.read` est semée pour `direction`, `exploitation.control`,
`unit.manager` et `reader` ; `system.administrator` la reçoit avec toutes les clés
(`Infrastructure/Security/SecuritySeeder.cs`). La politique accepte aussi la clé cible
`pilotage.dashboard.read` (`PermissionRegistry.AcceptedClaims`). Sans ce droit, les trois
onglets sont fermés (`ApplyModuleAccess`, `MainWindow.Navigation.cs`).

Ce que fait le poste :

- **Tableau directionnel** : chargé à la première ouverture de l'onglet, puis sur
  « Actualiser » ou à chaque changement de période, de date ou d'unité. Barre de commande :
  « N unités sur votre périmètre », puces **Jour / Mois à date / Année à date**, ‹ date ›
  (défaut : **la veille** du jour d'Alger), filtre « Toutes les unités » ou une unité, bouton
  **Exporter** (Excel ou PDF, enregistrés par une boîte « Enregistrer sous »). Six tuiles, trois
  par ligne : CA validé, Occupation, ADR, RevPAR, Encaissements, DSO ; chacune porte l'écart à
  la comparaison (J-7, M-1 ou période précédente), vert ou rouge selon le sens de lecture, et
  l'écart N-1 en gris ; une valeur absente s'écrit « — », jamais 0. Un bandeau ambre liste les
  alertes du jour, seulement s'il y en a. Grille des unités : Unité (code · nom), Saisie
  (pastille), CA validé, Occ., ADR, RevPAR, écart, Budget du mois (barre + %), courbe 30 jours.
  À droite, la courbe du CA validé sur 30 jours avec J-7 et N-1 superposés (info-bulle par
  jour). Double-clic sur une unité : recette par catégorie, occupation / ADR / RevPAR du jour,
  courbes 30 jours de CA validé et d'occupation, bouton **« Ouvrir dans Recettes »** (onglet
  Recettes sur cette unité et cette date, si le profil peut l'ouvrir).
- **Dashboard PDG** : chargé à la première ouverture de l'onglet, puis sur « Actualiser ».
  Période par défaut : le mois civil en cours ; trois périodes rapides (mois en cours, mois
  précédent, année en cours) posent les dates et rechargent. Tuiles avec flèche N-1, tableau
  des unités (code et désignation dans une colonne), colonne **« Budget réalisé »** (barre et
  pourcentage de l'objectif atteint, l'écart en montant en info-bulle), alertes en cartes
  lisibles en entier. Quand la période n'est pas finie, une ligne dit combien de jours sont
  écoulés : le CA s'arrête à aujourd'hui, l'objectif est celui des mois entiers.
- **Cockpit DEC** : chargé à la première ouverture, puis sur « Actualiser » ; date par défaut :
  aujourd'hui (heure locale). Cinq tuiles de charge (recettes à valider, journées non
  clôturées, recettes rejetées, ordres de paiement avec leur montant, unités à surveiller),
  puis le tableau de santé des unités, puis les quatre files. Les journées manquantes
  consécutives s'écrivent en plage (« 29/11 → 08/12 (10 j) ») ; une échéance d'ordre de
  paiement déjà passée est en rouge. Les boutons « Ouvrir » mènent aux onglets Recettes,
  Clôture ou Trésorerie, si le profil peut les ouvrir (`CanOpenModule`).

Mon Espace réutilise deux routes : `revenue/daily/dashboard` sur la veille (carte « Recettes
d'hier » : validé, plus le provisoire soumis) et
`pilotage/dec-cockpit` sur le jour (`Views/WorkQueuesView.xaml.cs`).

## Données et cycle de vie

Aucune table, aucune migration, aucune entité propre. Sources lues :

- **Tableau directionnel** : recettes de tous statuts de la fenêtre lue (période, comparaison,
  30 jours, mois du budget), recettes Rejetées jusqu'à la date, clôtures de la période, et les
  faits du moteur KPI (`KpiFactLoader.LoadOperatingAsync` : unités, chambres, indisponibilités,
  séjours, recettes Validées, factures Émises, encaissements Confirmés, objectifs budgétaires)
  sur la fenêtre récente et sur N-1. Unités : actives, plus les désactivées qui ont une recette
  sur la fenêtre, **restreintes au périmètre du compte**.
- **Dashboard PDG**, sur la période et sur N-1 : recettes Validées et Soumises, encaissements
  Confirmés, factures Émises datées au plus tard la fin de période, réservations qui chevauchent
  la période (hors Demande, Annulée et No-show), chambres actives, clôtures de la période, plans
  budgétaires Approuvés ou Clôturés des années touchées. Unités : actives, plus les désactivées
  qui ont une recette ou un encaissement sur la période.
- **Cockpit DEC** : recettes Soumises et Rejetées de toutes dates, plus toutes celles d'hier ;
  clôtures des 14 jours avant la date jusqu'à hier ; date de première recette ou clôture par
  unité ; ordres de paiement en Brouillon ; chambres actives ; réservations couvrant la nuit de
  la date ; unités actives.

Pas de diagramme d'état : ces écrans n'ont pas de cycle de vie. Ils lisent les statuts des
modules sources (recette : Brouillon, Soumise, Validée, Rejetée ; clôture : Clôturée, Rouverte).

## Règles

### Tableau de bord directionnel

Calcul pur : `src/RaqmiSystem.Application/Pilotage/DirectionalDashboardCalculator.cs`
(fenêtres : `DirectionalPeriod.cs`) ; lecture : `Infrastructure/Pilotage/DirectionalDashboardService.cs` ;
export : `Infrastructure/Pilotage/DirectionalDashboardExporter.cs`. Aucune définition nouvelle :
occupation, ADR, RevPAR, encaissements, DSO et budget sont ceux du moteur KPI
(`docs/modules/bibliotheque-kpi.md`).

| Règle | Où |
|---|---|
| Période **Jour** = la date ; **Mois à date** = du 1er du mois à la date ; **Année à date** = du 1er janvier à la date | `DirectionalWindows.Current` |
| Comparaison : Jour → **J-7** (même jour de semaine) ; Mois à date → **M-1** à date (1er du mois précédent → même quantième) ; Année à date → période précédente de même longueur | `DirectionalWindows.Comparison` |
| N-1 = même fenêtre un an plus tôt (29 février → 28), règle du moteur | `KpiMath.PreviousYearPeriod` |
| Variation = (N − réf.) / réf. × 100, 2 décimales ; `null` (« — ») si une valeur manque ou si la référence vaut 0 ; occupation : variation **relative**, comme le PDG | `KpiMath.Variation` |
| CA validé = somme des recettes **Validées** de la période ; aucune : « — » (donnée manquante) ; journées d'unités actives sans recette validée : valeur **partielle** (« * » et note) | `Calculate`, tuile `REVENUE` |
| Occupation, ADR, RevPAR = `LodgingKpiCalculator` sur les unités affichées (ADR sans recette hébergement validée : « — ») | tuiles `OCCUPANCY`, `ADR`, `REVPAR` |
| Encaissements = `CASH_IN` du moteur (Confirmés) ; DSO = méthode **par épuisement** (`KpiDsoMethod.CountBack`) | tuiles `CASH_IN`, `DSO` |
| Encaissements masqués sans `treasury.read`, DSO sans `receivables.read` (« — », non communiqué) | `PilotageFigureAccess.Apply` |
| Couleur de l'écart : vert si l'indicateur s'améliore selon son sens de lecture, rouge sinon ; N-1 toujours en gris | `DirectionalDashboardView.VarianceBrushKey` |
| Ligne d'unité : saisie à la date (Brouillon, Soumise, Validée, Rejetée, Non saisie), CA validé de la période, indicateurs hébergement, écart du CA à la comparaison | `BuildUnitRow` |
| Budget du mois = règles du PDG : plans **Approuvés ou Clôturés**, objectif du **mois entier** ; réalisé = CA validé du 1er du mois à la date ; % = `REVENUE_BUDGET_ACHIEVEMENT` ; l'écran dit combien de jours sont écoulés quand le mois n'est pas fini | `BuildUnitRow`, `DirectionalBudgetMonth` |
| Courbes : 30 jours finissant à la date ; un jour sans recette validée est un **trou**, pas un zéro ; J-7 et N-1 superposés sur la courbe principale | `BuildGroupSeries`, `BuildUnitSeries` |
| Alerte « non saisie » : unité active sans recette (tous statuts) à la date | `BuildAlerts` |
| Alerte « chute » : recette déclarée (Validée ou Soumise) de la date **inférieure de plus de 30 %** à celle de J-7 (base énoncée dans le message) | `RevenueDropThresholdPercent` |
| Alerte « rejetée » : recettes Rejetées non resoumises datées au plus tard la date, nombre et plus ancienne | `BuildAlerts` |
| Alerte « non clôturée » : jours de la période antérieurs à aujourd'hui (Alger) sans clôture Clôturée, unités actives (règle du PDG) | `GroupDashboardCalculator.CountUnclosedDays` |
| Chaque alerte nomme son unité ; tri par type puis code | `BuildAlerts` |
| **Périmètre** : seules les unités du périmètre du compte (`IUnitScope`) sont lues ; `hotelUnitCode` hors périmètre : 403 (filtre de périmètre) ; unité inconnue : 404 | `DirectionalDashboardService`, `UnitScopeEndpointFilter` |
| Sans `date` : la veille du jour d'Alger ; date ou période illisible : 400 ; format d'export autre que `xlsx` / `pdf` : 400 | `PilotageEndpoints.TryParseDirectionalQuery` |
| Export : mêmes droits, même périmètre et mêmes masquages que l'écran ; xlsx écrit à la main (aucune dépendance), PDF QuestPDF | `DirectionalDashboardExporter` |

L'ancienne route `GET revenue/daily/dashboard` (calcul `Revenue/UnitDashboardCalculator.cs`)
reste servie pour Mon Espace ; elle applique désormais le périmètre du compte
(`DailyRevenueService.GetUnitDashboardAsync(…, scope)`).

### Dashboard PDG

Calcul : `src/RaqmiSystem.Application/Pilotage/GroupDashboardCalculator.cs` ; lecture :
`src/RaqmiSystem.Infrastructure/Pilotage/GroupDashboardService.cs`.

| Règle | Où |
|---|---|
| CA validé = somme des recettes au statut Validée de la période | `BuildKpis` |
| Encaissements = encaissements Confirmés datés dans la période | `BuildKpis` |
| Encours = factures Émises datées au plus tard la fin de période, toutes anciennetés | `BuildKpis` |
| Occupation = nuitées occupées / (chambres actives × jours) × 100, 2 décimales | `CountOccupiedNights` |
| Chambre affectée : une fois par nuit ; séjour sans chambre : compté pour une | `CountOccupiedNights` |
| N-1 = même fenêtre un an plus tôt ; le 29 février devient le 28 | `PreviousPeriod` |
| Variation N-1 = (N − N-1) / N-1 × 100 ; `null` (« — ») si N-1 vaut 0 | `Percentage` |
| Occupation : variation **relative** du taux, pas en points ; nombre d'unités : sans N-1 | `Calculate` |
| Unités classées par CA validé décroissant, puis par code | `BuildUnitRows` |
| Part du groupe = CA unité / CA groupe × 100 ; `null` si le groupe n'a rien produit | `BuildUnitRows` |
| Budget = objectifs des mois touchés (mois partiel compté en entier) ; vide sans plan figé | `BuildBudgetColumns` |
| Jours non clôturés = jours antérieurs à aujourd'hui (UTC) sans clôture Clôturée | `CountUnclosedDays` |
| Alerte Attention : jours non clôturés, une par unité | `BuildAlerts` |
| Alerte Info : recettes Soumises de la période depuis **plus de** 48 h | `BuildAlerts` |
| Alerte Attention : factures Émises de plus de 60 jours (tranches de `AgingCalculator`) | `BuildAlerts` |
| Deux bornes obligatoires, `from` ≤ `to`, 366 jours au plus ; sinon 400 | service, `PilotageEndpoints` |
| Le texte des règles (`Basis`, `Rule`) voyage dans la réponse | `GroupDashboardBasis` |

### Cockpit DEC

Calcul : `src/RaqmiSystem.Application/Pilotage/DecCockpitCalculator.cs` ; lecture :
`src/RaqmiSystem.Infrastructure/Pilotage/DecCockpitService.cs`.

| Règle | Où |
|---|---|
| File 1 : recettes Soumises de toutes dates, par unité, la plus ancienne d'abord | `BuildPendingValidations` |
| Âge d'une soumission ou d'un rejet : jours entiers écoulés (48 h = 2 j) | `WholeElapsedDays` |
| File 2 : jours non Clôturés de max(date − 14 j, première activité) à avant-hier | `BuildClosingBacklog` |
| Hier n'est jamais en retard ; une unité sans recette ni clôture n'a aucun retard | `BuildClosingBacklog` |
| File 3 : recettes Rejetées, âge compté depuis le rejet | `BuildRejectedRevenues` |
| File 4 : ordres de paiement en Brouillon, âge en jours depuis la date d'ordre | `BuildPendingPaymentOrders` |
| Recette d'hier = Validée, ou Soumise marquée provisoire ; Brouillon ou Rejetée : « — » | `BuildUnitHealth` |
| « À surveiller » = ni recette exploitable hier, ni clôture d'hier | `BuildUnitHealth` |
| Occupation = chambres occupées / actives × 100, 1 décimale ; peut dépasser 100 % | `BuildUnitHealth` |
| Chambres occupées = chambres affectées distinctes + un par séjour sans chambre (règle de l'hébergement) | `BuildUnitHealth` |
| Sans chambre active, taux `null` (« — ») | `BuildUnitHealth` |
| Sans `date`, l'API prend la date UTC du jour ; date illisible : 400 | `TryParseCockpitDate` |

## Limites connues

1. **Corrigé le 2026-12-10** : plus aucun écran n'affiche de total mêlant brouillons et
   rejetées. La carte « Recettes d'hier » de Mon Espace (`HomeProjection`, case
   `revenue-yesterday`) montre le **validé**, le provisoire (soumis) en légende
   (`HomeProjectionTests`) ; `GrandTotal` n'est plus lu par aucun écran.
2. **Corrigé le 2026-12-10 pour le tableau directionnel** : périmètre et filtre d'unité. La
   route `pilotage/directional-dashboard` (et son détail, et son export) ne lit que les unités
   du périmètre du compte ; un `hotelUnitCode` hors périmètre est refusé (403) ; la route
   `revenue/daily/dashboard` est filtrée au périmètre elle aussi
   (`DirectionalDashboardEndpointTests`). **Reste** : le PDG et le cockpit DEC rendent toujours
   toutes les unités à un compte restreint (`docs/security.md`, limite 1).
3. **`dashboard.read` ouvre des chiffres d'autres modules.** Le PDG montre encaissements et
   encours ; le cockpit liste les ordres de paiement (bénéficiaire, montant, compte bancaire).
   Or `reader` et `unit.manager` n'ont pas `treasury.read`, et `unit.manager` n'a pas
   `receivables.read`. La bibliothèque KPI, elle, filtre par permission source. Le tableau
   directionnel aussi : encaissements sans `treasury.read`, DSO sans `receivables.read` : « — ».
4. **Corrigé le 2026-12-07** : le PDG ne compte plus les demandes (`Inquiry`) comme occupées. Le
   calculateur reprend `ReservationStatuses.Blocks`, la définition de l'hébergement, et la requête
   écarte aussi les demandes (`GroupDashboardCalculatorTests`, `PilotageGroupEndpointTests`).
5. **Corrigé le 2026-12-10** : le cockpit comptait tous les séjours sans chambre comme une
   seule chambre (`Select(RoomId).Distinct()`). Il compte désormais un par séjour non affecté,
   comme l'hébergement et le PDG (`DecCockpitCalculatorTests`).
6. **Corrigé (P1-12, commit `5e08771`)** : « aujourd'hui » est le jour d'Alger
   (`BusinessClock`) pour la date par défaut des deux routes à date et pour la borne des jours
   non clôturés du PDG. Le poste envoie toujours sa date locale au cockpit ; le tableau directionnel part de la veille du jour d'Alger.
7. **Pas d'historique des référentiels.** Les unités et chambres actuelles s'appliquent au
   passé : une unité créée après une date y paraît « Non saisi » ; le N-1 du PDG utilise les
   chambres et les statuts de facture d'aujourd'hui.
8. **Une date passée ne reconstitue pas le cockpit.** Les files Soumises, Rejetées et Brouillons
   sont celles du moment de l'appel ; seuls le retard de clôture et la santé suivent la date.
9. **Export : corrigé le 2026-12-10 pour le tableau directionnel** (xlsx et PDF rendus par le
   serveur). **Reste** : ni export pour le PDG et le cockpit, ni rafraîchissement automatique ;
   les boutons « Ouvrir » du cockpit ouvrent l'onglet du module, pas l'élément concerné (le
   détail d'unité du tableau directionnel, lui, ouvre Recettes sur l'unité et la date).
10. **Le budget du PDG reste au mois entier.** Un mois entamé compte pour son objectif complet
    (choix assumé du calculateur : découper au jour inventerait une saisonnalité que personne
    n'a budgétée). L'écran l'énonce au-dessus du tableau quand la période n'est pas finie ;
    pour comparer au budget, la période « Mois précédent » est la lecture juste.
11. **Tableau directionnel : historique et budget.** Comme partout, unités et chambres actuelles
    s'appliquent au passé (limite 7) ; le budget du mois reste l'objectif du mois entier
    (limite 10), l'écran le dit tant que le mois n'est pas fini. La comparaison « Année à date »
    est la période précédente de même longueur (pas J-7), énoncée sur l'écran et dans l'export.
    L'export reprend les tuiles, les alertes et la grille, pas les courbes.

## Preuves

### Tableau de bord directionnel : `DashboardTabItem`

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Revenue`, `src/RaqmiSystem.Domain/Kpi` (moteur réutilisé) |
| Application | `src/RaqmiSystem.Application/Pilotage/DirectionalDashboardCalculator.cs`, `DirectionalPeriod.cs`, `DirectionalDashboardResponse.cs`, `PilotageFigureAccess.cs` |
| Infrastructure | `src/RaqmiSystem.Infrastructure/Pilotage/DirectionalDashboardService.cs`, `DirectionalDashboardExporter.cs`, `SimpleXlsxWriter.cs`, `Kpi/KpiFactLoader.cs` (`LoadOperatingAsync`) |
| API | `src/RaqmiSystem.Api/Endpoints/PilotageEndpoints.cs` (`MapDirectionalDashboardEndpoints`), `RevenueEndpoints.cs` (route historique, périmètre) |
| PostgreSQL | n/a : lecture seule, filtres sur des `DateOnly` uniquement ; aucune table, aucune migration |
| Desktop | `src/RaqmiSystem.Desktop/Views/DirectionalDashboardView.xaml`, `Views/DirectionalUnitDetailWindow.xaml`, `Controls/TrendChart.cs`, `Api/RaqmiApiClient.Pilotage.Directional.cs` |
| Tests | `tests/RaqmiSystem.Tests/DirectionalDashboardCalculatorTests.cs`, `tests/RaqmiSystem.Tests/DirectionalDashboardEndpointTests.cs`, `tests/RaqmiSystem.Tests/HomeProjectionTests.cs`, `tests/RaqmiSystem.Tests/UnitDashboardTests.cs` |

`DirectionalDashboardCalculatorTests` couvre les fenêtres des trois périodes, la lecture du
paramètre `period`, chaque tuile contre le moteur KPI, N-1, le CA manquant ou partiel, les faits
hors périmètre ignorés, la ligne d'unité et son budget, les quatre alertes, les séries de
30 jours, le détail d'unité et le masquage des chiffres trésorerie / créances.
`DirectionalDashboardEndpointTests` couvre la route sur SQLite : compte global, compte restreint
(ne voit que son unité ; 403 sur le filtre, le détail et l'export d'une autre unité ; route
historique filtrée), détail par catégorie, 404, 400 sur date / période / format, 403 sans
`dashboard.read`, date par défaut, export xlsx (classeur lisible) et PDF.

### Dashboard PDG : `GroupDashboardTabItem`

| Preuve | Chemin |
|---|---|
| Domain | n/a : agrégation pure en lecture ; règles portées par `GroupDashboardCalculator` (Application.Pilotage), sans entité propre |
| Application | `src/RaqmiSystem.Application/Pilotage`, `src/RaqmiSystem.Infrastructure/Pilotage` |
| API | `src/RaqmiSystem.Api/Endpoints/PilotageEndpoints.cs` |
| PostgreSQL | n/a : aucune table, aucune migration ; lecture multi-contextes via l'API |
| Desktop | `src/RaqmiSystem.Desktop/Views/GroupDashboardView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/GroupDashboardCalculatorTests.cs`, `tests/RaqmiSystem.Tests/PilotageGroupEndpointTests.cs` |

Les tests du calculateur couvrent les statuts comptés, l'occupation, N-1 et le 29 février, le
classement, la clôture, le budget sur deux années, les seuils de 48 h et 61 jours et la période
inversée. Les tests d'endpoint tournent sur SQLite en mémoire : agrégation de bout en bout, 403
sans `dashboard.read`, période inversée, fenêtre de plus d'un an, borne manquante. Les deux
vérifient qu'une demande ne compte pas ; les unités désactivées ne sont pas testées.

### Cockpit DEC : `DecCockpitTabItem`

| Preuve | Chemin |
|---|---|
| Domain | n/a : agrégation pure en lecture ; règles portées par `DecCockpitCalculator` (Application.Pilotage), sans entité propre |
| Application | `src/RaqmiSystem.Application/Pilotage`, `src/RaqmiSystem.Infrastructure/Pilotage` |
| API | `src/RaqmiSystem.Api/Endpoints/PilotageEndpoints.cs` |
| PostgreSQL | n/a : aucune table, aucune migration ; lecture multi-contextes via l'API |
| Desktop | `src/RaqmiSystem.Desktop/Views/DecCockpitView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/DecCockpitCalculatorTests.cs`, `tests/RaqmiSystem.Tests/PilotageDecEndpointTests.cs` |

Les tests du calculateur couvrent la frontière de 48 h, les rejets corrigés, avant-hier contre
hier, la journée rouverte, la première activité, le tri des brouillons, la recette provisoire,
l'unité à surveiller et l'occupation au-delà de 100 %. Les tests d'endpoint vérifient la
réponse sous `dashboard.read`, le 403 et la date invalide. Les séjours sans chambre ne sont pas
testés.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) sur les trois onglets, ajouter la preuve PostgreSQL
en CI et un scénario transversal, corriger le défaut d'occupation du cockpit (limite 5),
passer « aujourd'hui » à l'heure d'Alger, et trancher périmètre d'unité et permissions sources.
