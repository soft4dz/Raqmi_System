# Fiscalité DGI & SIFEC (module 5.4)

## Objectif

Tenir les **registres TVA** de l'établissement, en tirer la **déclaration mensuelle** et sa
préparation au format **G50**, enregistrer les **retenues à la source** sur paiements fournisseurs,
produire une **liasse fiscale** annuelle simplifiée, et préparer la **facturation électronique
SIFEC**. Le module prépare et trace ; il ne dépose rien lui-même auprès de la DGI.

Écran : onglet `FiscaliteTabItem` (« Fiscalité DGI & SIFEC »), domaine cible 03 Finance.

## Ce qui est livré

| Fonction | Route (`/api/v1/fiscalite/...`) | Permission |
|---|---|---|
| Registre TVA ventes du mois | `GET registre-tva-ventes?year=&month=` | `finance.fiscal.read` |
| Registre TVA achats du mois | `GET registre-tva-achats?year=&month=` | `finance.fiscal.read` |
| Saisie manuelle d'une ligne d'achat | `POST registre-tva-achats` | `finance.fiscal.declare` |
| Import des bons de commande reçus du mois | `POST registre-tva-achats/import?year=&month=` | `finance.fiscal.declare` |
| Historique des déclarations | `GET declarations` | `finance.fiscal.read` |
| Calcul de la déclaration du mois | `POST declarations/calculate?year=&month=` | `finance.fiscal.declare` |
| Export G50 (CSV) | `POST teledeclarations/export-g50?year=&month=` | `finance.fiscal.declare` |
| Report de la référence DGI après dépôt | `POST teledeclarations/{id}/marquer-declaree` | `finance.fiscal.declare` |
| Retenues à la source | `GET` / `POST retenues-source` | lecture / `finance.fiscal.declare` |
| Liasse simple / avancée | `GET liasse?year=`, `POST liasse/generer`, `POST liasse/generer-avancee` | lecture / `finance.fiscal.declare` |
| SIFEC : tableau de bord, transmissions, envoi unitaire ou par lot | `GET sifec/hub`, `GET sifec/factures`, `POST sifec/factures/...` | lecture / `finance.sifec.manage` |
| SIFEC : configuration et test de connexion | `GET` / `PUT sifec/config`, `POST sifec/config/test-connexion` | `finance.sifec.manage` |

Rôles du jeu de sécurité : le profil financier reçoit `finance.fiscal.read` et
`finance.fiscal.declare` ; le profil de lecture reçoit `finance.fiscal.read` ; **SIFEC est réservé
à `system.administrator`**, comme dans l'ancien produit.

## Comment les registres sont alimentés

- **Ventes** : une ligne `Vente` est écrite par `BillingService.IssueInvoiceAsync` une fois le
  numéro définitif de la facture connu, **dans la transaction de l'émission** (avec la sortie de
  stock s'il y en a une) : une facture émise figure au registre, ou rien n'est émis. Si l'écriture
  au registre échoue, la facture reste un brouillon sans numéro et le stock n'a pas bougé
  (`InvoiceIssuanceVatRegisterTests`, corrigé le 2026-12-07).
- **Avoirs** : une ligne `Avoir` est écrite par `BillingService.IssueCreditNoteAsync`, **dans la
  transaction de l'avoir** (corrigé le 2026-12-08, P1-15). Ses montants sont ceux de l'avoir
  (positifs), sa pièce est le numéro `AV-…`, sa date est **la date d'émission de l'avoir** (jour
  UTC) : l'avoir diminue le mois où il est émis, pas le mois de la facture corrigée. La ligne
  reste rattachée à la facture d'origine (`InvoiceId`). Si l'écriture échoue, ni l'avoir ni le
  nouveau statut de la facture ne sont enregistrés (`CreditNoteServiceTests`).
- **Achats** : une ligne `Achats` est écrite à **chaque réception** de bon de commande
  (`PurchasingService.ReceiveOrderAsync`), sur la base réellement reçue ; l'import par lot ignore
  tout bon déjà présent au registre (clé `PurchaseOrderId`), il ne double donc jamais une ligne ; la
  saisie manuelle couvre le reste.

Les montants du registre sont **toujours positifs** (contraintes `ck_vat_*_amounts`). Le type de
mouvement porte le signe : une ligne `Avoir` **diminue** la base et la TVA collectée. Toute lecture
agrégée passe par `Infrastructure/Fiscalite/VatSalesTotals.cs`, partagé par la déclaration et la
liasse.

## Règles de calcul

| Grandeur | Règle | Où |
|---|---|---|
| Solde du mois | TVA collectée − TVA déductible − crédit antérieur ; positif = dû, négatif = crédit reporté | `VatDeclaration.Calculate` |
| Crédit antérieur | valeur absolue du solde de la **dernière** déclaration antérieure, s'il est négatif | idem |
| Recalcul | un mois non déclaré est remplacé (télé-déclarations liées supprimées) ; un mois **déclaré** est figé (`409`) | `VatDeclarationService` |
| Retenue à la source | `arrondi(base × taux / 100)` au centime, taux par défaut 15 %, borné à ]0 ; 100] | `WithholdingTaxEntry.ComputeAmount` |
| Liasse simple | CA HT, TVA collectée, résultat simplifié = CA HT × 15 % | `FiscalReturn.GenerateSimple` |
| Liasse avancée | 9 lignes ; IBS **estimé** à 26 % du résultat, jamais négatif | `FiscalReturn.GenerateAdvanced` |

Le fichier G50 a cinq colonnes (`BASE_HT_VENTES,TVA_COLLECTEE,TVA_DEDUCTIBLE,CREDIT_ANTERIEUR,
SOLDE_A_PAYER`) et des montants au point décimal, **quelle que soit la culture du serveur**.

## Limites connues (à lire avant tout usage réel)

1. **SIFEC production n'existe pas** : en mode production, chaque envoi échoue avec un message
   explicite ; seul le mode bac à sable simule une acceptation. Aucun succès n'est jamais simulé en
   production.
2. **Le G50 est une préparation**, pas un dépôt électronique : l'utilisateur dépose sur le portail
   de la DGI, puis reporte la référence obtenue.
3. **La liasse est simplifiée** : le résultat « simplifié » (15 % du CA) et l'IBS estimé ne sont pas
   une liquidation officielle.
4. **Avoirs : règles à faire valider** (facture d'avoir livrée le 2026-12-08, P1-1 / P1-15) :
   rattachement au mois d'émission de l'avoir (et non à celui de la facture), TVA d'un avoir
   partiel calculée au prorata puis bornée au reste (le dernier avoir prend le reste exact au
   centime), mentions du PDF « FACTURE D'AVOIR ». Les **factures émises puis annulées avant le
   2026-12-08** gardent leur ligne `Vente` : à régulariser par un avoir, après décision de
   l'expert-comptable si le mois est déjà déclaré. Les avoirs ne sont pas transmis à SIFEC.
5. **TVA déductible à la réception** : elle naît de la réception du bon de commande, pas de la
   facture fournisseur. À faire valider par un expert-comptable.
6. **Les taux, la règle de crédit et les codes G50/G4/G29** reprennent l'ancien produit ; ils
   doivent être validés par un expert-comptable avant le premier dépôt réel.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Fiscalite/` |
| Application | `src/RaqmiSystem.Application/Fiscalite/`, `src/RaqmiSystem.Infrastructure/Fiscalite/` |
| API | `src/RaqmiSystem.Api/Endpoints/FiscaliteEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260905214542_FiscaliteModule.cs` (schéma `fiscalite`) |
| Desktop | `src/RaqmiSystem.Desktop/Views/FiscaliteView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/FiscaliteDomainTests.cs`, `tests/RaqmiSystem.Tests/FiscaliteServiceTests.cs`, `tests/RaqmiSystem.Tests/InvoiceIssuanceVatRegisterTests.cs`, `tests/RaqmiSystem.Tests/CreditNoteServiceTests.cs` (avoir au registre et déclaration du mois diminuée) |

Les tests de service tournent sur SQLite en mémoire : contraintes, clés étrangères vers les
factures, agrégations par période, avoir, report de crédit, mois déclaré figé, export G50 et QR
SIFEC sous culture `fr-FR`, mode bac à sable et mode production.

Reste à faire pour **Production Ready** : jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter les tests d'endpoint et la preuve PostgreSQL en
CI, et faire valider les règles ci-dessus.
