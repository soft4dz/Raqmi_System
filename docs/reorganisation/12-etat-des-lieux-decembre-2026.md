# 12 — État des lieux et ce qui manque (décembre 2026)

**Révision analysée :** `main` = `b412b8c` (dernier commit du 9 septembre 2026)
**Date :** 7 décembre 2026
**Méthode :** compilation et tests rejoués sur la révision, garde de maturité exécuté, constats de
l'avis d'architecte (`08-avis-etat-du-projet.md`) et du coffre d'analyse revérifiés dans le code.
Chaque affirmation ci-dessous donne sa preuve (fichier, commande ou chiffre mesuré).

Le [journal d'avancement](#6-journal-davancement) en fin de document est tenu à jour à chaque lot
poussé sur GitHub.

---

## 1. En une phrase

Le socle technique est solide et vert (1 283 tests passent, 0 avertissement), mais le produit n'a
encore **aucun écran au niveau « Production Ready »**, le garde de maturité est **rouge** depuis
l'arrivée du module Fiscalité, et une tolérance documentaire **expire le 31 décembre 2026** : sans
action, la CI cassera sur 21 écrans de plus le 1er janvier.

## 2. Ce qui a été mesuré

| Mesure | Résultat | Commande |
|---|---|---|
| Compilation de la solution (Release) | ✅ 0 erreur, 0 avertissement | `dotnet build RaqmiSystem.sln -c Release` |
| Suite de tests | ✅ 1 283 réussis, 12 ignorés (PostgreSQL sans base), 0 échec | `dotnet test tests/RaqmiSystem.Tests` |
| Garde de maturité | ❌ **1 échec** : `FiscaliteTabItem` sans fiche de preuves | `tools/check-module-readiness.ps1` |
| Écrans | 31 : 30 Functional (dont **21 par tolérance** documentaire), 0 Production Ready | idem |
| Catalogue | 50 modules : 32 Disponibles, **18 Planifiés** | `src/RaqmiSystem.Desktop/ModuleCatalog.cs:46-49` |
| Dates « du jour » calculées en UTC | 18 occurrences de `DateOnly.FromDateTime(DateTime.UtcNow)` | `git grep` |

## 3. Ce qui manque — par priorité

### 🔴 P0 — Bloquant à court terme

| # | Manque | Preuve | Conséquence |
|---|---|---|---|
| P0-1 | Le module **Fiscalité** (TVA, G50, retenues, liasse, SIFEC) n'a **aucun test** ni fiche de preuves | `tests/` ne contient aucun test Fiscalité ; `tools/readiness/screens.json` n'a pas d'entrée `FiscaliteTabItem` | Garde de maturité rouge ; calculs fiscaux jamais vérifiés |
| P0-2 | **Défauts de calcul Fiscalité** trouvés en écrivant ces tests | voir § 4 | Montants faux ou export G50 illisible selon le poste |
| P0-3 | **21 fiches de module** manquantes, tolérées jusqu'au **31/12/2026** | `tools/readiness/screens.json` → `documentationGrace` | La CI échoue le 1er janvier 2027 |
| P0-4 | Le garde de maturité **ne tourne pas sur `main`** | `.github/workflows/stabilization.yml` : `push` limité à `stabilization/**` et `reorg/**` | Un commit direct sur `main` peut casser la maturité sans alerte |
| P0-5 | **Une vingtaine de modules hors de `main`** : la branche `feat/appels-offres-materiels-et-systeme-design` (1 commit, ~354 fichiers) n'est ni fusionnée ni vérifiée | `git rev-list --count origin/main..origin/feat/appels-offres-materiels-et-systeme-design` = 1 | Décision de propriétaire : fusionner, découper ou abandonner |

### 🟠 P1 — Avant un premier client réel

**Conformité algérienne**

| # | Manque | Preuve |
|---|---|---|
| P1-1 | Pas de **facture d'avoir** ; une facture émise reste simplement annulable | `src/RaqmiSystem.Domain/Billing/Invoice.cs` → `Cancel()` accepte `Issued` |
| P1-2 | **Numérotation** des factures par année seulement, pas par établissement | `BillingService.NextIssueSequenceAsync` filtre sur `IssuedYear` |
| P1-3 | **Droit de timbre** non calculé (seulement mentionné dans le texte du PDF) | `Application/Documents/InvoiceDocumentDefaults.cs:17` |
| P1-4 | **IRG** : l'abattement est retranché de la base imposable — à faire valider par un expert-comptable | `Domain/HumanResources/AlgerianPayrollEngine.cs:91` |
| P1-5 | Fiche de police et taxe de séjour automatique absentes | module Hébergement |
| P1-6 | Aucune écriture comptable automatique depuis les modules, pas d'états financiers | module Comptabilité |

**Exploitation et sécurité**

| # | Manque | Preuve |
|---|---|---|
| P1-7 | Pas de **script de restauration** ni de mise à jour du serveur | `deploy/backup`, `deploy/onpremise` : sauvegarde seulement |
| P1-8 | **Purge du journal d'audit** non tracée et possible dès 1 jour | `Api/Endpoints/AuditEndpoints.cs:47-61` |
| P1-9 | Pas de **limitation de débit** sur la connexion | aucun `AddRateLimiter` dans `src/` |
| P1-10 | `AllowedHosts: "*"` en production | `Api/appsettings.Production.json:13` |
| P1-11 | Version écrite en dur `1.0.0-alpha` | `Api/Program.cs:120` |
| P1-12 | « Date du jour » en UTC au lieu de l'heure d'Alger (décalage d'une heure, journée fausse entre 23 h et minuit) | 18 occurrences |
| P1-13 | Pas de session de caisse | flux d'encaissement |
| P1-14 | Derrière le proxy Caddy, l'API ne lit pas l'adresse transmise (`X-Forwarded-For`) : le journal d'audit enregistre l'adresse du proxy pour tout le monde | `Api/Program.cs` sans `UseForwardedHeaders`, `deploy/Caddyfile` |
| P1-15 | L'**annulation d'une facture émise** ne contre-passe pas sa ligne du registre TVA : la TVA reste déclarée | `BillingService.CancelInvoiceAsync` n'écrit rien au registre ; à traiter avec l'avoir (P1-1) |

### 🟡 P2 — Dans la durée

- Logique métier logée dans `Infrastructure` (services EF) plutôt que dans `Application`.
- Client WPF sans ViewModel ni test d'interface.
- Pas d'OpenAPI publié, pagination partielle.
- Pas d'interface en arabe.
- `LangVersion=preview` ; code non compilé dans `staging/`.
- README et `docs/roadmap.md` en retard sur le code (le README parle encore d'un « socle »).
- **Aucun écran n'a été ouvert et validé** selon le protocole `docs/stabilization/module-readiness.md`
  (preuve `smoke` nulle partout) : c'est la marche vers Production Ready.

## 4. Défauts trouvés dans le module Fiscalité

Trouvés en écrivant les premiers tests du module (P0-1) ; corrigés dans le même lot.

| Défaut | Fichier | Exemple |
|---|---|---|
| La retenue à la source est arrondie **avant** la division par 100 : le montant sort avec 4 décimales | `Domain/Fiscalite/FiscaliteModels.cs` → `WithholdingTaxEntry.ComputeAmount` | base 33,33 × 15 % → 4,9995 au lieu de 5,00 |
| L'export **G50** (CSV séparé par des virgules) formate les montants selon la culture du serveur | `Infrastructure/Fiscalite/VatDeclarationService.cs` → `BuildG50Csv` | sur un serveur en `fr-FR` : `1234,56` → colonnes décalées |
| L'empreinte et le QR **SIFEC** dépendent de la même culture | `Infrastructure/Fiscalite/SifecService.cs` → `BuildPayload` | même facture, empreinte différente selon le poste |
| Une ligne d'**avoir** du registre des ventes est **ajoutée** à la TVA collectée au lieu d'en être retranchée | `VatDeclarationService`, `FiscalReturnService` | latent tant que l'avoir n'existe pas (P1-1), faux dès qu'il existera |

## 5. Ce qui a été corrigé depuis l'avis du 4 septembre

Session qui expirait à 60 minutes · droits PostgreSQL manquants sur 4 schémas · folio jamais
facturable · aucun document imprimable · utilisateurs non rattachés à une unité · délai HTTP de
100 s · CI absente des branches de travail · balance auxiliaire fausse et périodes comptables.

## 5 bis. Défauts trouvés en écrivant les 21 fiches de module (P0-3)

Écrire chaque fiche a obligé à relire le code de l'écran de bout en bout. Les défauts ci-dessous en
sont sortis. **État** : *corrigé* (dans ce lot, avec un test) ; *vérifié* (relu dans le code, pas
encore corrigé) ; *signalé* (relevé pendant la rédaction, à confirmer avant correction).

| Défaut | Où | État |
|---|---|---|
| Un relevé HACCP transcrit à l'heure locale (+01:00) part en erreur 500 sur PostgreSQL | `KitchenService.CreateReadingAsync` | corrigé |
| Un compte restreint à une unité lit la clôture journalière de toutes les autres (paramètre de route mal nommé, ignoré par le filtre de périmètre) | `ClosingEndpoints.cs`, `GET /closing/daily/{date}/{unité}` | corrigé |
| Purge d'audit : erreur 500 au-delà d'environ 739 000 jours ; trace écrite sous une entité inexistante (`security.audit_logs`) | `AuditEndpoints.cs`, `AuditQueryService.cs` | corrigé |
| La ligne `Vente` du registre TVA est écrite **après** l'enregistrement de la facture : un échec entre les deux laisse une facture émise absente du registre | `BillingService.IssueInvoiceAsync` | corrigé (ligne écrite dans la transaction d'émission) |
| Annuler un encaissement rattaché à une facture laisse la facture « Payée » | `TreasuryService.CancelReceiptAsync` | corrigé (la facture est rouverte) |
| L'état « Inspectée » d'une chambre s'obtient sans la permission d'inspection | `HousekeepingEndpoints.cs`, `POST rooms/{roomId}/condition` | corrigé |
| L'occupation du tableau de bord PDG compte les demandes (`Inquiry`) comme des chambres occupées | `GroupDashboardCalculator`, `GroupDashboardService` | corrigé |
| Le module MICE n'écrit rien au journal d'audit | `Infrastructure/Mice` | corrigé |
| `dashboard.read` et `reports.read` exposent des chiffres de trésorerie et de créances à des rôles qui n'ont pas `treasury.read` ni `receivables.read` | `PilotageEndpoints`, `ReportingService` | signalé |
| Facturation d'un événement MICE non atomique (deux appels simultanés, deux factures) | `MiceService.InvoiceEventAsync` | signalé |
| Approbation d'un bon de commande sans transaction ni contrôle du statut en base | `PurchasingService.ApproveOrderAsync` | signalé |
| Housekeeping : l'audit est écrit avant la capture des conflits d'unicité, qui sortent en 500 | `HousekeepingService` | signalé |
| Migration `WavePmsFrontOffice` : les plans tarifaires existants reçoivent des énumérations vides | `20260901130154_WavePmsFrontOffice.cs` | signalé |
| Une sauvegarde de plus de 30 s est abandonnée par le poste alors que le serveur accorde 15 min | `RaqmiApiClient.cs`, `BackupService.cs` | signalé |

Chaque fiche (`docs/modules/*.md`, section « Limites connues ») détaille aussi les manques
fonctionnels de son écran ; ils ne sont pas recopiés ici.

## 6. Journal d'avancement

Chaque ligne correspond à un commit de la branche `claude/project-analysis-progress-b54f57`.

| Date | Lot | Résultat |
|---|---|---|
| 2026-12-07 | Rapport d'analyse (ce document) | ✅ |
| 2026-12-07 | P0-1 / P0-2 : 26 tests Fiscalité, correction des 4 défauts du § 4 | ✅ 1 309 tests verts |
| 2026-12-07 | P0-1 : fiche `docs/modules/fiscalite.md`, entrée `screens.json` | ✅ garde de maturité **vert** : 31 écrans Functional, 0 échec |
| 2026-12-07 | P0-4 : garde de maturité à chaque `push` sur `main` | ✅ `.github/workflows/stabilization.yml` |
| 2026-12-07 | P1-8 : purge d'audit bornée à 30 jours côté serveur et tracée (`audit.purged`) | ✅ testée (refus en SQLite, purge réussie en PostgreSQL CI) |
| 2026-12-07 | P1-9 : limitation des tentatives de connexion par adresse (429 + `Retry-After`) | ✅ 1 313 tests verts |
| 2026-12-07 | P0-3 : 21 fiches de module (18 fichiers), grâce documentaire vidée, preuves de migration corrigées | ✅ garde vert, y compris avec `-AsOf 2027-01-01` |
| 2026-12-07 | Défauts du § 5 bis : HACCP, périmètre de la clôture, purge d'audit | ✅ corrigés avec tests |
| 2026-12-07 | Défauts vérifiés du § 5 bis : encaissement annulé, ligne TVA, inspection, occupation PDG, audit MICE | ✅ 1 326 tests verts ; 8 des 14 défauts du § 5 bis traités |
| 2026-12-08 | Défauts signalés du § 5 bis : housekeeping (409 sans audit orphelin), reprise des plans tarifaires (migration `20261208120000_RatePlansEnumBackfill`), délai de sauvegarde du poste (17 min pour la sauvegarde, 30 s ailleurs) | ✅ confirmés et corrigés avec tests ; CI verte |
| 2026-12-08 | Défauts signalés du § 5 bis : chiffres de trésorerie et de créances retirés sans la permission source (dashboards, rapports « encaissements » et « balance âgée » en 403), facturation MICE atomique, approbation d'un bon de commande en transaction | ✅ confirmés et corrigés avec tests ; **14 des 14 défauts du § 5 bis traités** |
| 2026-12-08 | P1-12 : `BusinessClock` (Africa/Algiers, repli +01:00) ; une trentaine de « date du jour » UTC remplacées dans `src` et les tests | ✅ sauf `BillingService` (lot facture d'avoir en cours) |
| 2026-12-08 | Même défaut que le housekeeping dans `UpdateRoomAsync` (code interne en double → 500) | ✅ 409, test |
| 2026-12-08 | P1-7 : `restore-raqmi.ps1` (sur site), `pg-restore.sh` (Docker), `update-server.ps1`, exercice sauvegarde → restauration en CI ; connexion des migrations de `install-server.ps1` corrigée | ✅ scripté et exercé en CI ; **restauration sur le serveur pilote encore à jouer** (`docs/modules/sauvegarde.md`) |
| 2026-12-08 | P1-1 / P1-15 : facture d'avoir (`AV-année-séquence`, totale ou partielle), ligne `Avoir` au registre TVA dans la même transaction, annulation réservée aux brouillons, PDF « FACTURE D'AVOIR » ; migration `20261208100000_CreditNotes` | ✅ CI verte (migration PostgreSQL, modèle sans dérive) ; `BillingService` passé à l'heure d'Alger |
| 2026-12-08 | Test KPI instable (identifiants de chambre tirés de `string.GetHashCode`, collision 1 fois sur 256) ; exercice de restauration en CI sans `dotnet restore` | ✅ corrigés, CI verte |
| 2026-12-08 | P0-5 : branche `feat/appels-offres-materiels-et-systeme-design` découpée en 12 commits sur `feature/decoupage-modules` (migrations renumérotées `20261209000100` à `…1200`, après celles du 8 décembre) ; 54 modules, 53 écrans fonctionnels | ✅ CI verte à chaque lot ; journal détaillé dans `13-decoupage-appels-offres.md` ; fusionnée dans la branche de travail (`7265bfb`), CI verte |
| 2026-12-08 | P0-5, relecture des cinq points ouverts : Designers intermédiaires vérifiés contre le comparateur d'EF (test permanent) ; remappage des anciens identifiants `20260909…` (`remap-decoupage-migrations.sql`, joué par `update-server.ps1`) ; test PostgreSQL du convertisseur `UtcInstant` ; date du pointage et trois autres dates UTC passées à `BusinessClock` ; textes POS | ✅ détail dans `13-decoupage-appels-offres.md` § « Relecture après fusion » |
| 2026-12-08 | Jeu de démonstration : trois défauts du script de semis corrigés (collisions de variables PowerShell, débordement des numéros RH, POST sans corps refusés en 415 qui laissaient les factures en brouillon) | ✅ base de démonstration recréée et semée de bout en bout |
| 2026-12-08 | Cahier des charges des six sous-modules planifiés de « Mon espace » (sécurité du compte, préférences, favoris, délégations, messagerie, agenda) | 📝 proposition dans `14-cahier-des-charges-mon-espace.md`, **à valider avant tout développement** (8 décisions en § 8) |
| 2026-12-08 | Cahier des charges de « Mon espace » validé. Lot 1 **Ma sécurité** (module 1.6, onglet 54) : session par famille de jetons avec le poste déclaré (migration `20261210000100_AccountSessions`), historique des connexions, déconnexion d'un poste ou de tous les autres ; un compte verrouillé ne renouvelle plus ; « Se déconnecter » ferme la session côté serveur | ✅ fiche `docs/modules/ma-securite.md` ; readiness 54 écrans Functional ; suite 1 497 tests verts, 18/18 tests PostgreSQL réels, migration appliquée sur la base de démonstration |
| 2026-12-08 | Lot 2 **Mes préférences** (module 1.7, onglet 55) : écran d'accueil, unité par défaut, apparence et densité qui suivent le compte (le poste peut les forcer, nouveau choix « Selon mon compte »), format des nombres « 1 234,56 » sur tous les postes, natures d'alerte coupées sauf les urgentes (migration `20261210000200_UserPreferences`) | ✅ fiche `docs/modules/mes-preferences.md` ; readiness 55 écrans Functional ; suite 1 510 tests verts (18 ignorés), 18/18 tests PostgreSQL réels, migration appliquée sur la base de démonstration et sonde de bout en bout |
| 2026-12-08 | Lot 3 **Mes favoris** (module 1.8, onglet 56) : étoile à côté du fil d'Ariane, section « Mes favoris » en tête de la barre latérale et sur l'accueil, écran de rangement (glisser-déposer et clavier) ; 20 favoris visibles au plus, un favori dont le droit est retiré est masqué et garde sa place (migration `20261210000300_UserFavorites`). En passant : les boutons « Mes préférences » et « Ma sécurité » de l'accueil mènent aux écrans 1.7 et 1.6, et un test du lot 2 qui dépendait de l'ordre de deux codes tirés au hasard est corrigé | ✅ fiche `docs/modules/mes-favoris.md` ; readiness 56 écrans Functional ; suite 1 527 tests verts (18 ignorés), 19/19 tests PostgreSQL réels (dont la contrainte des favoris), migration `20261210000300_UserFavorites` appliquée sur la base de démonstration et sonde de bout en bout |
| 2026-12-08 | Lot 4 **Mes délégations** (module 1.9, onglet 57) : confier ses validations pendant une absence (un rôle ou tous, 90 jours au plus, sans chaîne ni chevauchement), file du délégataire marquée « par délégation de X », décision tracée « Y pour le compte de X » (migration `20261210000400_ApprovalDelegations`), révocation par le délégant ou un administrateur (nouvelle clé `workflow.delegation.manage`). Règle nouvelle pour toutes les demandes (décision 4) : celui qui ouvre une demande ne la valide plus, ni en propre ni par délégation. En passant : le jeu de démonstration n'activait jamais le circuit CIR-PAIEMENT et n'ouvrait donc aucune demande ; il l'active, ouvre ses demandes avec l'administrateur et pose une délégation de sept jours | ✅ fiche `docs/modules/mes-delegations.md` ; readiness 57 écrans Functional ; suite 1 550 tests verts (20 ignorés), 20/20 tests PostgreSQL réels (dont les contraintes des délégations), migration appliquée sur la base de démonstration ; sonde de bout en bout : refus attendus (409, 400, 403) et une demande validée par délégation |
| 2026-12-08 | Lot 5 **Messagerie interne** (module 1.10, onglet 58) : conversations entre comptes actifs, de préférence rattachées à un dossier (« Discuter de ce dossier » sur les factures fournisseurs), messages immuables que seul l'auteur retire (trace « message retiré »), liens vers des pièces GED lisibles par tous les participants, accusé de lecture par participant. Nouveau schéma `messaging` (migration `20261210000500_Messaging`, quatre tables). Seuls les participants lisent, administrateurs compris (404) ; audit sans le texte ; rétention par la purge du journal d'audit. Compteur de non-lus relevé toutes les 60 s (seule route : `/messaging/unread-count`) dans la barre latérale et « Mon espace ». Nouvelle clé `messaging.conversation.use`, semée dans tous les profils | ✅ fiche `docs/modules/messagerie-interne.md` ; readiness 58 écrans Functional ; suite et tests PostgreSQL réels (dont les contraintes du schéma `messaging`) verts en intégration continue |
| 2026-12-08 | Lot 6 **Mon agenda** (module 1.11, onglet 59) : événements personnels (titre, début et fin à l'heure d'Alger, journée entière, lieu, note, rappel) visibles par leur seul auteur, administrateurs compris (404) ; échéances de l'ERP en lecture seule — anomalies affectées, instructions non accusées, ordres de travail, échéances réglementaires, contrats et factures fournisseurs, ordres de paiement, MICE, absences validées et fins de CDD — chacune filtrée par la clé de lecture de son module et par les unités du compte, et ouvrant son écran. Nouveau schéma `workspace` (migration `20261210000600_Agenda`, table `calendar_events`). Rappels calculés à la lecture : alerte de nature `Agenda` dans « Mes alertes » et compteur de la barre latérale relevé toutes les 60 s (seule route : `/workspace/agenda/reminders/due-count`). Vues jour, semaine et mois, « 14 prochains jours », couleur par famille de sources. Nouvelle clé `workspace.agenda.use`, semée dans tous les profils ; audit `agenda.*` sans le titre | ✅ fiche `docs/modules/mon-agenda.md` ; readiness 59 écrans Functional ; suite 1 577 tests verts (22 ignorés), 22/22 tests PostgreSQL réels (dont les contraintes du schéma `workspace`) en intégration continue (run 48157042301) |
| 2026-12-09 | P1-2 **numérotation par établissement** : `FAC-{préfixe}-{année}-{séquence}` et `AV-…`, une série par unité et par année, sans trou ni doublon sous concurrence, anciens numéros inchangés (migration `20261211000100_InvoiceNumberingPerUnit`) | ✅ CI verte sur sa branche ; le préfixe ne se règle que par l'API |
| 2026-12-09 | P1-3 **droit de timbre** sur les règlements en espèces (code du timbre art. 100-I, LF 2025), barème paramétrable, ligne sur la facture, l'avoir et le PDF, hors TVA (migration `20261211000200_StampDuty`) | ✅ CI verte ; points à valider par un expert-comptable dans `docs/modules/facturation-clients.md` |
| 2026-12-09 | P1-4 **IRG** : le calcul était faux, corrigé et chiffré sur des bulletins types (migration `20261211000300_PayrollIrg`) | ✅ CI verte ; questions à l'expert-comptable dans `docs/modules/paie-irg-controle.md` |
| 2026-12-09 | P1-5 **fiche de police et taxe de séjour** : fiche voyageur à l'arrivée, registre, taxe automatique au folio, état pour la commune (migration `20261211000400_PoliceFormTouristTax`) | ✅ CI verte |
| 2026-12-09 | P1-6 **écritures comptables automatiques** (SCF) : factures, avoirs, encaissements, factures fournisseurs, idempotentes et équilibrées, balance et grand livre (migration `20261211000500_AutomaticPostings`) | ✅ CI verte ; choix de comptes à valider par un expert-comptable |
| 2026-12-09 | P1-13 **sessions de caisse** : ouverture avec fond, encaissements rattachés, clôture avec comptage et écarts, validation par un responsable, onglet 60 (migration `20261211000600_CashSessions`) | ✅ CI verte |
| 2026-12-09 | P1-14 et P1-10 : adresse réelle derrière Caddy (`ForwardedHeaders`, proxys de confiance seulement) ; `AllowedHosts` renseigné par les scripts d'installation et de mise à jour | ✅ CI verte ; pile Docker non lancée |
| 2026-12-09 | P1-11 : version centralisée et lue à l'exécution (API et poste), plus de `1.0.0-alpha` en dur | ✅ CI verte ; installeur et image Docker non construits |
| 2026-12-09 | Fusion des huit branches P1 dans la branche de travail (`d2c60d3`) : conflits facture/avoir/service de facturation entre P1-2 et P1-3, tests PostgreSQL ; Designers de migration rechaînés dans l'ordre (chacun décrit le modèle après sa migration, le dernier égale le snapshot) | ✅ compilation 0 avertissement, maturité OK (60 écrans) ; CI de la branche fusionnée : 1 échec sur 1 735 (encaissement espèces avec droit de timbre : interaction P1-3 × P1-6), corrigé par `18ec596` (timbre au crédit d'un compte d'État paramétrable), CI verte : 1 712 réussis sur 1 740, PostgreSQL 28/28 |
| 2026-12-09 | Cohérence de la documentation avec le code, relevée en resynchronisant le coffre d'analyse : `docs/postgresql.md` (4 schémas au tableau et 20 au texte, contre **32 schémas et 185 tables** migrés ; le tableau de deux tables « actuelles » retiré, les scripts SQL d'origine marqués historiques) ; `facturation-clients.md` (le droit de timbre est comptabilisé depuis `18ec596`, les dates de facturation sont à l'heure d'Alger depuis `11b43e4`) ; `factures-fournisseurs.md` (alimentation comptable = module 5.6, et la facture approuvée y devient une écriture depuis P1-6) ; commentaires de `ModuleCatalog.cs` (« 49 modules ») ; preuves de l'écran RH complétées des tests IRG de P1-4 | ✅ maturité OK (60 écrans, et au 1er janvier 2027), compilation sans avertissement ; aucune ligne de code exécutable modifiée |
| 2026-12-10 | Client WPF : la bascule clair / sombre repeint **tous** les écrans à chaud, sans redémarrage. Avant, les 57 écrans créés au démarrage gardaient leurs couleurs : 1 026 références `{StaticResource}` aux 105 couleurs du thème (61 fichiers XAML) passées en `{DynamicResource}` ; une soixantaine de couleurs copiées en code-behind (`(Brush)FindResource`, planning hébergement et PMS, agenda, accueil, badges) posées par `SetResourceReference` ; les couleurs des indicateurs (KPI) et de la légende PMS portées par leur NOM via une nouvelle propriété attachée `ThemeKey`. Le message « les écrans déjà ouverts la prendront au prochain démarrage » et `ThemeManager.RedemarrageConseille` disparaissent. Garde `ThemeDynamicReferenceGuardTests` (4 tests sur les sources, vérifié sur fichiers piégés). Relevé à l'écran en sombre : la zone de saisie du sélecteur de date gardait le blanc système de Windows (texte clair illisible). Le thème redéfinit désormais le modèle du `DatePicker` et de son `DatePickerTextBox` ; le calendrier déroulant reste natif (clair). Charte § 1.2 « Les deux apparences » réécrite | ✅ 1 716 tests réussis sur 1 744, 0 échec ; maturité OK (60 écrans) ; bascule sombre → clair constatée à l'écran (PMS, barre latérale, en-tête) |
| 2026-12-10 | Client WPF : bascule clair / sombre **20 fois plus rapide**. `ThemeManager` écrivait les 105 couleurs une à une, et deux fois (la racine des ressources « contient » aussi les clés du thème fusionné) : 210 écritures, chacune suivie d'un parcours complet de l'arbre des 57 écrans. La palette est désormais remplie hors de l'application puis échangée d'un seul geste (dictionnaire fusionné après le thème) ; même règle pour la densité (6 écritures). Charte § 1.2 complétée | ✅ mesuré à l'écran : 460 à 510 ms par bascule avant (1 s la première), 23 à 29 ms après (69 ms la première) ; agenda ouvert après bascule entièrement en sombre ; garde des références dynamiques vert, compilation sans avertissement |
| 2026-12-10 | Pilotage : les trois écrans retravaillés. **Tableau directionnel** : la veille par défaut, flèches ‹ › de jour en jour, « Réalisé (validé) » et « Provisoire (soumis) » à la place d'un « total consolidé » qui mêlait brouillons et rejetées, état de saisie en pastille. **Dashboard PDG** : périodes rapides (mois en cours, mois précédent, année), colonne « Budget réalisé » (barre et %, écart en info-bulle), note quand la période n'est pas finie, unités et alertes lisibles en entier. **Cockpit DEC** : cinq tuiles de charge (dont les ordres de paiement et leur montant, jusque-là invisibles), santé des unités remontée en tête, journées manquantes en plages (« 29/11 → 08/12 (10 j) »), échéance dépassée en rouge ; l'occupation compte désormais un séjour sans chambre pour une chambre, comme l'hébergement. **Moteur KPI** : ADR, RevPAR, TRevPAR et revenu par client ne valent plus 0 « valide » quand les recettes ne sont pas validées (« donnée manquante » si aucune, « partiel » avec le nombre de journées manquantes sinon). **En cours, à reprendre** : panneau d'indicateurs du moteur KPI sur les trois écrans, mise en forme commune déjà extraite dans `Desktop/KpiDisplay.cs`. PDG : hébergement (ADR, RevPAR, TRevPAR, nuitées vendues, ALOS, annulations, no-show), CA ventilé, trésorerie et créances (décaissements, flux, sorties engagées, créances > 90 j, DSO), rentabilité (GOP, EBE, marges), RH, clients et restauration. Directionnel : indicateurs du jour (`/kpis/dashboard` du jour, DSO en `CountBack`) et colonnes occupation / ADR par unité. Cockpit : sorties engagées 7 / 30 / 90 j, créances, exploitation du jour. Libellés français écrits dans l'écran (ceux du catalogue sont sans accents) | ✅ 1 721 tests réussis sur 1 749 avant la correction du moteur ; après : 262 tests ciblés (KPI, pilotage, gardes du thème) verts, compilation sans avertissement ; cockpit constaté à l'écran |
| 2026-12-10 | Pilotage : **tableau de bord directionnel** reconstruit (module 24). Une route `GET pilotage/directional-dashboard?date=&period=day\|mtd\|ytd&hotelUnitCode=`, un détail d'unité et un export **xlsx / PDF** serveur ; six tuiles du moteur KPI (CA validé, occupation, ADR, RevPAR, encaissements, DSO) comparées à J-7 (M-1 ou période précédente) et à N-1, « — » pour l'absent ; alertes du jour (non saisie, chute de plus de 30 % contre J-7, rejetées non resoumises, jours non clôturés) ; grille des unités avec budget du mois (règles du PDG) et courbe 30 jours ; détail par catégorie avec « Ouvrir dans Recettes ». **Périmètre d'unités appliqué** (compte restreint : ses seules unités, 403 sur une autre), y compris sur l'ancienne route `revenue/daily/dashboard` ; carte « Recettes d'hier » de Mon Espace passée au validé (+ provisoire). Courbes en primitives WPF, aucune dépendance ajoutée | ✅ compilation 0 avertissement, tests ciblés verts, maturité OK |
| 2026-12-10 | Moteur KPI : l'occupation d'une unité qui déclare une recette d'hébergement validée sans aucun séjour enregistré devient « donnée manquante » au lieu de 0 % (constaté sur l'export du tableau directionnel du 02/12 : 0 % d'occupation à côté d'un RevPAR de 12 110 DA). Messages des indicateurs accentués (raisons, avertissements, bases de calcul). | Compilation sans avertissement ; suite de tests non jouable sur le poste (Smart App Control bloque les DLL fraîchement compilées) : vérifiée par la CI |
| 2026-12-10 | Pilotage : **tableau de bord PDG complet** (module 24.2). Routes `GET pilotage/group-dashboard/v2?from=&to=&hotelUnitCode=`, `/v2/units/{code}` et `/v2/export?format=xlsx\|pdf` ; fenêtre lue jusqu'à la veille pour une période en cours, N-1 « à date », budget des mois entiers comparé au temps écoulé. Six sections repliables calculées par le moteur KPI (activité et CA par catégorie avec parts ; hébergement : occupation, ADR, RevPAR, TRevPAR, nuitées, ALOS, annulations, no-show ; trésorerie et créances : encaissements, décaissements, flux, sorties engagées 7 / 30 / 90 j, encours, > 90 j, DSO ; rentabilité : GOP, EBE, marges, « donnée manquante » motivée sans rattachement de comptes ; RH ; clients et restauration), classement des unités triable avec détail en fenêtre, graphes mensuels (CA face à N-1 et à l'objectif, occupation), CA par catégorie, unités en tête et en retrait. Sept alertes (dont budget en retard de plus de 10 points, baisse de plus de 15 % sur N-1, DSO au-dessus du seuil, sorties engagées > encaissements attendus). **Périmètre d'unités appliqué** au PDG (y compris la première route `group-dashboard`) ; chiffres retirés sans le droit de lecture du module source (trésorerie, créances, comptabilité, RH, stocks, CRM), à l'écran comme dans l'export. Histogramme `ColumnChart` en primitives WPF, aucune dépendance ajoutée | ✅ 1 828 tests réussis sur 1 828 (PostgreSQL compris), compilation 0 avertissement, maturité OK (60 écrans) |
| 2026-12-10 | Pilotage : **cockpit du PDG** en haut du tableau de bord PDG (module 24.2), conforme à la maquette validée. Route `GET pilotage/group-dashboard/v2/cockpit?period=month\|quarter\|year&date=&hotelUnitCode=` et note du comité `GET .../v2/cockpit/note` (PDF A4 d'une page, QuestPDF). En-tête « Groupe — mois année », bascule Mois / Trimestre / Année, flèches ‹ ›, filtre d'unité, bouton « Note du comité », exports Excel / PDF du tableau complet. Quatre chiffres-clés en barres « bullet » (CA validé, GOPPAR face au seuil KPI, RevPAR, trésorerie disponible en jours de charges, ambre sous le seuil) avec écart au budget et à N-1 ; **atterrissage** (réalisé + déjà réservé aux tarifs figés + à capter au rythme des 28 derniers jours, face au budget ; rythme de réservation contre N-1 à même date) ; **carte des unités** (CA, RevPAR, GOP, cash = DSO, journées non clôturées ; clic = détail) ; **faits marquants** classés (5 au plus) et **décisions en attente** (ordres de paiement en brouillon au-dessus du seuil, demandes en circuit, budgets en brouillon, journées non clôturées) qui ouvrent le module concerné si l'utilisateur y a droit. Contenu complet existant replié en dessous, plus « Mix segments et canaux » (part OTA). Périmètre d'unités et droits des modules sources appliqués. Jeu de démonstration étendu (comptes KPI rattachés, écritures d'exploitation et de banque sur 4 mois, recettes N-1, segments et canaux, 1 215 séjours à venir, relevés de cuisine plus jamais datés dans le futur) | ✅ 53 tests du cockpit + 1 PostgreSQL verts ; jeu rejoué sur base vierge : 7 208 appels, 1 seul refus attendu (sauvegarde) ; écran rendu en clair et en sombre |
| 2026-12-11 | Pilotage : reprise des éléments validés de Hotel Metrics. **Taux d'encaissement** (KPI `COLLECTION_RATE` = encaissements confirmés / CA validé, 87 définitions au catalogue) : sous-ligne des tuiles CA validé et Encaissements, colonne « Taux enc. » (directionnel, classement PDG), indicateur de la section Trésorerie, alerte « écart CA / encaissements > 25 % » par unité et pour le périmètre ; retenu sans `treasury.read`. **Matrice jour × unité** (CA validé et encaissements par jour, totaux, « — » pour un jour vide) en Excel et PDF : `GET pilotage/daily-matrix/export`. **Rapport quotidien J-1** d'une page A4 (jour vs J-7 et N-1, cumuls mois et année vs budget à date, unités, alertes) : `GET pilotage/daily-report`, bouton « Rapport J-1 ». **Client** : compteurs animés des chiffres-clés, entrée animée des histogrammes et courbes, barres de cible remplies, jauges demi-cercle (réalisation du budget à date, taux d'encaissement) ; animations coupées si Windows les désactive. Deux tests d'échéance d'alerte tirés de l'horloge d'Alger | ✅ 1 932 tests réussis sur 1 932 (PostgreSQL compris), compilation 0 avertissement, maturité OK (60 écrans) ; PDF et écrans rendus en clair et en sombre |

**Prochains lots proposés, par ordre :**

1. **P0-5, clos** — les cinq points ouverts du découpage sont traités (journal ci-dessus). Reste
   au propriétaire de dire si la branche de septembre a été installée quelque part : si oui, la
   prochaine mise à jour de ce serveur passe par `update-server.ps1`, qui renomme les identifiants.
2. **P1-7** — jouer la restauration sur le serveur pilote et en consigner le relevé.
3. **Expert-comptable** — faire valider la règle IRG, le barème et la contre-passation du droit de
   timbre, les comptes des écritures automatiques, et les points de la facture d'avoir.
4. **Recette à l'écran** — ouvrir et valider les écrans livrés sans essai manuel (Mon espace,
   caisse, fiche de police) selon `docs/stabilization/module-readiness.md`.

**À décider par le propriétaire :**

- Les plans tarifaires antérieurs à septembre sont repris en « remboursable » (valeur par défaut
  de l'entité) : à confirmer.
- Les rapports TVA facturée, chiffre d'affaires et occupation ne demandent que `reports.read` ;
  les restreindre à leur permission source changerait les rôles existants.
- Les colonnes budget du tableau de bord groupe s'affichent sans `budget.read`.
