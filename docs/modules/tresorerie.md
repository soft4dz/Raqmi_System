# Encaissements & trésorerie (module 5)

## Objectif

Enregistrer les **encaissements** des unités hôtelières (espèces, carte, chèque, virement), tenir le
**référentiel des comptes bancaires et caisses**, et suivre les **ordres de paiement** du brouillon
au règlement, avec une approbation distincte. Le module trace et totalise. Il ne tient aucun solde,
ne passe aucune écriture comptable et n'émet aucun virement.

Écran : onglet `TreasuryTabItem` (« Encaissements & trésorerie »), vue `Views/TreasuryView.xaml`
(volets « Encaissements », « Ordres de paiement », « Comptes bancaires »).

## Ce qui est livré

| Fonction | Route (`/api/v1/treasury/...`) | Permission |
|---|---|---|
| Liste des comptes (actifs, ou tous avec `includeInactive=true`) | `GET bank-accounts` | `finance.treasury.read` |
| Détail d'un compte | `GET bank-accounts/{code}` | `finance.treasury.read` |
| Création, modification d'un compte | `POST bank-accounts`, `PUT bank-accounts/{code}` | `finance.bank_account.manage` |
| Activation, désactivation | `POST bank-accounts/{code}/activate`, `.../deactivate` | `finance.bank_account.manage` |
| Liste des encaissements (`from`, `to`, `hotelUnitCode`, `method`, `status`) | `GET receipts` | `finance.treasury.read` |
| Synthèse par mode de paiement | `GET receipts/summary` | `finance.treasury.read` |
| Détail d'un encaissement | `GET receipts/{id}` | `finance.treasury.read` |
| Saisie, modification d'un brouillon | `POST receipts`, `PUT receipts/{id}` | `finance.receipt.manage` |
| Confirmation, annulation motivée | `POST receipts/{id}/confirm`, `POST receipts/{id}/cancel` | `finance.receipt.manage` |
| Liste (`from`, `to`, `bankAccountCode`, `status`), détail des ordres | `GET payment-orders`, `GET payment-orders/{id}` | `finance.treasury.read` |
| Création d'un ordre de paiement | `POST payment-orders` | `finance.payment_order.manage` |
| Approbation | `POST payment-orders/{id}/approve` | `finance.payment_order.approve` |
| Règlement, annulation motivée | `POST payment-orders/{id}/pay`, `POST payment-orders/{id}/cancel` | `finance.payment_order.manage` |

Les clés historiques couvrent ces clés cibles (`PermissionRegistry`) : `treasury.read` la lecture,
`treasury.write` les trois clés `manage`, `treasury.approve` l'approbation. Rôles du jeu de sécurité
(`SecuritySeeder`) : `cashier` reçoit `treasury.read` et `treasury.write` ; `direction` et
`exploitation.control` reçoivent `treasury.read` et `treasury.approve` ; `reception` reçoit
`treasury.read` seul ; `system.administrator` reçoit tout. `unit.manager` et `reader` n'ont pas
accès à l'écran.

L'onglet « Ordres de paiement » ouvre aussi une demande de validation
(`POST /api/v1/approvals/instances`, `approvals.write`) : cette route appartient au module
Workflows & validations.

## Données et cycle de vie

Trois tables du schéma `finance` : `bank_accounts` (code unique en majuscules, libellé, banque,
numéro ≤ 34 caractères, actif ou non), `cash_receipts` (date, unité, mode, montant, référence,
compte, notes) et `payment_orders` (date d'ordre, bénéficiaire, montant, échéance, compte,
référence). Les encaissements portent une unité ; les comptes et les ordres n'en portent pas.

Deux sources créent des encaissements : la saisie à l'écran, et le règlement d'une facture avec un
mode de paiement (`BillingService.PayInvoiceAsync`), qui crée puis confirme l'encaissement par ce
module et le rattache à la facture (`invoices.cash_receipt_id`).

Dans une unité qui a une caisse active, un encaissement en espèces exige la **session de caisse**
ouverte de celui qui encaisse, et tout encaissement d'un caissier en session y est rattaché
(`cash_receipts.cash_session_id`) ; l'encaissement d'une session close est figé. Voir
[Sessions de caisse](sessions-de-caisse.md).

```mermaid
stateDiagram-v2
    state "Encaissement" as R {
        [*] --> Draft : saisie
        Draft --> Draft : modification
        Draft --> Confirmed : confirm
        Draft --> Cancelled : cancel avec motif
        Confirmed --> Cancelled : cancel avec motif
    }
    state "Ordre de paiement" as O {
        [*] --> OrderDraft : création
        OrderDraft --> Approved : approve (circuit si actif)
        Approved --> Paid : pay
        OrderDraft --> OrderCancelled : cancel avec motif
        Approved --> OrderCancelled : cancel avec motif
    }
```

`OrderDraft` et `OrderCancelled` correspondent aux statuts `Draft` et `Cancelled` de l'ordre.

## Règles

| Règle | Où |
|---|---|
| Montant strictement positif, doublé en base (`amount > 0`) | `CashReceipt`, `PaymentOrder` (`RequireStrictlyPositive`) ; `ck_*_amount_positive` |
| Référence obligatoire pour chèque et virement ; compte obligatoire pour carte, chèque, virement | `CashReceipt.RequiresReference`, `RequiresBankAccount` |
| Unité et compte doivent exister et être actifs à la saisie et à la modification | `TreasuryService.CheckHotelUnitAsync`, `CheckOptionalBankAccountAsync` |
| Seul un brouillon se modifie ; un encaissement confirmé ne s'annule qu'avec un motif | `CashReceipt.Update`, `CashReceipt.Cancel` |
| Échéance jamais antérieure à la date d'ordre ; compte actif à la création | constructeur `PaymentOrder` ; `TreasuryService.CreatePaymentOrderAsync` |
| Règlement après approbation seulement ; un ordre payé n'est plus annulable | `PaymentOrder.MarkPaid`, `PaymentOrder.Cancel` |
| Sans circuit actif, l'approbation passe ; avec un circuit actif, il faut une instance approuvée pour cet ordre | `TreasuryService.CheckApprovalCircuitAsync` (`IApprovalGate`) |
| Sans filtre de statut, la synthèse ne totalise que les encaissements `Confirmed` | `TreasuryService.GetReceiptSummaryAsync` |
| Code de compte unique ; une création concurrente perd la course et reçoit un 409 | `TreasuryService.CreateBankAccountAsync` (violation d'unicité) |
| Un seul encaissement par facture, en mémoire et en base | `Invoice.AttachCashReceipt` ; index `ux_invoices_cash_receipt_id` |
| Annuler l'encaissement d'une facture réglée la rouvre (`Issued`, détachée, de nouveau réglable), dans la même transaction `Serializable` | `TreasuryService.CancelReceiptAsync`, `Invoice.ReopenAfterReceiptCancelled` |
| Audit à chaque écriture (`finance.bank_account.*`, `finance.cash_receipt.*`, `finance.payment_order.*`, `finance.invoice.reopened`) | `TreasuryService.WriteAuditAsync` |
| Aucun jeton de concurrence optimiste (limite déclarée acceptée) | `CashReceiptConfiguration`, `PaymentOrderConfiguration` |

Les encaissements confirmés alimentent aussi le rapport par mode de paiement
(`ReportingService.BuildReceiptsByMethodAsync`) et trois files de l'accueil
(`HomeWorkQueueCatalog` : brouillons, encaissé du jour, ordres à régler).

## Limites connues

1. **Pas de clé d'idempotence** sur la création d'un encaissement ou d'un ordre : un envoi rejoué
   crée un doublon. La référence (numéro de chèque) n'est pas unique non plus
   (`docs/modules-catalog.md`, section du module 29).
2. **Corrigé le 2026-12-07** : annuler l'encaissement d'une facture réglée rouvre la facture
   (`Issued`, détachée de l'encaissement, de nouveau réglable, trace `finance.invoice.reopened`),
   dans la même transaction que l'annulation ; la créance revient en balance âgée
   (`SalesPaymentTests`). Un encaissement de guichet, sans facture, ne touche à rien.
3. **Aucun solde** de compte ou de caisse, pas de rapprochement bancaire, pas de prévision de
   trésorerie, alors que `docs/modules-catalog.md` les cite pour ce module. Pas de session de
   caisse (P1-13 de `docs/reorganisation/12-etat-des-lieux-decembre-2026.md`).
4. **Aucune écriture comptable** : ni l'encaissement confirmé ni l'ordre payé ne passent en
   comptabilité (P1-6). « Payer » un ordre ne fait que changer son statut.
5. Les règlements de folio et les acomptes du PMS **ne créent pas d'encaissement** : seuls la
   saisie et le règlement d'une facture avec mode de paiement en créent.
6. **Périmètre d'unité partiel** : `GET receipts` sans `hotelUnitCode` rend toutes les unités, et
   les routes par identifiant ne contrôlent pas l'unité (`docs/security.md`). Comptes et ordres
   n'ont pas d'unité : `treasury.read` les montre en entier, au profil `reception` compris
   (numéros de compte, bénéficiaires, montants).
7. **Séparation des tâches portée par les rôles seuls** : le domaine ne vérifie pas que
   l'approbateur diffère du créateur ou du payeur. Un rôle personnalisé, ou `system.administrator`,
   peut créer, approuver et payer le même ordre.
8. Un ordre de paiement **ne se modifie pas** : un brouillon erroné s'annule et se ressaisit.
   Désactiver un compte ne bloque ni la confirmation d'un encaissement déjà saisi ni le règlement
   d'un ordre déjà approuvé. Le numéro de compte n'est contrôlé qu'en longueur, pas en format RIB.
9. **Concurrence** : deux transitions simultanées sur le même document (payer et annuler un ordre
   approuvé, confirmer et annuler un brouillon) peuvent réussir toutes deux ; la dernière écriture
   l'emporte. Les invariants de statut ne protègent que des requêtes successives.
10. Le poste grise les boutons d'écriture d'après `treasury.write`, clé composite : un rôle
    personnalisé qui ne porte que `finance.receipt.manage` a l'API ouverte mais les boutons
    désactivés (`TreasuryView.xaml.cs`, `Initialize`). Les listes ne sont pas paginées.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Treasury` |
| Application | `src/RaqmiSystem.Application/Treasury`, `src/RaqmiSystem.Infrastructure/Treasury` |
| API | `src/RaqmiSystem.Api/Endpoints/TreasuryEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829150212_P1WaveOne.cs`, `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905201326_SalesChain.cs` (clé `invoices.cash_receipt_id`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/TreasuryView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/TreasuryTests.cs`, `tests/RaqmiSystem.Tests/TreasuryEndpointTests.cs`, `tests/RaqmiSystem.Tests/TreasuryApprovalGateTests.cs` |

`P1WaveOne` crée les trois tables. `P1WaveOneHardening` n'ajoute que des colonnes d'instantané
client à `finance.invoices`. Le lien facture → encaissement vient de `20260905201326_SalesChain.cs`.

`TreasuryTests` couvre les règles de saisie et les transitions des deux documents. Les tests
d'endpoint (SQLite en mémoire) couvrent le refus de modifier un encaissement confirmé, la synthèse
(confirmés seuls, annulés exclus) et le 403 sans `treasury.read`. `TreasuryApprovalGateTests`
couvre la garde du circuit au niveau du service. Ne sont pas couverts : les routes HTTP des ordres
(création, règlement, annulation), la modification d'un compte et les transitions concurrentes.
`SalesPaymentTests` couvre l'annulation d'un encaissement lié à une facture (réouverture, second
règlement) et celle d'un encaissement de guichet.

Reste à faire pour **Production Ready** : jouer le protocole de smoke test
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et un scénario e2e
(saisie, confirmation, synthèse ; ordre créé, approuvé, payé), puis traiter l'idempotence et les
transitions concurrentes.
