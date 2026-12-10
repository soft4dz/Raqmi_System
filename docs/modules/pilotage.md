# Pilotage : tableau de bord, dashboard PDG et cockpit DEC (modules 24, 24.2 et 24.4)

## Objectif

Trois écrans de **lecture** pour la direction, sous la même permission `dashboard.read`. Le
**tableau de bord (unité)** montre, pour une date, où en est la saisie des recettes de chaque
unité. Le **dashboard PDG** consolide le groupe sur une période et la compare à la même période
N-1. Le **cockpit DEC** liste ce qui attend une action ce jour-là. Aucun des trois n'écrit, ne
possède de table ni n'exporte : ils relisent les modules recettes, clôture, trésorerie,
facturation, hébergement et budget.

Écrans :

- onglet `DashboardTabItem` (« Tableau de bord (unité) », ordre 24), inline dans
  `src/RaqmiSystem.Desktop/MainWindow.xaml` (code dans `MainWindow.xaml.cs`) ;
- onglet `GroupDashboardTabItem` (« Tableau de bord PDG », ordre 24.2), vue
  `src/RaqmiSystem.Desktop/Views/GroupDashboardView.xaml` ;
- onglet `DecCockpitTabItem` (« Cockpit DEC », ordre 24.4), vue
  `src/RaqmiSystem.Desktop/Views/DecCockpitView.xaml`.

La bibliothèque d'indicateurs (`/api/v1/kpis`) est un écran distinct, décrit dans
`docs/modules/bibliotheque-kpi.md`. Les trois écrans ci-dessous ne passent pas par le moteur KPI.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Tableau (unité) : saisie des recettes d'une date | `GET revenue/daily/dashboard?date=` | `dashboard.read` |
| Dashboard PDG : groupe sur une période, comparé à N-1 | `GET pilotage/group-dashboard?from=&to=` | `dashboard.read` |
| Cockpit DEC : files de travail et santé des unités | `GET pilotage/dec-cockpit?date=` | `dashboard.read` |

Rôles du jeu de sécurité : `dashboard.read` est semée pour `direction`, `exploitation.control`,
`unit.manager` et `reader` ; `system.administrator` la reçoit avec toutes les clés
(`Infrastructure/Security/SecuritySeeder.cs`). La politique accepte aussi la clé cible
`pilotage.dashboard.read` (`PermissionRegistry.AcceptedClaims`). Sans ce droit, les trois
onglets sont fermés (`ApplyModuleAccess`, `MainWindow.Navigation.cs`).

Ce que fait le poste :

- **Tableau (unité)** : chargé à la connexion si le profil a `dashboard.read`, puis sur
  « Actualiser ». Date par défaut : **la veille** (heure locale), la journée que les unités
  saisissent ; les boutons ‹ et › changent de jour et rechargent aussitôt. Le bandeau montre
  le **réalisé (validé)** et le **provisoire (soumis)** ; le volume saisi tous statuts n'est plus
  qu'en info-bulle. L'état de saisie de chaque unité est une pastille colorée.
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

Mon Espace réutilise deux de ces routes : `revenue/daily/dashboard` sur la veille et
`pilotage/dec-cockpit` sur le jour (`Views/WorkQueuesView.xaml.cs`).

## Données et cycle de vie

Aucune table, aucune migration, aucune entité propre. Sources lues :

- **Tableau (unité)** : toutes les recettes de la date (table `exploitation.daily_revenues`) ;
  les unités actives, plus les unités désactivées qui ont une recette à cette date.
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

### Tableau de bord (unité)

Calcul : `src/RaqmiSystem.Application/Revenue/UnitDashboardCalculator.cs` (`Build`).

| Règle | Où |
|---|---|
| Une ligne par unité, triée par ordre d'affichage puis nom ; sans recette : « Non saisi » | `UnitDashboardCalculator.Build` |
| « Avec saisie » = unités ayant une recette à la date, **quel que soit son statut** | idem |
| « En attente de validation » = recettes au statut Soumise | idem |
| « Réalisé » (`ValidatedTotal`) = recettes Validées de la date ; « Provisoire » (`SubmittedTotal`) = recettes Soumises | idem |
| `GrandTotal` = volume saisi, **tous statuts** (Brouillon et Rejetée compris) : en info-bulle seulement | idem |
| Une unité désactivée reste listée si elle a une recette à la date | `DailyRevenueService.GetUnitDashboardAsync` |
| Sans `date`, l'API prend la date UTC du jour ; date illisible : 400 | `RevenueEndpoints.TryParseBusinessDate` |
| Aucune unité active : grille vide, « Aucune donnée pour cette date » | `MainWindow.xaml` |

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

1. **Corrigé le 2026-12-10 pour l'écran** : le tableau (unité) n'affiche plus de « Total
   consolidé » mêlant brouillons et rejetées ; il montre le réalisé (validé) et le provisoire
   (soumis), le volume tous statuts restant en info-bulle. **Reste** : la carte « Recettes
   d'hier » de Mon Espace lit toujours `GrandTotal` (`HomeProjection`, case
   `revenue-yesterday`).
2. **Aucun filtre ni périmètre d'unité.** Les trois routes rendent toutes les unités, même à un
   compte restreint : le filtre de périmètre ne lit que `hotelUnitCode`, absent ici
   (`docs/security.md`, limite 1). La carte du module 24 annonce « par période et unité » ;
   l'écran livré porte sur une seule date, sans filtre d'unité.
3. **`dashboard.read` ouvre des chiffres d'autres modules.** Le PDG montre encaissements et
   encours ; le cockpit liste les ordres de paiement (bénéficiaire, montant, compte bancaire).
   Or `reader` et `unit.manager` n'ont pas `treasury.read`, et `unit.manager` n'a pas
   `receivables.read`. La bibliothèque KPI, elle, filtre par permission source.
4. **Corrigé le 2026-12-07** : le PDG ne compte plus les demandes (`Inquiry`) comme occupées. Le
   calculateur reprend `ReservationStatuses.Blocks`, la définition de l'hébergement, et la requête
   écarte aussi les demandes (`GroupDashboardCalculatorTests`, `PilotageGroupEndpointTests`).
5. **Corrigé le 2026-12-10** : le cockpit comptait tous les séjours sans chambre comme une
   seule chambre (`Select(RoomId).Distinct()`). Il compte désormais un par séjour non affecté,
   comme l'hébergement et le PDG (`DecCockpitCalculatorTests`).
6. **Corrigé (P1-12, commit `5e08771`)** : « aujourd'hui » est le jour d'Alger
   (`BusinessClock`) pour la date par défaut des deux routes à date et pour la borne des jours
   non clôturés du PDG. Le poste envoie toujours sa date locale au tableau (unité) et au cockpit.
7. **Pas d'historique des référentiels.** Les unités et chambres actuelles s'appliquent au
   passé : une unité créée après une date y paraît « Non saisi » ; le N-1 du PDG utilise les
   chambres et les statuts de facture d'aujourd'hui.
8. **Une date passée ne reconstitue pas le cockpit.** Les files Soumises, Rejetées et Brouillons
   sont celles du moment de l'appel ; seuls le retard de clôture et la santé suivent la date.
9. **Ni export, ni impression, ni rafraîchissement automatique.** Les boutons « Ouvrir » du
   cockpit ouvrent l'onglet du module, pas l'élément concerné.
10. **Le budget du PDG reste au mois entier.** Un mois entamé compte pour son objectif complet
    (choix assumé du calculateur : découper au jour inventerait une saisonnalité que personne
    n'a budgétée). L'écran l'énonce au-dessus du tableau quand la période n'est pas finie ;
    pour comparer au budget, la période « Mois précédent » est la lecture juste.

## Preuves

### Tableau de bord (unité) : `DashboardTabItem`

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Revenue` |
| Application | `src/RaqmiSystem.Application/Revenue`, `src/RaqmiSystem.Infrastructure/Revenue` |
| API | `src/RaqmiSystem.Api/Endpoints/RevenueEndpoints.cs` |
| PostgreSQL | n/a : agrégation en lecture des recettes journalières (`exploitation.daily_revenues`) ; aucune table propre, aucune migration |
| Desktop | `src/RaqmiSystem.Desktop/MainWindow.xaml` |
| Tests | `tests/RaqmiSystem.Tests/UnitDashboardTests.cs`, `tests/RaqmiSystem.Tests/RevenueSummaryServiceTests.cs` |

`UnitDashboardTests` couvre le calculateur : unités manquantes, brouillon, soumise et validée,
aucune saisie, catégories libres, tri. `RevenueSummaryServiceTests` couvre le résumé par
catégorie de `GET revenue/daily/summary`, pas ce tableau. Rien ne teste la route,
l'élargissement aux unités désactivées ni la date par défaut.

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
