# Sessions de caisse (module 5.1)

Rattacher chaque encaissement de comptoir à **une session de caisse** : un caissier ouvre sa
caisse avec un fond déclaré, encaisse, compte ce qu'il a en fin de service, explique l'écart s'il
dépasse le seuil, et un responsable valide. Point **P1-13** du bilan de décembre 2026 (aucune
session de caisse dans le flux d'encaissement).

Écran : onglet `CashSessionTabItem` (« Sessions de caisse », onglet 60, domaine Finance &
Comptabilité, module Trésorerie), vue `Views/CashSessionView.xaml`, trois volets :

- **Ma caisse** : ouvrir une session (caisse, fond), suivre en direct les encaissements rattachés
  et l'attendu par mode, saisir le comptage et la justification, clôturer ;
- **Sessions** : l'historique sur une période, le détail d'une session (lignes de comptage,
  encaissements), la validation ;
- **Caisses** : le référentiel des caisses d'une unité (code, libellé, seuil d'écart, active).

Le bouton **Imprimer** produit l'**état de caisse** de la session affichée : en-tête (unité,
caisse, caissier, journée, ouverture, clôture, validation), tableau par mode (encaissé, attendu,
compté, écart), justification et liste des encaissements.

## Routes

Préfixe `/api/v1/treasury`.

| Action | Route | Permission |
|---|---|---|
| Caisses d'une unité (`hotelUnitCode`, `includeInactive`) | `GET cash-registers` | `finance.cash_session.read` |
| Créer une caisse | `POST cash-registers` | `finance.cash_register.manage` |
| Modifier libellé, seuil, activité | `PUT cash-registers/{id}` | `finance.cash_register.manage` |
| Sessions d'une période (`from`, `to`, `hotelUnitCode`, `status`) | `GET cash-sessions` | `finance.cash_session.read` |
| Ma session ouverte (204 si aucune) | `GET cash-sessions/current` | `finance.cash_session.operate` |
| Détail d'une session | `GET cash-sessions/{id}` | `finance.cash_session.read` |
| Ouvrir ma session | `POST cash-sessions` | `finance.cash_session.operate` |
| Clôturer (comptage) | `POST cash-sessions/{id}/close` | `operate` (la sienne) ou `validate` (toute session) |
| Valider | `POST cash-sessions/{id}/validate` | `finance.cash_session.validate` |

Sans `finance.cash_session.validate`, un compte ne voit et ne clôture **que ses propres
sessions** (404 sur celles des autres). Les caisses et les sessions sont lues dans le périmètre
d'unités du compte (requêtes bornées par `ICurrentUnitScope`) : hors périmètre, 404.

Profils semés : **Caissier** `read` + `operate` ; **Responsable d'unité** `read` + `operate` +
`validate` + `cash_register.manage` ; **Exploitation et contrôle** `read` + `validate` ;
**Direction** `read`. La **Réception** n'a rien reçu : elle n'a pas la caisse (son profil ne
porte pas `finance.treasury.write`). Les quatre clés sont des clés cibles **sans clé historique**.

## La règle d'encaissement

Une unité qui a **au moins une caisse active** est **sous contrôle de caisse**
(`CashSessionGuard`, appelé par `TreasuryService` à la création, la modification, la
confirmation et l'annulation d'un encaissement) :

- un encaissement en **espèces** exige la **session ouverte de celui qui encaisse**, sur une caisse
  de la même unité ; sans elle il est refusé (400) ;
- **tout encaissement**, quel que soit son mode, fait par un caissier dont la session est ouverte
  dans l'unité y est **rattaché** (`cash_receipts.cash_session_id`) : la carte, le chèque et le
  virement reçus au comptoir entrent dans le comptage de clôture ;
- un **chèque ou un virement saisi hors session** (la comptabilité qui enregistre un virement
  reçu) reste accepté : il n'entre dans aucun tiroir.

Les encaissements passent tous par cette garde : la saisie à l'écran de trésorerie comme le
règlement d'une facture ou d'un folio (`BillingService.PayInvoiceAsync`). Le **POS** garde son propre tiroir (`PosCashSession`, par point de vente) et passe
`CashSessionPolicy.PosDrawer` : ses encaissements ne sont pas rattachés à une session de caisse.

Une unité **sans caisse** encaisse comme avant : le contrôle s'active en créant la première caisse.

## Ouverture

- La caisse doit être active, son unité active, et la **journée du jour** (heure d'Alger, via
  `BusinessClock`) ne doit pas être clôturée pour l'unité.
- **Une seule session ouverte par caisse et une seule par caissier** (409). La base le tient aussi,
  même en concurrence : index uniques partiels `ux_cash_sessions_open_register` et
  `ux_cash_sessions_open_cashier` (`WHERE status = 'Open'`) ; la violation est rendue en 409.
- Le fond est un montant positif à deux décimales au plus.

## Clôture

- Refusée tant qu'un encaissement de la session est **en brouillon** : il faut le confirmer ou
  l'annuler.
- **Comptage obligatoire** des espèces (toujours) et de tout mode qui a encaissé ; un mode ne se
  compte qu'une fois.
- **Attendu** = encaissements confirmés du mode ; pour les espèces, **plus le fond**.
  **Écart** = compté − attendu, par mode ; l'écart total est leur somme.
- Si un écart dépasse en valeur absolue le **seuil de la caisse** (paramétrable par caisse,
  copié dans la session à la clôture), une **justification** est obligatoire (1 000 caractères).
- La clôture fige la session : ses encaissements **ne se modifient, ne se confirment ni ne
  s'annulent plus** (400). Un jeton de version (`version`) incrémenté à chaque mouvement rattaché
  fait échouer en 409 la course entre une clôture et un encaissement simultané.

## Validation

Par un compte qui détient `finance.cash_session.validate` et **qui n'est pas le caissier** de la
session (séparation des tâches, tenue aussi par la contrainte `ck_cash_sessions_validator`). Une
session ouverte ne se valide pas (400), une session validée ne se valide pas deux fois (409). Notes
facultatives.

## Clôture journalière

`DailyClosingService` refuse de clôturer la journée d'une unité tant qu'une **session de caisse**
de cette unité (de cette journée ou d'une journée antérieure) ou un **tiroir POS** d'un de ses
points de vente reste ouvert (400, avec le nombre de sessions).

## Données

Schéma `finance` (existant ; aucun droit nouveau dans `create-app-role.sql`), migration
`20261211000600_CashSessions` :

| Table | Rôle |
|---|---|
| `cash_registers` | caisse d'une unité : code (unique par unité), libellé, seuil d'écart, active |
| `cash_sessions` | caisse, unité, caissier, journée, fond, ouverture, statut, clôture (seuil, écart total, justification), validation, version |
| `cash_session_counts` | une ligne par mode compté : encaissé, attendu, compté, écart (unique par session et mode) |
| `cash_receipts.cash_session_id` | rattachement de l'encaissement (clé étrangère, facultative) |

Contraintes de contrôle : `ck_cash_registers_threshold`, `ck_cash_sessions_float`,
`ck_cash_sessions_status`, `ck_cash_sessions_closed` (une session close porte sa clôture),
`ck_cash_sessions_validated`, `ck_cash_sessions_validator`, `ck_cash_session_counts_method`,
`ck_cash_session_counts_amounts`, `ck_cash_session_counts_variance` (écart = compté − attendu).

## Audit

`finance.cash_register.created`, `finance.cash_register.updated`, `finance.cash_session.opened`,
`finance.cash_session.closed` (écart total, seuil, lignes), `finance.cash_session.validated`.
L'audit d'un encaissement porte désormais l'identifiant de sa session.

## Limites connues

- Les **acomptes** et les **extras marqués payés** dans le PMS ne créent pas d'encaissement de
  trésorerie : ils ne passent donc pas par la session de caisse.
- Pas de **transfert de session** entre caissiers (relève de service) : le premier clôture, le
  second ouvre.
- Pas de **remise en banque** du contenu du tiroir ni de coffre.
- Le contrôle ne s'applique qu'aux unités qui ont une caisse active ; les encaissements antérieurs
  à la première caisse ne sont rattachés à aucune session.

## Preuves

- Tests de domaine : `tests/RaqmiSystem.Tests/CashSessionTests.cs`.
- Tests HTTP : `tests/RaqmiSystem.Tests/CashSessionEndpointTests.cs` (refus sans session, unité
  sans caisse, rattachement de la carte, conflits d'ouverture, clôture, justification, session
  figée, validation, clôture journalière).
- PostgreSQL : `Une_caisse_et_un_caissier_n_ont_qu_une_session_ouverte_meme_en_concurrence`
  (`tests/RaqmiSystem.Tests/Postgres/PostgresConstraintTests.cs`).
