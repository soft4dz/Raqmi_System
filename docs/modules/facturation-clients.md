# Facturation et fichier clients (modules 8 et 9.2)

## Objectif

Tenir le **fichier clients** avec l'identification fiscale algérienne (NIF, RC, AI, NIS) et
produire les **factures de vente** : brouillon modifiable, **émission** qui alloue le numéro légal
et fige l'identité du client et de l'émetteur, règlement, annulation motivée **d'un brouillon**, et
**facture d'avoir** (totale ou partielle) pour corriger une facture émise — en pratique algérienne,
une facture émise ne se supprime ni ne s'annule. L'émission alimente le registre TVA ventes du
module Fiscalité (ligne `Vente`), l'avoir y écrit une ligne `Avoir` retranchée de la TVA collectée ;
pour les articles suivis en stock, l'émission sort la marchandise. Le **droit de timbre** sur les
règlements en espèces est calculé, imprimé en ligne distincte et contre-passé par l'avoir (voir
« Droit de timbre »).

Écrans : onglet `CustomersTabItem` (« Clients »), vue `Views/CustomersView.xaml` ; onglet
`InvoicesTabItem` (« Facturation »), vue `Views/InvoicesView.xaml`. Même domaine `Billing`, même
fichier d'endpoints. Le PMS (facturation du folio), le MICE, le CRM, les documents et les rapports
passent par `IBillingService`, jamais par les tables.

## Ce qui est livré

### Écran Clients (9.2)

| Fonction | Route (`/api/v1/billing/...`) | Permission |
|---|---|---|
| Liste, recherche sur le code ou le nom, inactifs en option | `GET customers?search=&includeInactive=` | `crm.customer.read` |
| Fiche d'un client | `GET customers/{code}` | `crm.customer.read` |
| Création | `POST customers` | `crm.customer.manage` |
| Modification | `PUT customers/{code}` | `crm.customer.manage` |
| Activation, désactivation | `POST customers/{code}/activate`, `.../deactivate` | `crm.customer.manage` |

Clés historiques équivalentes (alias 1:1, `PermissionRegistry`) : `customers.read`,
`customers.write`. Rôles du jeu de sécurité : `customers.read` va à `direction`,
`exploitation.control`, `unit.manager`, `reception` et `reader` ; `customers.write` à
`exploitation.control`, `unit.manager` et `reception`. `system.administrator` détient tout.

### Écran Facturation (8)

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Liste filtrée : période sur la date de facture, client, unité, statut | `GET billing/invoices?from=&to=&customerCode=&hotelUnitCode=&status=` | `billing.invoice.read` |
| Détail | `GET billing/invoices/{id}` | `billing.invoice.read` |
| Brouillon : lignes libres ou d'articles | `POST billing/invoices` | `billing.invoice.manage` |
| Remplacement des lignes d'un brouillon | `PUT billing/invoices/{id}/lines` | `billing.invoice.manage` |
| Émission ; magasin de sortie facultatif | `POST billing/invoices/{id}/issue` | `billing.invoice.issue`, plus `inventory.movement.record` si un magasin est indiqué |
| Règlement ; mode de paiement facultatif | `POST billing/invoices/{id}/pay` | `billing.invoice.manage`, plus `finance.receipt.manage` si un mode est indiqué |
| Annulation motivée d'un **brouillon** (une facture émise est refusée, `400`) | `POST billing/invoices/{id}/cancel` | `billing.invoice.manage` |
| **Facture d'avoir** totale (sans `lines`) ou partielle (`lines` : numéro de ligne de la facture et quantité) ; motif obligatoire | `POST billing/invoices/{id}/credit-notes` | `billing.invoice.issue` |
| Avoirs émis contre une facture | `GET billing/invoices/{id}/credit-notes` | `billing.invoice.read` |
| Détail d'un avoir | `GET billing/credit-notes/{id}` | `billing.invoice.read` |
| Catalogue d'articles pour la saisie | `GET catalog/articles` | `billing.invoice.read` |
| PDF d'une facture émise (module Documents) | `GET documents/invoices/{id}` | `billing.invoice.read` |
| PDF d'une facture d'avoir (« FACTURE D'AVOIR », référence à la facture corrigée, motif) | `GET documents/credit-notes/{id}` | `billing.invoice.read` |

Clés historiques équivalentes : `invoices.read`, `invoices.write`, `invoices.issue`. Rôles :
`invoices.read` va à `direction`, `exploitation.control`, `unit.manager`, `reception` et `reader` ;
`invoices.write` à `exploitation.control` et `unit.manager` ; **`invoices.issue` au seul
`exploitation.control`** (plus `system.administrator`). `cashier` et `hr.manager` n'ont aucun
accès à ces deux écrans.

## Données et cycle de vie

- **`Customer`** (`finance.customers`) : code unique en majuscules, nom, type (`Company`,
  `Individual`, `PublicEntity`), NIF, RC, AI, NIS, coordonnées, actif. Jamais supprimé : désactivé.
  Le profil CRM (`Crm.GuestProfile`) l'étend 1-1 sur le code.
- **`Invoice`** (`finance.invoices`) et **`InvoiceLine`** (`finance.invoice_lines`) : client,
  unité, date de facture (libre, antidatable), totaux HT, TVA et TTC stockés, numéro (nul en
  brouillon), instantanés du client et de l'émetteur, traces de règlement et d'annulation, lien
  vers l'encaissement de trésorerie, **cumul TTC des avoirs** (`credited_total_incl_vat`) ; le
  reste dû (`AmountDue`) est le TTC moins ce cumul. Droit de timbre (P1-3) : mode de règlement retenu
  (`settlement_method`), base et montant du droit (`stamp_duty_base`, `stamp_duty_amount`), part
  contre-passée par les avoirs (`credited_stamp_duty`), droit déterminé au règlement
  (`stamp_duty_applied_at_payment`) ; « net à payer » (`TotalToPay`) = TTC + droit.
  L'avoir porte le droit qu'il contre-passe (`finance.credit_notes.stamp_duty_amount`).
- **`CreditNote`** (`finance.credit_notes`) et **`CreditNoteLine`** (`finance.credit_note_lines`) :
  facture d'avoir, émise dès sa création (pas de brouillon), numéro `AV-{préfixe}-{année}-{séquence:D6}`
  (série propre à l'établissement, année d'émission), facture corrigée (identifiant, numéro, date), motif,
  instantanés client et émetteur **recopiés de la facture corrigée**, totaux positifs ; chaque
  ligne désigne la ligne de facture créditée (identifiant et numéro) et en recopie désignation,
  prix unitaire, taux et code article. Entité distincte de `Invoice` à dessein : les lecteurs des
  factures (créances, tableaux de bord, CRM, SIFEC, rapports) n'y voient pas un avoir comme une
  vente.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST invoices
    Draft --> Draft : PUT lines
    Draft --> Issued : issue, numéro FAC-PREFIXE-AAAA-NNNNNN
    Draft --> Cancelled : cancel avec motif
    Issued --> Paid : pay
    Issued --> Issued : avoir partiel (reste dû diminué)
    Issued --> Credited : avoir qui solde la facture
    Paid --> Paid : avoir (total ou partiel)
```

Ce que fait l'**émission**, dans l'ordre : contrôles préalables (client présent, articles encore au
catalogue, magasin fourni si des lignes sortent du stock, identité de l'établissement complète),
instantanés, numéro, puis, **dans une seule transaction** (`Serializable` s'il y a une sortie de
stock) : la facture, la sortie de stock, la ligne `Vente` au registre TVA (date = jour d'émission,
base et TVA de la facture) et l'entrée d'audit. Voir la limite 3.

Le **règlement** sans mode de paiement passe la facture à `Paid` sans rien écrire en trésorerie et
le dit dans la réponse. Avec un mode, il crée et confirme un encaissement du montant TTC dans la
même transaction. Annuler ensuite cet encaissement en trésorerie **rouvre la facture** : `Issued`,
détachée, de nouveau réglable (trace `finance.invoice.reopened`) — ou `Credited` si un avoir l'a
entièrement corrigée entre-temps. Avec un mode de paiement, l'encaissement porte le **reste dû**
(TTC moins les avoirs déjà émis), plus le droit de timbre encore dû quand le règlement est en espèces. L'**annulation** ne vaut que pour un brouillon : elle change le
statut et trace motif et auteur.

Ce que fait la **facture d'avoir**, dans **une seule transaction `Serializable`** : contrôle que la
facture est émise (`Issued`, `Paid`, ou annulée après émission sous l'ancienne règle — avoir de
régularisation), calcul des lignes, numéro `AV-`, cumul crédité et statut de la facture
(`Credited` quand une facture `Issued` est soldée ; une facture `Paid` reste `Paid`), ligne
`Avoir` au registre TVA ventes (date = jour d'émission de l'avoir, rattachée à la facture
d'origine, pièce = numéro de l'avoir, base et TVA de l'avoir) et audit
`finance.credit_note.issued`. Si le registre refuse la ligne, rien n'est écrit
(`CreditNoteServiceTests`). Montants : une part de ligne vaut quantité × prix unitaire arrondi au
centime, TVA = HT × taux arrondie, bornés au reste à créditer ; la part qui **solde** une ligne
prend exactement le reste (HT et TVA), si bien que le cumul des avoirs retombe au centime sur la
facture, y compris quand la TVA de la ligne avait été figée.

### Numérotation par établissement (P1-2, 2026-12-08)

Chaque établissement (`HotelUnit`, l'unité de la facture) tient **sa propre série par année
d'émission**, une pour ses factures et une pour ses avoirs :

| Pièce | Format | Exemple |
|---|---|---|
| Facture | `FAC-{préfixe}-{année}-{séquence:D6}` | `FAC-ELMANAR-2027-000001` |
| Avoir | `AV-{préfixe}-{année}-{séquence:D6}` | `AV-ELMANAR-2027-000001` |

- **Préfixe** : choisi par établissement (`documentPrefix`, 1 à 8 lettres A-Z ou chiffres, pas de
  tiret, unique entre établissements), sinon **dérivé du code** (ses lettres et chiffres, tronqués
  à 8 : `EL-MANAR` donne `ELMANAR`). Il rend le numéro lisible et unique d'un établissement à
  l'autre, et le plus long numéro (24 caractères) tient dans les colonnes de 30 qui le recopient
  (registre TVA, stock, relances, archives). Il se règle par l'API des unités
  (`docs/modules/unites-hotelieres.md`) et se **fige** dès la première pièce numérotée de
  l'établissement. Deux établissements dont les préfixes (choisis ou dérivés) coïncident ne
  peuvent pas émettre : l'émission le refuse (`400`, brouillon intact) et demande d'en choisir un.
- **Sans trou** : la séquence est `max + 1` sur la série au moment de l'émission ; rien n'est
  réservé d'avance, un brouillon abandonné ou une émission refusée ne consomme aucun numéro.
- **Sans doublon, sous concurrence** : index uniques filtrés `ux_invoices_unit_year_sequence` et
  `ux_credit_notes_unit_year_sequence` sur (unité, année, séquence), plus `ux_invoices_number` et
  `ux_credit_notes_number`. Deux caisses du même établissement qui calculent le même numéro se
  heurtent à l'index ; l'émission sans stock recalcule et réessaie, jusqu'à 5 enregistrements en
  tout (`PostgresInvoiceNumberingConcurrencyTests`) ; l'émission avec sortie de stock et l'avoir,
  en `Serializable`, rendent un `409` rejouable sans rien écrire.
- **Numéros déjà émis inchangés** : les pièces émises avant cette numérotation gardent leur numéro
  `FAC-{année}-…` / `AV-{année}-…` et `number_prefix` nul. Elles restent sous l'unicité de
  l'ancienne série unique par année (index filtrés `ux_invoices_legacy_year_sequence`,
  `ux_credit_notes_legacy_year_sequence`) et **n'entrent pas** dans le `max` des séries par
  établissement : la série de chaque établissement commence à `000001` sous son préfixe, y compris
  pour l'année en cours au moment du déploiement.

Choix écartés : un compteur réservé d'avance (table de séquences) laisserait un trou à chaque
émission annulée après réservation ; une séquence continuée après les anciens numéros ferait
démarrer la série d'un établissement à un numéro arbitraire, avec les numéros des autres
établissements comme trous apparents ; un préfixe modifiable après usage permettrait à un autre
établissement de reprendre un préfixe abandonné et de réémettre ses numéros.

## Droit de timbre (P1-3)

**Règle appliquée.** Code du timbre consolidé 2026 (ONCA), **art. 100-I**, modifié en dernier lieu
par l'**art. 46 de la loi de finances pour 2025** : les titres qui constatent un paiement portent un
droit fixé **par tranche de 100 DA ou fraction de tranche** :

| Somme réglée | Droit par tranche de 100 DA |
|---|---|
| jusqu'à 300 DA | aucun droit |
| de 300,01 à 30 000 DA | 1 DA |
| de 30 000,01 à 100 000 DA | 1,5 DA |
| au-delà de 100 000 DA | 2 DA |

Le droit ne peut être inférieur à **5 DA** ; il n'a plus de plafond. Exonérés : règlement par chèque ou virement (art. 258, sous condition de mentions), dépôt
d'espèces en banque (art. 258 quater), **moyen de paiement électronique** (art. 258 quinquies, créé
par l'art. 47 LF 2025). Seul `PaymentMethod.Cash` porte donc le droit ; la carte est traitée comme
un paiement électronique. Exemples : 1 190 DA → 12 DA ; 43 600 DA → 436 × 1,5 = 654 DA ;
301 DA → 5 DA (minimum) ; 300 DA → 0.

**Paramétrable.** Le barème (seuil d'exonération, taille de tranche, deux plafonds de palier, trois
droits par tranche, minimum, plafond facultatif, référence légale — servie par l'API, pas imprimée : le PDF cite
l'art. 100-I en dur —, activation) vit dans
`fiscalite.stamp_duty_schedule` (ligne unique, `StampDutySchedule`). Tant qu'aucun administrateur ne
l'a enregistré, le barème LF 2025 ci-dessus s'applique. Routes : `GET /api/v1/fiscalite/droit-de-timbre`
et `GET …/simulation?montant=` (`finance.fiscal.read`), `PUT /api/v1/fiscalite/droit-de-timbre`
(`settings.write`, audit `fiscalite.stamp_duty_schedule.saved`). Pas d'écran : API seulement.

**Où le droit naît.**

- **À l'émission**, si la requête déclare `SettlementMethod = Cash` : droit calculé sur le TTC, figé
  avec la facture, imprimé sur le PDF en ligne « Droit de timbre (règlement en espèces) » puis
  « Net à payer » ; conditions de règlement « espèces ».
- **Au règlement en espèces** d'une facture non déclarée en espèces : droit calculé sur le reste dû
  et noté sur la facture (`stamp_duty_applied_at_payment`). L'encaissement porte reste dû + droit.
  Si l'encaissement est annulé, ce droit tombe avec lui.
- **Autre mode** sur une facture émise payable en espèces avec un droit : **refusé** (la pièce
  imprimée annonce un droit) — la corriger par un avoir et en émettre une nouvelle.

**Avoir (contre-passation).** Après l'avoir, le droit restant sur la facture est celui du barème
appliqué à la somme nette encore due ; l'avoir contre-passe la différence (`StampDutyAmount`),
l'imprime en ligne « Droit de timbre contre-passé » et « Total de l'avoir » = TTC + droit. Un avoir
qui solde la facture contre-passe tout le droit. La facture elle-même ne change pas.

**Ni TVA, ni registre TVA.** Le droit n'entre ni dans le HT, ni dans la TVA, ni dans le TTC, ni dans
le récapitulatif par taux ; les lignes `Vente` et `Avoir` du registre TVA ventes n'en portent rien
(`StampDutyBillingTests`).

**Points à faire valider par un expert-comptable.**

1. Lecture « taux du palier appliqué à toutes les tranches » (non marginale) de l'art. 100-I, et
   base = montant TTC réglé.
2. Arrondi : le droit est gardé au centime (1,5 DA × tranches) ; faut-il l'arrondir au dinar ?
3. Carte bancaire assimilée à un « moyen de paiement électronique » (art. 258 quinquies), donc
   exonérée ; chèque et virement exonérés sans contrôle des mentions exigées par l'art. 258.
4. Contre-passation par l'avoir (barème sur la somme nette) et remboursement du droit au client ;
   ou au contraire droit définitivement acquis au Trésor.
5. Droit déterminé au règlement d'une facture déjà imprimée : la facture archivée ne le montre pas
   (seule la quittance/encaissement le porte) — faut-il une pièce de quittance distincte ?
6. Refus de régler autrement qu'en espèces une facture émise « payable en espèces ».
7. Comptabilisation : **faite par les [écritures automatiques](ecritures-automatiques.md#droit-de-timbre-p1-3)**
   (P1-6) — à l'encaissement en espèces, caisse au débit du montant encaissé, client au crédit du
   reste dû imputé, droit au crédit du compte d'État des réglages automatiques (447000 proposé) ;
   un avoir émis après un règlement en espèces rend le droit (compte d'État au débit). Reste à faire
   valider : le compte d'État retenu ; la déclaration G50 du droit collecté n'est pas produite.
8. Textes des mentions du PDF (`InvoiceDocumentDefaults`).

9. Évolution à surveiller : un projet de loi de finances 2027 plafonnerait à nouveau le droit d'une
   facture réglée en espèces (source secondaire, non vérifiée) — le plafond est paramétrable.

Source consultée le 2026-12-08 : Code du timbre consolidé 2026 publié par l'ONCA
(<https://onca.dz/uploads/org/reglementation_b8a0dd58b3fe184a.pdf>), art. 100, 258 à 258 quinquies et
leurs notes de modification. Le texte du Journal officiel de la LF 2025 n'a pas été relu.


## Règles

| Règle | Où |
|---|---|
| Code client : majuscules, 40 caractères, unique (clé principale des factures) | `Customer.NormalizeCode` ; `InvoiceConfiguration` |
| NIF : exactement 15 chiffres s'il est saisi ; contrainte `ck_customers_nif_length` | `Customer.NormalizeNif` ; `CustomerConfiguration` |
| Particulier : l'écran masque NIF, RC, AI, NIS et ne les envoie pas | `CustomersView.xaml.cs` |
| Brouillon : au moins une ligne ; client et unité existants et actifs | `BillingService.CreateInvoiceAsync` |
| Ligne : quantité > 0 (3 décimales), prix ≥ 0 (2 décimales), TVA 0, 9 ou 19 % | `InvoiceLine` |
| TVA de ligne = HT × taux arrondi au centime ; TVA figée (ligne issue d'un TTC) tolérée à 1 centime | `InvoiceLine.ComputeVatAmount`, `RequirePinnedVatAmount` |
| Ligne d'article : désignation, prix et taux repris du catalogue s'ils sont omis, puis figés ; article inconnu ou inactif refusé | `BillingService.BuildLinesAsync` |
| Seul un brouillon se modifie | `Invoice.ReplaceLines` |
| Émission refusée sans paramètres globaux, ou sans NIF, RC, AI ou adresse de l'établissement | `BillingService.DescribeMissingIssuerIdentity` ; `Invoice.Issue` |
| Numéro `FAC-{préfixe}-{année}-{séquence:D6}` ; série par établissement et année d'**émission**, séquence = max + 1 sur la série ; préfixe de l'établissement, unique, figé après la première pièce | `Invoice.FormatNumber`, `DocumentNumbering.ResolvePrefixAsync`, `NextInvoiceSequenceAsync` ; `HotelUnit.EffectiveDocumentPrefix` |
| Collision de numéro : index `ux_invoices_number` et `ux_invoices_unit_year_sequence` ; jusqu'à 5 enregistrements sans stock, sinon `409` | `BillingService.IssueInvoiceAsync`, `IssueWithStockOutflowAsync` |
| Factures émises avant la série par établissement : numéro inchangé, `number_prefix` nul, unicité (année, séquence) conservée par `ux_invoices_legacy_year_sequence` | `InvoiceConfiguration` ; migration `20261211000100_InvoiceNumberingPerUnit` |
| Identité du client et de l'émetteur figée à l'émission ; une facture émise s'affiche avec l'instantané | `Invoice.CaptureCustomerSnapshot`, `CaptureIssuerSnapshot` ; `BillingService.Map` |
| Stock insuffisant : rien n'est écrit, la facture reste un brouillon sans numéro | `BillingService.IssueWithStockOutflowAsync` |
| `Paid` seulement depuis `Issued` ; un seul encaissement par facture (`ux_invoices_cash_receipt_id`) | `Invoice.MarkPaid`, `AttachCashReceipt` |
| Règlement avec encaissement : `Serializable` et `UPDATE` conditionnel sur le statut ; course perdue = `409` | `BillingService.PayInvoiceAsync`, `TryClaimInvoiceStatusAsync` |
| Annulation : **brouillon seulement**, motif obligatoire (500 caractères) ; émise, payée ou avoirée = refus (« émettez une facture d'avoir ») | `Invoice.Cancel` |
| Avoir : facture numérotée (`Issued`, `Paid`, ou `Cancelled` avec numéro) ; motif obligatoire ; ligne inconnue, en double, quantité ≤ 0, plus de 3 décimales ou au-delà du reste à créditer = refus ; montant nul = refus | `CreditNote.IssueAgainst` |
| Numéro d'avoir `AV-{préfixe}-{année}-{séquence:D6}`, série propre à l'établissement de la facture, année d'émission ; index `ux_credit_notes_number` et `ux_credit_notes_unit_year_sequence` (anciens avoirs : `ux_credit_notes_legacy_year_sequence`) ; collision = `409` rejouable, rien d'écrit | `CreditNote.FormatNumber`, `DocumentNumbering.NextCreditNoteSequenceAsync` |
| Avoirs concurrents sur la même facture : `Serializable` + `UPDATE` conditionnel sur le statut ; course perdue = `409` | `BillingService.IssueCreditNoteAsync` |
| Cumul des avoirs ≤ TTC de la facture ; `Credited` quand toutes les quantités sont créditées | `Invoice.RegisterCreditNote` |
| Droit de timbre : espèces seulement, barème paramétrable (art. 100-I CT) ; déclaré à l'émission ou déterminé au règlement ; autre mode refusé sur une facture émise payable en espèces ; contre-passé par l'avoir ; jamais au registre TVA | `StampDutySchedule`, `Invoice.DeclareSettlementMethod`, `RecordSettlement`, `CreditNote.IssueAgainst` |
| Audit : `finance.customer.*`, `finance.invoice.created`, `.lines_updated`, `.issued`, `.paid`, `.cancelled`, `finance.credit_note.issued` ; `.reopened` par la trésorerie ; `documents.credit_note.rendered` au premier rendu du PDF d'avoir | `BillingService.WriteAuditAsync`, `TreasuryService.CancelReceiptAsync`, `DocumentService` |

## Limites connues

1. **Corrigé le 2026-12-08 (P1-1, P1-15)** : la facture d'avoir existe et une facture émise ne
   s'annule plus. Ce que l'avoir **ne fait pas**, à connaître :
   - **le stock** sorti à l'émission n'est pas réintégré (un retour de marchandise se saisit au
     module Stocks) ;
   - **aucun remboursement** n'est écrit en trésorerie : sur une facture `Paid`, l'avoir dit ce qui
     est dû au client, le décaissement reste à saisir ; une facture payée puis entièrement
     avoirée reste `Paid` ;
   - **pas de lien avec SIFEC** : l'avoir n'est pas transmis à la facturation électronique ;
   - **les tableaux de bord et rapports de chiffre d'affaires** (`FinanceKpiCalculator`,
     `GroupDashboardCalculator`, `ReportingService`) excluent une facture `Credited` mais ne
     retranchent pas un avoir **partiel** ; seules les créances (`ReceivablesService`), le CRM et
     le règlement lisent le reste dû. La balance âgée « à une date » retranche les avoirs émis
     **jusqu'à aujourd'hui**, pas seulement ceux antérieurs à la date ;
   - **identification figée** : l'avoir reprend le client et l'émetteur **de la facture
     corrigée**, pas le paramétrage du jour (à faire confirmer par l'expert-comptable) ;
   - **écran** : « Émettre un avoir » ne fait que l'avoir **total** ; l'avoir partiel passe par
     l'API. Les avoirs d'une facture ne sont pas listés à l'écran (seuls le cumul et le reste dû
     sont affichés), ni réimprimables autrement que par l'API `documents/credit-notes/{id}`.
2. **Factures émises annulées avant le 2026-12-08** : elles restent `Cancelled` avec leur ligne
   `Vente` au registre (TVA toujours déclarée). Aucune reprise automatique : à recenser
   (`status = 'Cancelled' AND number IS NOT NULL`) et à régulariser **par un avoir**, que la route
   admet sur ces factures. À décider avec l'expert-comptable, surtout si le mois est déjà déclaré.
3. **Corrigé le 2026-12-07** : la ligne `Vente` et l'audit `issued` sont écrits dans la
   transaction de l'émission ; un refus du registre laisse un brouillon sans numéro et le stock
   intact (`InvoiceIssuanceVatRegisterTests`). Reste sans preuve PostgreSQL : la retentative du
   numéro sur collision, qui tourne désormais dans cette transaction (points de sauvegarde
   automatiques d'EF Core).
4. **Corrigé le 2026-12-08 (P1-2)** : la numérotation est par établissement et par année (voir
   « Numérotation par établissement »). Restent : le préfixe ne se règle que par l'API (l'écran
   des unités ne l'affiche pas encore) ; l'émission avec sortie de stock ne réessaie pas sur
   collision (`409` rejouable) ; les pièces déjà émises restent dans l'ancienne série unique.
5. **Corrigé le 2026-12-08 (P1-3)** : le droit de timbre est calculé (voir « Droit de timbre »).
   Restent : pas d'écran pour le barème ni pour déclarer « payable en espèces » (l'écran
   Facturation émet sans mode de règlement, l'API seule le déclare) ; la déclaration G50 du droit
   collecté n'est pas produite ; les points à valider par l'expert-comptable. Le droit perçu est
   comptabilisé au crédit d'un compte d'État par les [écritures automatiques](ecritures-automatiques.md)
   (`18ec596`).
6. **Corrigé le 2026-12-08 (P1-12, `11b43e4`)** : l'année du numéro, la date de la ligne au registre
   TVA, la date d'encaissement et la date d'avoir sont prises à l'heure d'Alger (`BusinessClock`),
   plus en UTC.
7. **L'écran règle sans mode de paiement** : « Marquer payée » passe la facture à `Paid` sans
   encaissement en trésorerie (le serveur le signale). L'encaissement réel n'existe que par l'API.
   Ni paiement partiel, ni remboursement.
8. **NIF client facultatif**, même pour une entreprise ; l'émission ne l'exige pas et n'empêche pas
   de facturer un client désactivé après la création du brouillon.
9. **Concurrence partielle** : `Invoice` et `Customer` n'ont pas de jeton de concurrence. Seuls
   l'émission (index uniques), le règlement avec encaissement et l'avoir sont protégés ; la
   modification des lignes et l'annulation ne réaffirment pas le statut en base. Courses non
   testées.
10. **Périmètre d'unité partiel** : le filtre de périmètre (`UnitScopeEndpointFilter`) ne voit
    l'unité qu'à la création d'un brouillon et dans la liste filtrée par unité. La liste sans
    unité rend toutes les unités, et les actions par identifiant (lignes, émission, règlement,
    annulation, avoir) ne sont pas contrôlées (limites 1 et 2 de `docs/security.md`).
11. **Catalogue d'articles sans écran** : création et modification passent par l'API
    (`/catalog/articles`) ; le client lourd ne fait que le lire.
12. **Pas d'historique commercial** sur l'écran Clients, pourtant annoncé pour le module 9.2.
    Listes sans pagination.

## Preuves

### Écran Clients (`CustomersTabItem`)

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Billing/` |
| Application | `src/RaqmiSystem.Application/Billing/`, `src/RaqmiSystem.Infrastructure/Billing/` |
| API | `src/RaqmiSystem.Api/Endpoints/BillingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/CustomersView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BillingTests.cs`, `tests/RaqmiSystem.Tests/BillingEndpointTests.cs` |

### Écran Facturation (`InvoicesTabItem`)

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Billing/` |
| Application | `src/RaqmiSystem.Application/Billing/`, `src/RaqmiSystem.Infrastructure/Billing/` |
| API | `src/RaqmiSystem.Api/Endpoints/BillingEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829152320_P1WaveOneHardening.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829214749_GlobalSettings.cs` (instantané de l'émetteur), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905201326_SalesChain.cs` (code article, TVA figée, lien d'encaissement), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20261208100000_CreditNotes.cs` (avoirs, cumul crédité, statut `Credited` ; écrite à la main, `dotnet ef` étant bloqué sur le poste — validée par `PostgresMigrationTests` en CI), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20261211000100_InvoiceNumberingPerUnit.cs` (série par établissement : préfixes, index filtrés ; écrite à la main), `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20261211000200_StampDuty.cs` (droit de timbre ; écrite à la main) |
| Desktop | `src/RaqmiSystem.Desktop/Views/InvoicesView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/BillingTests.cs`, `tests/RaqmiSystem.Tests/BillingEndpointTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceIssuerIdentityTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceVatRegisterTests.cs`, `tests/RaqmiSystem.Tests/CreditNoteTests.cs`, `tests/RaqmiSystem.Tests/CreditNoteServiceTests.cs`, `tests/RaqmiSystem.Tests/InvoiceNumberingPerUnitTests.cs`, `tests/RaqmiSystem.Tests/Postgres/PostgresInvoiceNumberingConcurrencyTests.cs`, `tests/RaqmiSystem.Tests/StampDutyTests.cs`, `tests/RaqmiSystem.Tests/StampDutyBillingTests.cs` |

Les tests de domaine couvrent le NIF, les totaux aux trois taux, la précision, la TVA figée, les
instantanés, le numéro et les transitions. Les tests HTTP tournent sur SQLite en mémoire : cycle
brouillon, émission, règlement sans encaissement ; émission refusée sans `invoices.issue` ou sans
identité de l'établissement ; nom figé après renommage ; numéros successifs selon l'année
d'émission. Hors de cette liste : `SalesInvoicingTests`, `SalesPaymentTests`, `SalesEndpointTests`
(sortie de stock, encaissement réel) et `Postgres/PostgresConstraintTests.cs` (unicité du numéro
sur PostgreSQL). `InvoiceIssuanceVatRegisterTests` vérifie la ligne du registre à l'émission et
l'absence de toute écriture quand le registre la refuse. `CreditNoteTests` couvre les règles de
l'avoir (total, partiel, avoirs successifs soldés au centime, dépassement refusé, facture payée,
encaissement annulé après avoir total, refus d'annuler une facture émise) ;
`CreditNoteServiceTests` la ligne `Avoir` au registre, la séquence propre, la déclaration du mois
diminuée de l'avoir et l'absence de toute écriture quand le registre la refuse ;
`BillingEndpointTests` le refus d'annulation (`400`), le droit d'émission exigé (`403`),
l'avoir (`201`) et son PDF. **Non couverts** : l'activation d'un client, les courses
concurrentes, l'écran, le rendu visuel du PDF d'avoir.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) sur les deux onglets, ajouter la preuve PostgreSQL en
CI et un scénario e2e brouillon, émission, règlement, avoir, déclaration TVA ; faire relire par un
expert-comptable les mentions du PDF d'avoir et les règles de la limite 1.
