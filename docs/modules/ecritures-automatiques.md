# Écritures automatiques et états financiers SCF (P1-6)

Extension du module 5.6 [Alimentation comptable](alimentation-comptable.md) et de l'écran
[Comptabilité SCF](comptabilite-scf.md). Répond au point P1-6 du bilan de décembre 2026 : aucune
écriture ne naissait des modules d'exploitation, et la comptabilité ne produisait ni bilan ni compte
de résultat.

## Ce qui est livré

| Pièce d'exploitation | Quand elle est portée | Écriture (sens normal) | Journal |
|---|---|---|---|
| Facture de vente | statut *Émise*, *Payée* ou *Avoir émis* | 411 client D (TTC) / 706x par taux C (HT) / 4457x par taux C (TVA) | ventes du schéma |
| Avoir | dès son émission | mêmes comptes, **sens inversés** ; + droit de timbre rendu (compte d'État D, client C) s'il avait été encaissé | ventes du schéma |
| Encaissement | statut *Confirmé* | trésorerie du mode D (montant encaissé) / 411 client (ou compte d'attente) C (montant imputé) / droit de timbre C (compte d'État, espèces seulement) | caisse (espèces) ou banque |
| Facture fournisseur | statut *Approuvée* | charge D (HT) / TVA déductible D / 401 fournisseur C (TTC) | achats |

- **Une écriture par pièce**, référence `AUTO:FAC:<n°>`, `AUTO:AV:<n°>`, `AUTO:ENC-<id>`,
  `AUTO:FF:<réf>` ; le lien pièce ↔ écriture est conservé dans `accounting.automatic_postings`
  et consultable dans l'onglet *Écritures automatiques*.
- **Brouillons par défaut.** Rien n'entre au livre sans qu'un comptable comptabilise, sauf si les
  réglages de l'unité cochent « comptabiliser immédiatement ».
- **Équilibre garanti avant écriture.** Les règles (`AutomaticPostingRules`, sans base) calculent les
  lignes ; un écart d'un centime entre le TTC de la pièce et sa ventilation suspend la pièce avec le
  montant de l'écart. `IAccountingService` revérifie l'équilibre en écrivant.
- **Pas de double génération.** Index unique filtré `(SourceType, SourceId)` sur les liens ouverts :
  deux passages concurrents (passage périodique + clic) ne peuvent pas porter deux fois la même
  pièce ; le perdant est ignoré sans erreur.
- **Contre-passation à l'annulation.** Si une pièce déjà portée devient invalide (encaissement
  annulé, facture fournisseur rejetée ou annulée…) : brouillon → annulé ; écriture comptabilisée →
  contre-passée à la date de l'annulation (date métier, jamais antérieure à l'écriture d'origine).
  Le lien est clos, jamais supprimé, avec la trace (qui, quand, quelle écriture).
- **Abandon manuel.** Un brouillon annulé à la main dans Comptabilité SCF clôt son lien
  (« abandonnée en comptabilité ») ; la pièce redevient en attente et sera régénérée au passage
  suivant — utile après correction d'un compte.
- **Exclusion mutuelle avec la centralisation journalière.** Une unité est soit centralisée par
  journée (lot 5), soit portée pièce par pièce à partir de la **date de départ** des réglages.
  L'aperçu de centralisation refuse une journée couverte par les écritures automatiques, et les
  écritures automatiques sautent les journées déjà centralisées.
- **Exécution.** Service d'arrière-plan `AutomaticPostingWorker` (intervalle
  `AutomaticPostings:IntervalMinutes`, 15 min en production, 0 = arrêté) pour toutes les unités
  actives, et bouton *Générer maintenant* (permission `finance.posting.run`). Lots de 500 pièces.

## Droit de timbre (P1-3)

Un règlement de facture **en espèces** encaisse le reste dû **plus** le droit de timbre de quittance
(voir [Facturation](facturation-clients.md)). L'écriture d'encaissement le sépare :

| Compte | Débit | Crédit |
|---|---|---|
| Caisse (530) | montant réellement encaissé (ex. 12 019) | |
| Client (411) | | reste dû imputé à la facture (ex. 11 900) |
| Compte d'État du droit de timbre (447000 proposé) | | droit perçu (ex. 119) |

- Le reste dû imputé = TTC de la facture moins les avoirs émis **avant** l'encaissement ; le droit
  est la différence avec le montant encaissé. Virement, chèque, carte : aucun droit, deux lignes.
- **Annulation de l'encaissement** : la contre-passation reprend les trois lignes, le compte d'État
  revient à zéro.
- **Avoir émis après un règlement en espèces** : l'avoir porte le droit qu'il contre-passe ; ce droit
  ayant déjà été crédité à l'État, il est rendu (compte d'État au débit, client crédité du TTC plus
  le droit). Un avoir émis **avant** le règlement ne touche pas le compte d'État : il diminue
  seulement le droit qui sera perçu.
- Le compte d'État se règle dans les **réglages automatiques** (« Droit de timbre (État) »). Tant qu'il
  est vide, un encaissement ou un avoir portant un droit reste **en attente** avec la raison.
- Limite : la déclaration G50 du droit collecté n'est pas produite.

## Ce qui reste en attente et pourquoi

L'onglet *En attente* liste chaque pièce non portée avec ses lignes prévues et **la raison** :
compte manquant dans le schéma ou les réglages (nommé), aucune période comptable ouverte ou période
close à la date de la pièce, écart d'arrondi. Rien n'est deviné.

## Schéma de comptes paramétrable

- **Ventes et avoirs** : le schéma de comptabilisation des ventes existant (par unité, sinon celui
  du groupe) — journal, compte client, comptes de produit et de TVA collectée par taux 0/9/19 %.
- **Réglages automatiques** (par unité, sinon groupe — `accounting.automatic_posting_settings`) :
  activation, date de départ (obligatoire, pour ne pas reprendre tout l'historique), comptabilisation
  immédiate, journaux caisse/banque/achats, compte de trésorerie par mode (espèces, carte, chèque,
  virement), compte d'attente des encaissements non rattachés, compte fournisseurs, compte de charge
  des achats, compte de TVA déductible, compte d'État du droit de timbre (migration
  `20261211000700_AutomaticPostingStampDuty`).

## États financiers SCF

Onglet *États financiers* de l'écran Comptabilité SCF, calculés sur la balance générale
(`ScfStatementBuilder`) :

- **Bilan** à une date : actif (immobilisations incorporelles, corporelles, financières nettes des
  28/29 ; stocks nets des 39 ; clients nets des 491 ; autres débiteurs ; trésorerie) et passif
  (capitaux propres, résultat de l'exercice, passifs non courants 15-17, fournisseurs, impôts,
  autres dettes, trésorerie passif). Les comptes de tiers et de trésorerie sont classés selon le
  **signe** de leur solde. Le bilan affiche s'il est équilibré.
- **Compte de résultat** par nature (production, consommation, valeur ajoutée, EBE, résultat
  opérationnel, financier, ordinaire, extraordinaire, net). Un compte de gestion hors rubrique
  (71, 79…) est **nommé** dans un avertissement et reste compté dans le résultat net.
- Seules les écritures **comptabilisées** sont prises. Le résultat d'un exercice antérieur non
  affecté est signalé par un avertissement.

Ce sont des états de **gestion** : ils ne remplacent pas la liasse fiscale ni les modèles officiels
du SCF (colonnes N-1, annexes, tableau des flux de trésorerie, variation des capitaux propres).

## API

| Route | Permission |
|---|---|
| `GET/PUT /api/v1/accounting/automatic/settings` | `finance.posting.read` / `finance.posting.configure` |
| `GET /api/v1/accounting/automatic/pending?hotelUnitCode=` | `finance.posting.read` |
| `GET /api/v1/accounting/automatic/postings?from=&to=&hotelUnitCode=` | `finance.posting.read` |
| `POST /api/v1/accounting/automatic/run?hotelUnitCode=` | `finance.posting.run` |
| `GET /api/v1/accounting/statements/balance-sheet?asOf=` | lecture comptable |
| `GET /api/v1/accounting/statements/income-statement?from=&to=` | lecture comptable |

Les réglages et chaque passage sont tracés au journal d'audit
(`accounting.auto_posting.settings_saved`, `accounting.auto_posting.run`).

## Base de données

Migration `20261211000500_AutomaticPostings` (schéma `accounting`) :
`automatic_posting_settings` (unique par unité) et `automatic_postings` avec contraintes
`ck_automatic_postings_source_type`, `ck_automatic_postings_amount`,
`ck_automatic_postings_closure` (cohérence clôture / contre-passation), index unique filtré
`ux_automatic_postings_open_source`, unicité de l'écriture liée, clés étrangères restrictives vers
`journal_entries`.

## Tests

- `tests/RaqmiSystem.Tests/AutomaticPostingRulesTests.cs` — équilibre et ventilation par taux,
  inversion des avoirs, écart d'un centime bloquant, encaissement banque/caisse, achat, cohérence
  du lien ; bilan équilibré et résultat identique au compte de résultat.
- `tests/RaqmiSystem.Tests/AutomaticPostingTests.cs` (HTTP) — encaissement en espèces avec droit de timbre (caisse / client / État) puis annulation contre-passée entière ; avoir après règlement en espèces qui rend le droit ; encaissement par virement sans droit ; facture → un brouillon équilibré lié
  à sa pièce, rejouer ne génère rien, centralisation refusée ; compte de TVA manquant nommé et rien
  écrit ; encaissement comptabilisé puis annulé → contre-passé ; avoir inversé ; abandon manuel →
  régénération ; date de départ respectée ; bilan équilibré et résultat = compte de résultat.
- `tests/RaqmiSystem.Tests/Postgres/PostgresConstraintTests.cs` — second lien ouvert refusé par
  l'index unique, contraintes de contrôle, écriture liée indélébile.

## Choix à faire valider par un expert-comptable

1. **Ventes** : 411 client unique / 706x par taux / 4457x (TVA collectée) par taux, au TTC de la
   facture — comptes portés par le schéma des ventes existant.
2. **Avoirs** : mêmes comptes que la vente, sens inversés (pas de compte 709 « rabais, remises,
   ristournes accordés »).
3. **Encaissements** : un compte de trésorerie par mode de paiement (ex. 530 espèces, 512 banque
   pour carte et virement, 511 « valeurs à l'encaissement » pour les chèques ?) et journal caisse
   pour les espèces, banque pour le reste.
3 bis. **Droit de timbre perçu en espèces** : compte d'État proposé 447000 (« autres impôts, taxes et
   versements assimilés »), droit rendu au client par l'avoir émis après règlement (ou acquis au
   Trésor ?), écriture à la date de l'encaissement.
4. **Encaissements non rattachés à une facture** (tickets de point de vente, acomptes) : compte
   d'attente à choisir (471, 4191 « clients – avances reçues », ou 411 client de passage ?).
5. **Factures fournisseurs** : 401 unique, **un seul compte de charge** pour tous les achats
   (60x/61x/62x non ventilés par nature en v1), TVA déductible sur un seul compte (4456).
6. **Date de contre-passation** = date de l'annulation de la pièce (et non date de la pièce
   d'origine), ce qui peut tomber sur un autre exercice.
7. **Présentation simplifiée du bilan et du compte de résultat** : affectation des comptes 28/29/39/49
   en déduction, classement des tiers et de la trésorerie par signe du solde, résultat = cumul des
   classes 6 et 7, impôts sur le résultat (692-698).
8. **Pas de comptes auxiliaires** : les lignes de tiers ne portent pas de `PartyId` (lettrage sur le
   libellé), comme pour la centralisation.

## Reste à faire

1. Ventilation des achats par nature de charge (depuis les lignes de commande / articles).
2. Paie et immobilisations (dotations) en écritures automatiques.
3. Rattachement auxiliaire réel (tiers comptable ↔ client / fournisseur).
4. États officiels complets (N-1, flux de trésorerie, variation des capitaux propres, annexes) et
   export liasse.
