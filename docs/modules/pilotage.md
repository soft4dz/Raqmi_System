# Pilotage : tableau de bord, dashboard PDG et cockpit DEC (modules 24, 24.2 et 24.4)

## Objectif

Trois écrans de **lecture** pour la direction, sous la même permission `dashboard.read`. Le
**tableau de bord directionnel** montre, pour une date et une période (jour, mois à date, année
à date), les indicateurs du moteur KPI, les alertes du jour et une ligne par unité du périmètre
du compte. Le **dashboard PDG** consolide le groupe sur une période et la compare à la même période
N-1 et au budget, section par section, sur le périmètre d'unités du compte. Le **cockpit DEC** liste ce qui attend une action ce jour-là. Aucun des trois n'écrit ni ne
possède de table (le tableau directionnel et le PDG exportent, en xlsx et PDF) : ils relisent les modules recettes, clôture, trésorerie,
facturation, hébergement et budget.

Écrans :

- onglet `DashboardTabItem` (« Tableau de bord directionnel », ordre 24), vue
  `src/RaqmiSystem.Desktop/Views/DirectionalDashboardView.xaml`, détail d'unité
  `Views/DirectionalUnitDetailWindow.xaml`, courbes `Controls/TrendChart.cs` ;
- onglet `GroupDashboardTabItem` (« Tableau de bord PDG », ordre 24.2), vue
  `src/RaqmiSystem.Desktop/Views/GroupDashboardView.xaml`, sections `Views/GroupSectionsPanel.xaml`,
  détail d'unité `Views/GroupUnitDetailWindow.xaml`, histogramme `Controls/ColumnChart.cs` ;
- onglet `DecCockpitTabItem` (« Cockpit DEC », ordre 24.4), vue
  `src/RaqmiSystem.Desktop/Views/DecCockpitView.xaml`.

La bibliothèque d'indicateurs (`/api/v1/kpis`) est un écran distinct, décrit dans
`docs/modules/bibliotheque-kpi.md`. Le tableau directionnel en réutilise les calculateurs
(`LodgingKpiCalculator`, `FinanceKpiCalculator`) ; le PDG en réutilise les cinq familles
(hébergement, finance, restauration, RH, clients) ; le cockpit DEC n'y passe pas.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Tableau directionnel : tuiles, alertes, unités, séries | `GET pilotage/directional-dashboard?date=&period=day\|mtd\|ytd&hotelUnitCode=` | `dashboard.read` |
| Tableau directionnel : détail d'une unité à une date | `GET pilotage/directional-dashboard/units/{hotelUnitCode}?date=` | `dashboard.read` |
| Tableau directionnel : export Excel ou PDF | `GET pilotage/directional-dashboard/export?format=xlsx\|pdf&date=&period=&hotelUnitCode=` | `dashboard.read` |
| Saisie des recettes d'une date (ancienne route, conservée pour Mon Espace) | `GET revenue/daily/dashboard?date=` | `dashboard.read` |
| Dashboard PDG : sections, unités, graphes, alertes (périmètre du compte) | `GET pilotage/group-dashboard/v2?from=&to=&hotelUnitCode=` | `dashboard.read` |
| Dashboard PDG : détail d'une unité sur la période | `GET pilotage/group-dashboard/v2/units/{hotelUnitCode}?from=&to=` | `dashboard.read` |
| Dashboard PDG : export Excel ou PDF | `GET pilotage/group-dashboard/v2/export?format=xlsx\|pdf&from=&to=&hotelUnitCode=` | `dashboard.read` |
| Dashboard PDG : cockpit (chiffres-clés, atterrissage, carte des unités, faits marquants, décisions, mix) | `GET pilotage/group-dashboard/v2/cockpit?period=month\|quarter\|year&date=&hotelUnitCode=` | `dashboard.read` |
| Dashboard PDG : note du comité (PDF d'une page A4 paysage) | `GET pilotage/group-dashboard/v2/cockpit/note?period=&date=&hotelUnitCode=` | `dashboard.read` |
| Dashboard PDG, première version (conservée, désormais filtrée au périmètre) | `GET pilotage/group-dashboard?from=&to=` | `dashboard.read` |
| Matrice jour × unité (CA validé, encaissements) : Excel ou PDF | `GET pilotage/daily-matrix/export?format=xlsx\|pdf&from=&to=&hotelUnitCode=` | `dashboard.read` |
| Rapport quotidien J-1 (PDF d'une page A4 paysage) | `GET pilotage/daily-report?date=&hotelUnitCode=` | `dashboard.read` |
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
  **Rapport J-1** (PDF d'une page de la date choisie) et **Exporter** (tableau en Excel ou PDF, et
  depuis le 2026-12-11 la **matrice jour × unité du mois** en Excel ou PDF, du 1er du mois à la
  date choisie ; fichiers enregistrés par une boîte « Enregistrer sous »). Six tuiles, trois
  par ligne : CA validé, Occupation, ADR, RevPAR, Encaissements, DSO (les tuiles CA validé et
  Encaissements portent en sous-ligne le **taux d'encaissement**) ; à leur droite, deux **jauges
  demi-cercle** : réalisation du budget à date de la période affichée et taux d'encaissement ; chacune porte l'écart à
  la comparaison (J-7, M-1 ou période précédente), vert ou rouge selon le sens de lecture, et
  l'écart N-1 en gris ; une valeur absente s'écrit « — », jamais 0. Un bandeau ambre liste les
  alertes du jour, seulement s'il y en a. Grille des unités : Unité (code · nom), Saisie
  (pastille), CA validé, Occ., ADR, RevPAR, écart, Budget du mois (barre + %), Taux enc.
  (rouge au-delà de 25 % d'écart), courbe 30 jours.
  À droite, la courbe du CA validé sur 30 jours avec J-7 et N-1 superposés (info-bulle par
  jour). Double-clic sur une unité : recette par catégorie, occupation / ADR / RevPAR du jour,
  courbes 30 jours de CA validé et d'occupation, bouton **« Ouvrir dans Recettes »** (onglet
  Recettes sur cette unité et cette date, si le profil peut l'ouvrir).
- **Dashboard PDG** (cockpit en tête depuis le 2026-12-11, maquette validée par le
  propriétaire) : chargé à la première ouverture de l'onglet, puis sur « Actualiser » (menu
  « Exports »), à chaque changement de période ou d'unité. **En-tête** : « Groupe — Décembre
  2026 » (ou l'unité filtrée), « Arrêté au 10/12 · 4 unités · comparé au budget et à 2025 »,
  interrupteur **Mois / Trimestre / Année** (segment actif en couleur d'action) encadré de
  ‹ › (période précédente ou suivante ; la période en cours est lue jusqu'à la veille), filtre
  d'unité, menu « Exports ▾ » (Actualiser, tableau complet en Excel ou en PDF, matrice jour ×
  unité de la période lue en Excel ou en PDF) et bouton
  principal **« Note du comité »** (PDF serveur d'une page). **L'essentiel** : quatre cartes
  — CA validé, GOPPAR, RevPAR, Trésorerie disponible (en jours) — avec la valeur, une ligne
  de détail (budget à date ; marge ; « Occ. × ADR » ; « de charges couvertes · DSO »), une
  **barre de cible** (piste grise, réalisé en couleur d'action — ambre ou rouge pour une
  trésorerie sous le seuil —, trait noir = cible, trait gris = N-1, échelle commune
  max × 1,15) et l'écart à la cible en vert ou rouge suivi de « · +x % vs N-1 ». Une donnée
  absente s'écrit « — » avec sa raison. **Atterrissage** : quatre barres verticales (Réalisé
  plein, Déjà réservé à 55 %, À capter en pointillé, Budget neutre bordé), montants dessous,
  puis « Atterrissage probable X (±y % vs budget) · rythme de réservation ±z % vs N-1 ».
  **Carte des unités** : une ligne par unité, colonnes CA, RevPAR, GOP, Cash, Saisie en vert,
  ambre ou rouge, info-bulles ; un clic ouvre la fenêtre de détail de l'unité. **Faits
  marquants** (cinq au plus, pastille de gravité) et **Décisions en attente de vous** (libellé,
  montant, bouton qui ouvre Trésorerie, Validations, Budget, Clôture ou Recettes ; une décision
  dont le profil ne peut pas ouvrir le module n'est pas proposée). **Sous la ligne de
  flottaison**, repliés par défaut : alertes de direction, indicateurs par domaine (deux jauges
  demi-cercle — réalisation du budget à date, taux d'encaissement — puis six sections de tuiles ;
  le taux d'encaissement est un indicateur de la section Trésorerie et une sous-ligne des tuiles
  CA validé et Encaissements), classement des unités (avec la colonne « Taux enc. ») (double-clic : détail), graphes de l'année, et **mix
  segments et canaux** (nuitées, part, variation de part en points vs N-1, CA hébergement,
  barre empilée, repère OTA). Le tableau complet suit la période du cockpit.
- **Cockpit DEC** : chargé à la première ouverture, puis sur « Actualiser » ; date par défaut :
  aujourd'hui (heure locale). Cinq tuiles de charge (recettes à valider, journées non
  clôturées, recettes rejetées, ordres de paiement avec leur montant, unités à surveiller),
  puis le tableau de santé des unités, puis les quatre files. Les journées manquantes
  consécutives s'écrivent en plage (« 29/11 → 08/12 (10 j) ») ; une échéance d'ordre de
  paiement déjà passée est en rouge. Les boutons « Ouvrir » mènent aux onglets Recettes,
  Clôture ou Trésorerie, si le profil peut les ouvrir (`CanOpenModule`).

**Animations (depuis le 2026-12-11, reprises de Hotel Metrics)** : à l'arrivée de nouvelles
données seulement (jamais au changement de thème ni au redimensionnement), et seulement si
Windows les autorise (« Afficher les animations », `SystemParameters.ClientAreaAnimation`) : les
chiffres-clés (tuiles directionnelles, cartes du cockpit, tuiles des sections) montent de 0 à
leur valeur en 0,7 s, chaque étape au format de l'écran (un « — » ne s'anime jamais) ; les
barres d'histogramme croissent depuis la base (0,5 s, 25 ms de décalage) ; la courbe principale
se trace de gauche à droite (0,6 s) ; les barres de cible du cockpit se remplissent (0,6 s), la
carte des unités apparaît en fondu ; l'arc des jauges se remplit (0,6 s). Courbe commune
cubique décélérante (`Controls/MotionPolicy.cs`, `Motion.cs`, `CountUp.cs`).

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
- **Dashboard PDG** (`v2`) : les faits **complets** du moteur KPI (`KpiFactLoader.LoadAsync` :
  en plus des faits d'exploitation, ordres de paiement, écritures et règles de rattachement
  des comptes, bulletins de paie, salariés, absences, mouvements de stock, satisfaction) sur la
  fenêtre lue et sur N-1 ; les faits d'exploitation de l'année de la période et de l'année
  précédente (graphes) ; les recettes Soumises et les clôtures de la période ; le seuil DSO
  actif de la bibliothèque KPI (défaut 60 jours). Unités : celles que le moteur charge,
  **restreintes au périmètre du compte**, puis au filtre. L'ancienne route lit toujours les
  recettes Validées et Soumises, encaissements, factures, réservations, chambres, clôtures et
  plans budgétaires, restreints au périmètre depuis le 2026-12-10.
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
| **Taux d'encaissement** (depuis le 2026-12-11, repris de Hotel Metrics) = mesure `COLLECTION_RATE` du moteur : encaissements **Confirmés** / CA **Validé** × 100, même fenêtre, même périmètre, mêmes faits que les tuiles ; sans CA validé : « — » (donnée manquante) ; comparé à J-7 / M-1 et N-1 ; colonne « Taux enc. » par unité | `FinanceKpiCalculator`, `CollectionRateRules.ToRatio` |
| Alerte « écart CA / encaissements » : \|CA validé − encaissements\| / CA validé **> 25 %** (taux < 75 % ou > 125 %), seulement si le taux est mesurable ; par unité, puis pour le périmètre (« Périmètre ») s'il compte plusieurs unités | `CollectionRateRules.IsGapAlert`, `BuildAlerts` (type 5) |
| Taux, colonne et alerte retenus sans `treasury.read` | `PilotageFigureAccess.Apply` |
| **Budget à date** (jauge « Réalisation du budget à date », rapport J-1) = CA validé de la fenêtre / objectif de la **même fenêtre** : pour chaque mois touché, objectif du mois × jours couverts / jours du mois (règle du cockpit) ; jamais l'objectif annuel ; sans plan approuvé : « — » | `PilotageBudgetToDate`, `GroupCockpitCalculator.BudgetToDate` |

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
| Périmètre (depuis le 2026-12-10) : unités, totaux, budgets et clôtures restreints au périmètre du compte | `GroupDashboardService.ScopeFacts` |

Le tableau ci-dessus décrit la première route, conservée. La route `v2`, celle de l'écran,
suit les règles suivantes. Calcul : `src/RaqmiSystem.Application/Pilotage/GroupOverviewCalculator.cs`
et `GroupOverviewFacts.cs` (fenêtres) ; lecture : `src/RaqmiSystem.Infrastructure/Pilotage/GroupOverviewService.cs` ;
droits : `PilotageFigureAccess.Apply(GroupOverviewResponse)` ; export : `GroupOverviewExporter.cs`.

| Règle | Où |
|---|---|
| Fenêtre lue = [du, au] si la période est passée ; une période en cours s'arrête à la **veille** (jour d'Alger) ; une période qui commence aujourd'hui ou plus tard se lit sur son premier jour | `GroupOverviewWindows.Analysis` |
| N-1 = la même fenêtre un an plus tôt (« à date » pour une période en cours) | `GroupOverviewWindows.PreviousYear` |
| Budget : objectif des **mois entiers** touchés par la fenêtre ; temps écoulé = jours lus / jours de ces mois | `GroupOverviewWindows.BudgetBase`, `GroupBudgetElapsed` |
| Chaque indicateur est celui du moteur KPI (mêmes définitions que la bibliothèque et le tableau directionnel), calculé sur les faits du périmètre **découpés à la fenêtre** (le moteur additionne ce qu'on lui donne) | `Measure`, `ScopeTo` |
| CA validé et catégories = recettes Validées (`DirectionalDashboardCalculator.ValidatedRevenue`) ; part = catégorie / CA ; recettes Soumises en indicateur provisoire | `BuildActivity` |
| Valeur absente : `null` et qualité « Donnée manquante » avec la raison du moteur, jamais 0 ; journées sans recette validée : qualité « Partielle » | `Calculate` |
| Indicateurs sans unité (décaissements, flux net, sorties engagées, GOP, EBE, marges, GOPPAR) : calculés pour un compte **global sans filtre** seulement ; sinon « Sans objet », raison donnée | `GroupOnlyCodes` |
| Sorties engagées à 7, 30 et 90 jours **à partir d'aujourd'hui** (horizons du moteur), sans N-1 | `ProjectionCodes` |
| Unités : CA validé, part, N-1, occupation, ADR, RevPAR, TRevPAR, budget, encaissements, jours non clôturés ; tri CA décroissant puis code | `BuildUnitRows` |
| Mois de l'année de « au » : CA validé, N-1, objectif du mois, occupation et N-1 ; le mois en cours s'arrête à la veille (`IsPartial`), un mois sans recette validée est un trou | `BuildMonths` |
| Alerte Attention : jours non clôturés (unités actives) ; factures Émises de plus de 60 jours à la fin de la fenêtre | `BuildAlerts` |
| Alerte Info : recettes Soumises de la période depuis **plus de** 48 h | `BuildAlerts` |
| Alerte Attention : budget réalisé < temps écoulé − 10 points (groupe et unités) | `BudgetLagThresholdPoints` |
| Alerte Attention : CA validé en baisse de plus de 15 % sur N-1 (groupe et unités) | `RevenueDeclineThresholdPercent` |
| Alerte Attention : DSO au-dessus du seuil critique actif de la bibliothèque (60 jours par défaut) | `DsoThresholdDays` |
| Alerte Attention (global seulement) : sorties engagées à 30 jours > encaissements attendus = encaissements de la fenêtre / jours × 30 | `BuildAlerts` |
| Taux d'encaissement (depuis le 2026-12-11) : indicateur `COLLECTION_RATE` de la section Trésorerie (source trésorerie), colonne « Taux enc. » du classement ; alerte Attention « écart CA / encaissements > 25 % » par unité et pour le périmètre (type 8), mêmes règles que le tableau directionnel ; jauges « Réalisation du budget à date » (budget de la période lue, prorata des jours) et « Taux d'encaissement » en tête des indicateurs par domaine | `CollectionRateRules`, `PilotageBudgetToDate` |
| Droits : exploitation (CA, hébergement, budget) sous `dashboard.read` ; trésorerie (`treasury.read`), créances (`receivables.read`), comptabilité (`accounting.read`), RH (`hr.read`), stocks (`inventory.read`), CRM (`crm.read`) : sans le droit, valeur retirée, section masquée si vide, alertes correspondantes retirées, encaissements par unité retirés — à l'écran **et** dans l'export | `PilotageFigureAccess.Apply` |
| Filtre ou détail hors périmètre : 403 (filtre de route) ; unité inconnue : 404 ; bornes absentes, illisibles, inversées, ou plus de 366 jours : 400 ; format d'export autre que xlsx / pdf : 400 | `PilotageEndpoints`, `GroupOverviewService` |

### Matrice jour × unité et rapport quotidien J-1 (depuis le 2026-12-11)

Repris de Hotel Metrics (page 2 du rapport PDF et export Excel ; « Rapport quotidien des
performances consolidées ») avec les règles de Raqmi. Calcul : `Application/Pilotage/DailyMatrix.cs`,
`DailyReport.cs` ; lecture : `Infrastructure/Pilotage/DailyMatrixService.cs` ; rendu :
`DailyPilotageExporter.cs`.

| Règle | Où |
|---|---|
| Matrice : une ligne par jour de la période ; pour chaque unité du périmètre, CA **Validé** et encaissements **Confirmés** du jour ; colonnes TOTAL et ligne TOTAL | `DailyMatrixBuilder` |
| Deux lectures séparées (recettes Validées, encaissements Confirmés), projetées puis additionnées en mémoire : aucune jointure ne multiplie les encaissements (défaut relevé dans Hotel Metrics) | `DailyMatrixService` |
| Case sans recette validée (ou sans encaissement confirmé) : « — » avec légende, jamais 0 ; un total ne vaut « — » que si toutes ses cases sont vides | `DailyMatrixBuilder.Sum` |
| Période par défaut : du 1er du mois de la veille à la veille (jour d'Alger) ; plus de 366 jours, bornes inversées ou illisibles : 400 | `DailyMatrixWindows` |
| Unités : actives, plus les désactivées portant une recette validée de la période ; périmètre du compte ; filtre hors périmètre : 403 | `DailyMatrixService`, `UnitScopeEndpointFilter` |
| Sans `treasury.read` : colonnes d'encaissement omises, mention en tête | `PilotageFigureAccess.Apply(DailyMatrixResponse)` |
| Rapport J-1 : date par défaut la veille (Alger) ; composé des trois lectures du tableau directionnel (jour, mois à date, année à date), **chacune filtrée par droits avant composition** : aucune définition propre | `DailyReportBuilder`, `PilotageEndpoints` |
| Chiffres du jour (CA validé, encaissements, taux d'encaissement, occupation, ADR, RevPAR) face à J-7 et N-1 ; écart relatif pour un montant, en points pour un taux | `DailyReportBuilder.FromTile` |
| Cumuls mois à date et année à date face au **budget à date** de la même fenêtre (jamais l'objectif annuel) et à N-1 ; synthèse par unité (saisie de J-1, CA du jour, cumul du mois, réalisation du mois, encaissements et taux du mois) ; alertes du jour | `DailyReportBuilder.Cumulate` |
| Une page A4 paysage, toujours : contenu mis à l'échelle, au plus 18 unités et 8 alertes (les suivantes sont comptées) | `DailyPilotageExporter.MaxReportUnitRows`, `MaxReportAlerts` |

#### Cockpit du PDG (haut de l'écran, depuis le 2026-12-11)

Calcul : `src/RaqmiSystem.Application/Pilotage/GroupCockpitCalculator.cs` (constantes publiques
citées ci-dessous), fenêtres et faits : `GroupCockpitFacts.cs` ; lecture :
`src/RaqmiSystem.Infrastructure/Pilotage/GroupCockpitService.cs` ; droits :
`PilotageFigureAccess.Apply(GroupCockpitResponse)` ; note du comité :
`GroupCockpitNoteExporter.cs` ; mise en forme commune : `CockpitFormat.cs`.

| Règle | Où |
|---|---|
| Période = mois, trimestre ou année **civils** contenant la date de référence (défaut : la veille, jour d'Alger) ; lue jusqu'à la veille si elle est en cours ; N-1 = mêmes jours un an plus tôt | `GroupCockpitWindows.Period`, `GroupOverviewWindows` |
| `period` absent = mois ; `month`/`mois`, `quarter`/`trimestre`, `year`/`annee` ; autre valeur ou date illisible : 400 ; unité inconnue : 404 ; hors périmètre : 403 | `PilotageEndpoints.TryParseCockpitQuery` |
| **Budget à date** = pour chaque mois touché, objectif du mois (plans **figés**) × jours lus de ce mois / jours du mois | `BudgetToDate` |
| CA validé : recettes Validées de la fenêtre ; cible = budget à date ; trait gris = CA validé N-1 | `Calculate` |
| GOPPAR : moteur KPI (GOP / chambres disponibles), groupe seulement (compte global sans filtre) ; « donnée manquante » si des comptes sont rattachés mais aucune écriture comptabilisée dans la fenêtre ; cible = **valeur cible** du seuil GOPPAR actif de la bibliothèque KPI (aucune cible sinon) ; ligne « marge » = marge d'exploitation | `Calculate` |
| RevPAR : moteur KPI ; cible = budget hébergement à date / chambres disponibles de la fenêtre ; ligne « Occ. × ADR » | `Calculate` |
| Barres : échelle = max(réalisé, cible, N-1) × 1,15 ; vert si écart à la cible ≥ 0, rouge sinon | `Scale`, `ScaleHeadroom` |
| **Trésorerie disponible en jours** = solde des comptes de classe 5 (hors 58, virements internes) à la fin de la fenêtre / (charges de classe 6 hors 68 des **90 jours** finissant à cette date / 90), écritures comptabilisées seulement ; groupe seulement ; manquante sans ligne de classe 5 ou sans charge ; cible = seuil configurable (`Pilotage:Cockpit:CashCoverageTargetDays`, **60 j** par défaut) ; vert au-dessus, ambre en dessous, rouge si le solde est négatif ; DSO du groupe en ligne de détail | `CashDays`, `GroupCockpitOptions` |
| **Réalisé** = CA validé de la fenêtre | `BuildLanding` |
| **Déjà réservé** (hébergement seul) = nuits restantes de la période (d'aujourd'hui à la fin) des réservations fermes **à leur tarif figé** : confirmées, garanties, arrivées, parties, no-show, ou annulées **après** l'instant de lecture ; options et demandes exclues | `OnTheBooks` |
| **Rythme** (run-rate) = somme, par unité, du CA validé des **28 derniers jours** lus / nombre de journées validées de l'unité | `RunRate`, `GroupCockpitWindows.RunRate` |
| **À capter** = max(0, rythme × jours restants − déjà réservé) ; **atterrissage** = réalisé + déjà réservé + à capter ; budget = objectif des mois **entiers** de la période ; période close : atterrissage = réalisé | `BuildLanding` |
| **Rythme de réservation** = (déjà réservé aujourd'hui − déjà réservé il y a un an pour les mêmes nuits un an plus tôt, avec les réservations alors prises et pas encore annulées) / ce dernier × 100 ; « — » sans réservation N-1 | `BuildLanding` |
| Carte, CA et RevPAR : écart au budget à date ≥ 0 % vert ; de 0 à −10 % (inclus) ambre ; sous −10 % rouge | `HeatTone`, `HeatGoodFloorPercent`, `HeatWatchFloorPercent` |
| Carte, Cash = DSO de l'unité : ≤ seuil DSO vert ; ≤ 1,5 × seuil ambre ; au-delà rouge | `DsoWatchFactor` |
| Carte, Saisie = journées passées de la période non clôturées : 0 « ok » vert ; 1 à 2 ambre ; 3 et plus rouge | `EntryWatchMaxDays` |
| Carte, GOP : « — » partout (les écritures ne portent pas d'unité), raison en info-bulle | `GopNotAttributable` |
| Mix : nuits de la fenêtre (et de la fenêtre N-1) des réservations qui bloquent la chambre, par segment et par canal (« Non renseigné » sans code) ; part = nuitées / total ; variation en points vs N-1 ; **OTA** = code commençant par « OTA » ou contenant BOOKING, EXPEDIA, AIRBNB, AGODA, HOTELS, TRIP | `BuildMix`, `IsOta` |
| Faits marquants, règles (ordre de départage) : 1. pire écart d'unité au budget, avec son ADR vs N-1 (critique sous −10 %, attention sous 0 %, sinon information nommant l'unité en tête) ; 2. part OTA vs N-1 (attention à +5 points ou plus) ; 3. créances de plus de 90 jours de l'unité la plus exposée (critique si son DSO dépasse le seuil) ; 4. rythme de réservation (attention à −10 % ou pire), unité la plus faible ; 5. atterrissage vs budget (critique sous −10 %, attention sous 0 %) | `BuildHighlights` |
| Classement : gravité décroissante puis ordre des règles ; **cinq au plus** ; les phrases sont déterministes (aucun hasard, aucune date de calcul) | `MaxHighlights` |
| Décisions : ordres de paiement en brouillon au-dessus du seuil (`PaymentOrderApprovalThreshold`, **1 000 000 DA** par défaut ; groupe seulement) → « Approuver » (Trésorerie) ; demandes de validation en cours (groupe seulement) → « Ouvrir » (Validations) ; budgets en brouillon du périmètre → « Examiner » (Budget) ; recettes soumises depuis plus de 48 h → « Valider » (Recettes) ; journées non clôturées par unité → « Relancer » (Clôture) | `BuildDecisions` |
| Droits : GOPPAR retenu sans `accounting.read` ; trésorerie en jours sans `treasury.read` **et** `accounting.read` ; DSO et colonne Cash sans `receivables.read` ; faits marquants filtrés par module source ; décisions « ordres de paiement » sans trésorerie, « budgets » sans `budget.read`, « validations » sans `approvals.read` ; même filtre pour la note du comité. Le poste masque en plus une décision dont il ne peut pas ouvrir le module | `PilotageFigureAccess.Apply`, `GroupDashboardView` |
| Note du comité : A4 paysage, une seule page (contenu réduit pour tenir : 14 unités et 8 décisions au plus), titre, quatre cartes avec barres, atterrissage, carte des unités, faits marquants, décisions ; nom `note-comite-{mois\|trimestre\|annee}-{date}[-unité].pdf` | `GroupCockpitNoteExporter` |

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
2. **Corrigé le 2026-12-10 pour le tableau directionnel et le PDG** : périmètre et filtre
   d'unité. Les routes `pilotage/directional-dashboard` et `pilotage/group-dashboard/v2` (et
   leurs détails et exports) ne lisent que les unités du périmètre du compte ; un
   `hotelUnitCode` hors périmètre est refusé (403) ; les routes `revenue/daily/dashboard` et
   `pilotage/group-dashboard` (première version) sont filtrées au périmètre elles aussi
   (`DirectionalDashboardEndpointTests`, `GroupOverviewEndpointTests`). **Reste** : le cockpit
   DEC rend toujours toutes les unités à un compte restreint (`docs/security.md`, limite 1).
3. **Corrigé le 2026-12-10 pour le PDG** : `dashboard.read` n'ouvre plus, sur le PDG, les
   chiffres des autres modules. Sans `treasury.read`, `receivables.read`, `accounting.read`,
   `hr.read`, `inventory.read` ou `crm.read`, les indicateurs de ce module sont retirés (écran
   et export), la section disparaît si elle est vide. La première route `group-dashboard`
   retient encaissements et encours de la même façon. **Reste** : le cockpit liste les ordres
   de paiement (bénéficiaire, montant, compte bancaire) à tout porteur de `dashboard.read`.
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
9. **Export : corrigé le 2026-12-10 pour le tableau directionnel et le PDG** (xlsx et PDF rendus
   par le serveur, mêmes droits et même périmètre que l'écran). **Reste** : ni export pour le
   cockpit, ni rafraîchissement automatique ; les boutons « Ouvrir » du cockpit ouvrent
   l'onglet du module, pas l'élément concerné (le détail d'unité du tableau directionnel, lui,
   ouvre Recettes sur l'unité et la date). Les exports reprennent les chiffres et les tableaux
   (dont les mois pour le PDG), pas les graphes.
10. **Le budget du PDG reste au mois entier.** Un mois entamé compte pour son objectif complet
    (choix assumé : découper au jour inventerait une saisonnalité que personne n'a budgétée).
    Depuis le 2026-12-10, le PDG le compare au **temps écoulé** (alerte « budget en retard »
    au-delà de 10 points d'écart) et l'écran énonce la part écoulée ; pour lire le budget sans
    cette nuance, la période « Mois précédent » reste la lecture juste.
11. **Tableau directionnel : historique et budget.** Comme partout, unités et chambres actuelles
    s'appliquent au passé (limite 7) ; le budget du mois reste l'objectif du mois entier
    (limite 10), l'écran le dit tant que le mois n'est pas fini. La comparaison « Année à date »
    est la période précédente de même longueur (pas J-7), énoncée sur l'écran et dans l'export.
    L'export reprend les tuiles, les alertes et la grille, pas les courbes.

12. **PDG : ce que le moteur ne sait pas encore faire.** Le GOP, l'EBE et les marges restent
    « Donnée manquante » tant que les comptes ne sont pas rattachés (bibliothèque KPI) ; ils ne
    se calculent pas par unité (les écritures ne portent pas d'unité), d'où l'absence de
    colonne GOP au classement. Les sorties engagées se lisent à 7, 30 et 90 jours (horizons du
    moteur), pas à 60. Décaissements, flux net et sorties engagées ne sont visibles qu'à un
    compte global sans filtre. Le coût matière (restauration) exige des mouvements de stock
    catégorisés ; la satisfaction, des enquêtes saisies.

13. **Cockpit du PDG : ce qui reste approché.** Le *déjà réservé* ne couvre que l'hébergement
    (tarifs figés des réservations) ; restauration et autres ventes à venir passent par le
    rythme. Le *rythme de réservation* compare aux réservations prises un an plus tôt : il
    reste « — » tant que la base n'a pas un an de réservations datées (cas du jeu de
    démonstration, dont les réservations sont toutes créées le jour du jeu). Le GOPPAR et la
    trésorerie en jours sont des chiffres du groupe (comptabilité sans unité), d'où le « — » de
    la colonne GOP et la colonne Cash lue sur le DSO de l'unité. La trésorerie disponible est
    lue dans la comptabilité (classe 5), pas dans les relevés bancaires : un compte bancaire non
    comptabilisé n'y entre pas. Le budget est un budget de **produits** : le GOPPAR n'a pour cible
    que l'objectif saisi dans la bibliothèque KPI. Le mix compte les nuits des réservations qui
    bloquent la chambre, y compris celles dont l'arrivée n'a pas été enregistrée.
## Preuves

### Tableau de bord directionnel : `DashboardTabItem`

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Revenue`, `src/RaqmiSystem.Domain/Kpi` (moteur réutilisé) |
| Application | `src/RaqmiSystem.Application/Pilotage/DirectionalDashboardCalculator.cs`, `DirectionalPeriod.cs`, `DirectionalDashboardResponse.cs`, `PilotageFigureAccess.cs`, `CollectionRateRules.cs`, `DailyMatrix.cs`, `DailyReport.cs` |
| Infrastructure | `src/RaqmiSystem.Infrastructure/Pilotage/DirectionalDashboardService.cs`, `DirectionalDashboardExporter.cs`, `SimpleXlsxWriter.cs`, `Kpi/KpiFactLoader.cs` (`LoadOperatingAsync`), `DailyMatrixService.cs`, `DailyPilotageExporter.cs` |
| API | `src/RaqmiSystem.Api/Endpoints/PilotageEndpoints.cs` (`MapDirectionalDashboardEndpoints`, `MapDailyPilotageEndpoints`), `RevenueEndpoints.cs` (route historique, périmètre) |
| PostgreSQL | aucune table, aucune migration ; lectures prouvées sur PostgreSQL : `tests/RaqmiSystem.Tests/Postgres/PostgresDirectionalDashboardTests.cs`, `PostgresDailyMatrixTests.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/DirectionalDashboardView.xaml`, `Views/DirectionalUnitDetailWindow.xaml`, `Controls/TrendChart.cs`, `Api/RaqmiApiClient.Pilotage.Directional.cs`, `Api/RaqmiApiClient.Pilotage.Daily.cs`, `Controls/HalfGauge.cs`, `Controls/CountUp.cs`, `Controls/Motion.cs` |
| Tests | `tests/RaqmiSystem.Tests/DirectionalDashboardCalculatorTests.cs`, `tests/RaqmiSystem.Tests/DirectionalDashboardEndpointTests.cs`, `tests/RaqmiSystem.Tests/HomeProjectionTests.cs`, `tests/RaqmiSystem.Tests/UnitDashboardTests.cs`, `DailyPilotageBuilderTests.cs`, `DailyPilotageEndpointTests.cs`, `DashboardMotionAndGaugeTests.cs` |

`DirectionalDashboardCalculatorTests` couvre les fenêtres des trois périodes, la lecture du
paramètre `period`, chaque tuile contre le moteur KPI, N-1, le CA manquant ou partiel, les faits
hors périmètre ignorés, la ligne d'unité et son budget, les quatre alertes, les séries de
30 jours, le détail d'unité et le masquage des chiffres trésorerie / créances.
`DirectionalDashboardEndpointTests` couvre la route sur SQLite : compte global, compte restreint
(ne voit que son unité ; 403 sur le filtre, le détail et l'export d'une autre unité ; route
historique filtrée), détail par catégorie, 404, 400 sur date / période / format, 403 sans
`dashboard.read`, date par défaut, export xlsx (classeur lisible) et PDF.
Depuis le 2026-12-11 : taux d'encaissement (périmètre, unités, J-7, alerte unité et périmètre,
retenue sans trésorerie, seuil strict de 25 %) et budget à date dans
`DirectionalDashboardCalculatorTests` ; matrice (cases vides, totaux, fenêtre, retenue,
exports) et rapport J-1 (composition, une page même avec 40 unités et 30 alertes) dans
`DailyPilotageBuilderTests` ; routes (droits, périmètre, 400, types de contenu, une page) dans
`DailyPilotageEndpointTests` ; géométrie et teintes des jauges, compteur, politique
d'animation dans `DashboardMotionAndGaugeTests` (fichiers purs du client liés au projet de test).

### Dashboard PDG : `GroupDashboardTabItem`

| Preuve | Chemin |
|---|---|
| Domain | n/a : agrégation pure en lecture ; règles portées par `GroupOverviewCalculator` et le moteur KPI (Application), sans entité propre |
| Application | `src/RaqmiSystem.Application/Pilotage/GroupOverviewCalculator.cs`, `GroupOverviewFacts.cs`, `GroupOverviewResponse.cs`, `IGroupOverviewService.cs`, `PilotageFigureAccess.cs`, `GroupDashboardCalculator.cs` (première route) ; cockpit : `GroupCockpitCalculator.cs`, `GroupCockpitFacts.cs`, `GroupCockpitResponse.cs`, `IGroupCockpitService.cs`, `CockpitFormat.cs` |
| Infrastructure | `src/RaqmiSystem.Infrastructure/Pilotage/GroupOverviewService.cs`, `GroupOverviewExporter.cs`, `GroupDashboardService.cs`, `Kpi/KpiFactLoader.cs` (`LoadAsync`) ; cockpit : `GroupCockpitService.cs`, `GroupCockpitNoteExporter.cs` |
| API | `src/RaqmiSystem.Api/Endpoints/PilotageEndpoints.cs` (`MapGroupOverviewEndpoints`, `MapGroupCockpitEndpoints`) |
| PostgreSQL | `tests/RaqmiSystem.Tests/Postgres/PostgresGroupOverviewTests.cs` : lecture complète (faits du moteur, recettes soumises, clôtures, seuil DSO) traduite par Npgsql, périmètre et première route ; aucune table, aucune migration ; `PostgresGroupCockpitTests.cs` : lignes de budget figées, brouillons, réservations des deux périodes (segment, canal, tarifs figés), position de trésorerie (classes 5 et 6), ordres en brouillon, seuils, dans le périmètre |
| Desktop | `src/RaqmiSystem.Desktop/Views/GroupDashboardView.xaml`, `Views/GroupSectionsPanel.xaml`, `Views/GroupUnitDetailWindow.xaml`, `Controls/ColumnChart.cs`, `Api/RaqmiApiClient.Pilotage.Group.cs` |
| Tests | `tests/RaqmiSystem.Tests/GroupOverviewCalculatorTests.cs`, `tests/RaqmiSystem.Tests/GroupOverviewEndpointTests.cs`, `tests/RaqmiSystem.Tests/GroupDashboardCalculatorTests.cs`, `tests/RaqmiSystem.Tests/PilotageGroupEndpointTests.cs`, `tests/RaqmiSystem.Tests/GroupCockpitCalculatorTests.cs`, `tests/RaqmiSystem.Tests/GroupCockpitEndpointTests.cs` |

`GroupOverviewCalculatorTests` couvre les fenêtres (période passée, en cours, à venir), le
temps écoulé du budget, chaque section contre le moteur KPI (catégories et parts, hébergement,
trésorerie et créances, rentabilité avec et sans rattachement des comptes, RH, clients), N-1,
la donnée manquante ou partielle, les recettes hors fenêtre écartées, les faits hors périmètre
ignorés, les indicateurs du groupe « sans objet » pour un compte restreint, le classement des
unités, les séries mensuelles, les sept alertes et le retrait des chiffres non lisibles.
`GroupOverviewEndpointTests` couvre la route sur SQLite : compte global, compte restreint (ne
voit ni les unités ni les totaux des autres ; 403 sur le filtre, le détail et l'export d'une
autre unité ; première route filtrée), sections retenues sans `treasury.read` et
`receivables.read` (écran et export), 400 sur les bornes et le format, 404 sur une unité
inconnue, 403 sans `dashboard.read`, export xlsx (classeur lisible) et PDF. Les tests de la
première route (`GroupDashboardCalculatorTests`, `PilotageGroupEndpointTests`) restent verts.

`GroupCockpitCalculatorTests` (43 cas) couvre les fenêtres Mois / Trimestre / Année et les jours
restants, le budget à date proratisé, chaque carte (valeur, cible, N-1, échelle, teinte,
données manquantes motivées, unité sans budget figé), GOPPAR et trésorerie « groupe seulement »
pour un compte restreint, la trésorerie en jours (seuil configurable, absences), l'atterrissage
(déjà réservé ferme avec annulation postérieure, options et demandes exclues, rythme 28 jours,
« à capter » jamais négatif, période close, budget du trimestre), le rythme de réservation contre
les livres d'il y a un an, les seuils de la carte (tableau de cas), Cash et Saisie, le mix et la
règle OTA, chaque fait marquant, leur classement et la limite de cinq, les décisions et le seuil
des ordres de paiement, le retrait des chiffres sans droit, la mise en forme. `GroupCockpitEndpointTests`
couvre les deux routes sur SQLite : compte global, compte restreint (ni les unités, ni les totaux,
ni les décisions d'un autre ; 403 sur le filtre et sur la note d'une autre unité), chiffres
retenus sans droits, 400 sur la période et la date, mois par défaut, 404, 403 sans
`dashboard.read`, note PDF d'**une seule page** (PdfPig) contenant les blocs, note restreinte
sans l'autre unité.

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
