# Tarifs & conventions (module 14.5)

## Objectif

Tenir, par unité hôtelière, les **plans tarifaires**, leurs **périodes de prix** par type de
chambre et les **conventions** négociées avec les clients, puis en déduire le **prix d'une nuit**.
Le PMS appelle cette résolution nuit par nuit à chaque recherche et à chaque vente, et fige le prix
dans le dossier (`docs/modules/pms-hebergement.md`, § 4.1). Le module ne distribue rien : ni
channel manager, ni moteur de réservation, ni promotions ; le yield est appliqué par le PMS.

Écran : onglet `TariffsTabItem` (« Tarifs & conventions »), vue `Views/TariffsView.xaml`.

## Ce qui est livré

| Fonction | Route (`/api/v1/tariffs/...`) | Permission |
|---|---|---|
| Liste des plans (filtre unité, inactifs) | `GET plans?hotelUnitCode=&includeInactive=` | `tariffs.read` |
| Détail d'un plan | `GET plans/{code}` | `tariffs.read` |
| Création d'un plan | `POST plans` | `tariffs.write` |
| Modification du libellé | `PUT plans/{code}` | `tariffs.write` |
| Désignation du plan par défaut de l'unité | `POST plans/{code}/set-default` | `tariffs.write` |
| Activation / désactivation d'un plan | `POST plans/{code}/activate`, `.../deactivate` | `tariffs.write` |
| Périodes d'un plan (filtre type de chambre) | `GET plans/{code}/periods?roomTypeCode=` | `tariffs.read` |
| Ajout, modification, suppression d'une période | `POST plans/{code}/periods`, `PUT` / `DELETE .../{periodId}` | `tariffs.write` |
| Conventions : liste, détail | `GET conventions?customerCode=&includeInactive=`, `GET conventions/{id}` | `tariffs.read` |
| Conventions : création, modification | `POST conventions`, `PUT conventions/{id}` | `tariffs.write` |
| Conventions : activation / désactivation | `POST conventions/{id}/activate`, `.../deactivate` | `tariffs.write` |
| Test de résolution d'une nuit (lecture seule) | `GET resolve?hotelUnitCode=&roomTypeCode=&night=&customerCode=` | `tariffs.read` |

Rôles du jeu de sécurité (`SecuritySeeder`) : `tariffs.read` va à `direction`,
`exploitation.control`, `unit.manager` et `reader` ; `tariffs.write` à `exploitation.control` et
`unit.manager` ; `system.administrator` reçoit tout. `cashier` et `reception` n'ont aucun des deux.

L'écran couvre les plans (création, libellé, défaut, activation), les périodes (ajout et
suppression), les conventions (création, modification, activation) et le test de résolution.

## Données et cycle de vie

Schéma `tariffs` (migrations `WaveHotel`, puis `WaveHotelHardening` pour les index) :

- `rate_plans` : code **unique dans tout le groupe**, unité (clé étrangère), libellé, drapeaux
  `is_default` et `is_active` ;
- `rate_periods` : plan, code de type de chambre **sans clé étrangère**, dates `du`/`au`
  incluses, prix de la nuit `numeric(18,2)` ;
- `customer_conventions` : client et plan (clés étrangères sur les codes), remise facultative en %,
  dates `du`/`au` incluses, `is_active`.

Il n'existe pas d'objet « saison » : une saison est un ensemble de périodes datées. Plans et
conventions ne se suppriment pas, ils se désactivent ; une période se supprime (trace d'audit).

```mermaid
stateDiagram-v2
    [*] --> Actif : POST plans
    [*] --> ActifParDefaut : POST plans (isDefault, aucun défaut actif)
    Actif --> ActifParDefaut : set-default
    ActifParDefaut --> Actif : set-default sur un autre plan de l'unité
    Actif --> Inactif : deactivate
    ActifParDefaut --> InactifDrapeauDormant : deactivate
    Inactif --> Actif : activate
    InactifDrapeauDormant --> ActifParDefaut : activate (409 si l'unité a un autre défaut actif)
```

### Résolution du prix d'une nuit

`TariffResolutionService.ResolveAsync(unité, type de chambre, nuit, client?)` :

1. unité et type de chambre obligatoires (400) ; l'unité doit exister (404) ;
2. si un client est fourni : sa convention **active** qui couvre la nuit (la plus ancienne par
   date de début). Elle s'applique seulement si son plan existe, est **actif** et appartient à
   **l'unité demandée** ; sinon elle est ignorée sans message ;
3. à défaut : le plan **par défaut actif** de l'unité ; aucun → 404 qui nomme `set-default` ;
4. la période du plan retenu, pour ce type de chambre, qui couvre la nuit ; aucune → 404 qui
   nomme le plan, la nuit et le type. Il n'y a **pas de repli** vers le plan par défaut quand le
   plan d'une convention ne couvre pas la nuit ;
5. prix = prix de la période, diminué de la remise de la convention appliquée s'il y en a une.

Priorité : convention valide de l'unité, puis plan par défaut. Aucun autre plan n'est consulté.
Le PMS applique ensuite au plus une règle de yield par nuit (`LodgingService.ApplyYield`).

## Règles

| Règle | Où |
|---|---|
| Une nuit, un prix : deux périodes du même plan et du même type ne se chevauchent pas, bornes incluses (409) | `TariffService.FindOverlapAsync` |
| Périodes : transaction `Serializable` et claim de la ligne du plan ; conflit → 409 rejouable | `TariffService.TryClaimPlanAsync` |
| Au plus une convention **active** par client et par jour, toutes unités confondues (409) | `TariffService.FindConventionOverlapAsync` |
| Convention : client et plan existants et actifs, du ≤ au, remise 0 à 100 %, 2 décimales | `TariffService.ValidateConventionReferencesAsync`, `CustomerConvention` |
| Au plus un plan par défaut **actif** par unité | index filtré `ux_rate_plans_default_per_unit` |
| Bascule du défaut : `Serializable`, claim sur `IsActive`, ancien drapeau retiré d'abord | `TariffService.SetPlanDefaultAsync` |
| Plan inactif jamais par défaut ; réactiver un ancien défaut quand l'unité en a un autre → 409 | `SetPlanDefaultAsync`, `SetPlanActiveAsync` |
| Plan refusé pour une unité inconnue (404) ou inactive (400) | `TariffService.CreatePlanAsync` |
| Prix d'une nuit strictement positif, deux décimales au plus | `RatePeriod`, `ck_rate_periods_nightly_amount_positive` |
| Remise : `arrondi(prix × (1 − remise / 100))` au centime, demi-centime vers le haut | `TariffResolutionService.ResolveAsync` |
| Audit `tariffs.rate_plan.*`, `tariffs.rate_period.*`, `tariffs.customer_convention.*` | `TariffService.WriteAuditAsync` |

## Limites connues

1. **Pas de distribution** : aucun connecteur de channel manager (seule l'interface
   `IChannelManagerProvider` existe), pas de moteur de réservation, pas de promotions.
2. **Conditions commerciales du plan inaccessibles** : devise, pension, politique d'annulation,
   garantie, acompte, remboursable, segment, canal, fenêtre de validité et ordre d'affichage
   existent dans `RatePlan` et en base, mais aucune route ni écran ne les renseigne
   (`SetTerms` et `SetDistribution` ne sont appelés nulle part, `IsSellable` non plus). Les plans
   gardent donc DZD, chambre seule, aucune garantie, aucun acompte, remboursable. Le PMS lit
   pourtant garantie, acompte et politique d'annulation (`LodgingService.Reservations.cs`).
3. **Seul le plan par défaut ou celui d'une convention se vend** : la création de réservation
   résout sans plan demandé, et la recherche avec un plan demandé marque la nuit non tarifée si
   la résolution en rend un autre. Un plan parallèle (week-end, non remboursable) ne se vend pas.
4. **Un seul prix par nuit et par type** : pas de prix par occupation (simple, double, personne
   supplémentaire, enfant), ni par jour de semaine.
5. **Une convention par client et par jour, toutes unités confondues** : un client ne peut pas
   tenir en même temps une convention avec deux hôtels du groupe ; une convention posée sur le
   plan d'une autre unité est ignorée sans avertissement.
6. **Le test de résolution n'applique pas le yield** : le PMS peut vendre à un autre prix que
   celui affiché par l'écran.
7. **Désactiver le plan par défaut est permis** : toute nuit sans convention devient alors
   invendable dans l'unité jusqu'à une nouvelle désignation.
8. **Type de chambre sans clé étrangère** : une période saisie sur un code mal orthographié est
   acceptée et ne sert jamais.
9. **L'écran ne modifie pas une période** (ajout et suppression seulement) ; l'API le permet.
10. **Périmètre par unité partiel** : `UnitScopeEndpointFilter` ne contrôle que les routes qui
    portent `hotelUnitCode` ; les routes par code de plan, les conventions et les listes appelées
    sans unité ne sont pas filtrées.
11. **Reprise de données** : la migration `20260901130154_WavePmsFrontOffice` ajoute les
    conditions commerciales avec `board`, `currency_code` et `required_guarantee` vides et
    `is_refundable = false` pour les plans déjà présents, sans reprise.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Tariffs` |
| Application | `src/RaqmiSystem.Application/Tariffs`, `src/RaqmiSystem.Infrastructure/Tariffs` |
| API | `src/RaqmiSystem.Api/Endpoints/TariffsEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260830210555_WaveHotel.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260830214657_WaveHotelHardening.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260901130154_WavePmsFrontOffice.cs` (conditions commerciales des plans) |
| Desktop | `src/RaqmiSystem.Desktop/Views/TariffsView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/TariffsTests.cs`, `tests/RaqmiSystem.Tests/TariffServiceTests.cs`, `tests/RaqmiSystem.Tests/TariffResolutionServiceTests.cs`, `tests/RaqmiSystem.Tests/TariffDefaultPlanConcurrencyTests.cs` |

Les tests tournent sur SQLite : règles du domaine, chevauchement des périodes bornes incluses,
défaut unique par unité (pré-contrôle et index filtré), conventions, résolution (bornes, remise
arrondie, convention d'une autre unité, trous de couverture) et deux bascules de défaut
concurrentes sur un fichier partagé. Aucun test d'endpoint `/tariffs` ni de permission.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter les tests d'endpoint et la preuve PostgreSQL
en CI, exposer ou retirer les conditions commerciales du plan, et décider de la vente d'un plan
autre que le plan par défaut.
