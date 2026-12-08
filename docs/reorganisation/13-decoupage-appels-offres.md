# 13 - Découpage du commit « appels d'offres, matériels et système de design »

Le commit `6a4adb8` (branche `feat/appels-offres-materiels-et-systeme-design`, posé sur
`b412b8c`) livrait d'un bloc douze migrations, vingt-deux écrans et une passe de design. Il est
rejoué ici, lot par lot, sur la branche `feature/decoupage-modules` partie de
`claude/project-analysis-progress-b54f57`, pour que chaque module soit relu, construit et testé
seul.

## Règles suivies

- **Un lot = un commit = une CI verte** avant le lot suivant.
- **Migrations ré-horodatées** après `20261208120000` (dernière migration de la branche de
  travail), dans le même ordre et sous les mêmes noms de classe : `20261209000100` à
  `20261209001200`. Leur `Designer` est reconstruit à partir de l'instantané de la branche de
  travail (avoirs, fiscalité…) auquel on ajoute les entités du lot ; l'instantané
  `RaqmiDbContextModelSnapshot` est égal au `Designer` de la dernière migration du lot.
- **Fusion à trois voies** pour les fichiers présents des deux côtés : aucune correction de la
  branche de travail n'est perdue.
- **`BusinessClock.Today()` / `BusinessClock.DateOf(...)`** remplacent
  `DateOnly.FromDateTime(DateTime.UtcNow)` dans le code repris.
- **Droits PostgreSQL** : `deploy/postgres/create-app-role.sql` accorde chaque nouveau schéma
  dans le lot qui le crée.
- Les fichiers partagés (catalogue des modules, fenêtre principale, permissions, arbre
  fonctionnel, tests de navigation) sont rendus **par lot** : chaque lot n'y voit que ses
  propres entrées, compteurs compris.

## Journal

| Lot | Contenu | Migrations | Onglets | Schémas accordés |
|-----|---------|------------|---------|------------------|
| 1-2 | Opérations V1 (POS, maintenance technique, checklists) et encaissement POS | `20261209000100_OperationsV1`, `20261209000200_PosSettlement` | 32 à 34 | `pos`, `technical_maintenance`, `control` |
| 3 | Modules autonomes (PortMaster, veille juridique, instructions, pointeuses, protection des données) | `20261209000300_AutonomousModules` | 35 à 39 | `marina`, `compliance`, `timeclock` |
| 4 | Registres autonomes (anomalies, immobilisations, contrats fournisseurs, prospection) | `20261209000400_AutonomousRegisters` | 40 à 43 | `assets` |
| 5 | Alimentation comptable | `20261209000500_AccountingFeed` | 44 | - |
| 6 | Conformité hôtelière | `20261209000600_HotelCompliance` | 45 | - |
| 7 | Qualité et réclamations clients | `20261209000700_CustomerComplaints` | 46 | - |
| 8 | Gestion documentaire | `20261209000800_GedDocumentLibrary` | 47 | - |
| 9-10 | Alertes, Mon espace et journal d'audit en instant UTC | `20261209000900_AlertsAndNotifications`, `20261209001000_AuditLogUtcInstant` | 48, 49 | - |
| 11 | Factures fournisseurs | `20261209001100_SupplierInvoices` | 50 | - |
| 12 | Appels d'offres, matériels déclarés et rôles | `20261209001200_TendersAndDevices` | 51 à 53 | `integration` |
| 13 | Passe du système de design et reliquats | - | - | - |

### Lot 1-2 - Opérations V1 et encaissement POS

Les lots 1 (Opérations V1) et 2 (encaissement POS) sont **fusionnés** : le code du point de
vente n'existe, dans le commit source, que sous sa forme d'après l'encaissement (sessions de
caisse, paiements, transfert au folio idempotent). Rejouer le lot 1 seul aurait obligé à
réécrire un état intermédiaire qui n'a jamais existé. Les deux migrations restent distinctes.

Repris aussi dans ce lot : le port `ICurrentUnitScope` / `ICurrentPermissions`, la pose d'une
ligne de folio au nom d'un autre module (`PostModuleFolioChargeAsync`), la lecture d'une réponse
API au corps nul légitime, et les styles de thème que les nouveaux écrans utilisent
(`SubsectionTitleText`, `LineEditor*`, `StatusPill`, `CountPill`, `MetricSeparator`,
`MetricValueAlertText`).

Correctif du lot 1-2 (CI rouge au premier passage) : le script des droits PostgreSQL était
généré avec le premier caractère de chaque ligne tronqué, et le domaine 14 (Maintenance &
Patrimoine) restait « Planifié » alors qu'il porte désormais un écran. Il passe en aperçu
technique jusqu'au lot 4.

### Lot 3 - Modules autonomes

PortMaster, veille juridique, décisions et instructions, pointeuses et protection des données.
La table de libellés `ModuleEnumLabels` naît ici, avec les seules sections de ces cinq modules ;
chaque lot suivant y ajoute les siennes. Les pièces jointes des instructions et des textes
réglementaires ne sont pas reprises ici : elles arrivent avec la GED (lot 8), qui les branche.
Le domaine 16 (Juridique & Conformité) passe en aperçu technique, puisqu'il porte deux écrans
sans être complet ; il devient fonctionnel avec la conformité hôtelière (lot 6).

### Lot 4 - Registres autonomes

Journal des anomalies, immobilisations, contrats fournisseurs et pipeline de prospection. Le
domaine 14 devient fonctionnel avec les immobilisations. Deux branchements du commit source sont
volontairement absents de ce lot : la notification de la personne à qui l'on affecte une anomalie
(elle suppose les alertes, lot 9 - d'ici là, l'affectation se dit de vive voix, et le code le
dit) et les pièces jointes des anomalies et des contrats (GED, lot 8).

### Lot 5 - Alimentation comptable

Le versement des factures de vente en écritures de brouillon (5.6). Aucun schéma nouveau : les
tables vivent dans les schémas comptables existants. 51e entrée du catalogue.

### Lot 6 - Conformité hôtelière

Fiches de police, taxe de séjour et fréquentation. La taxe passe par
`PostModuleFolioChargeAsync`, repris au lot 1-2. Le domaine 16 devient fonctionnel.

### Lot 7 - Qualité et réclamations clients

Réclamations et analyse des causes. Comme au lot 4, la notification à l'affectation et les
pièces jointes sont différées à leurs lots (9 et 8).

### Lot 8 - Gestion documentaire

La GED arrive avec ses paquets (PdfPig, Tesseract) et se branche sur les cinq écrans déjà livrés
qui portent des pièces : anomalies, réclamations, contrats fournisseurs, instructions, textes
réglementaires (`DocumentSubjectType` 1 à 6). La facture fournisseur, septième sujet, attend son
module (lot 11).

### Lot 9-10 - Alertes, Mon espace et journal d'audit en instant UTC

Les lots 9 et 10 sont **fusionnés**. « Mon espace » montre l'activité de la personne, lue dans
le journal d'audit ; cette requête n'est traduisible sous SQLite qu'avec le convertisseur
`UtcInstant` que la migration (vide) `AuditLogUtcInstant` pose sur `AuditLog.OccurredAt`. La
porte readiness le dit aussi : la preuve PostgreSQL de l'écran est cette migration.

Les notifications à l'affectation (anomalies, réclamations) sont branchées ici, ainsi que
`ModuleViewContext.NavigateTo`. Les clefs `alerts.read` et `workspace.read` rejoignent tous les
profils semés.

### Lot 11 - Factures fournisseurs

La facture fournisseur et le rapprochement à trois voies (12.2). Elle devient le septième sujet
de la GED (`DocumentSubjectType.SupplierInvoice`). 53e entrée du catalogue.

### Lot 12 - Appels d'offres, matériels et rôles

Mise en concurrence (plis scellés jusqu'à l'ouverture), registre des matériels (sans pilote
d'équipement) et fabrique de rôles personnalisés. Les rôles accompagnent ce lot parce que leur
onglet (51) précède les deux autres. Le catalogue est entièrement Disponible.

### Lot 13 - Passe du système de design et reliquats

Ce qui ne relève d'aucun module : la barre latérale perd ses libellés de section, la couleur
des barres du planning passe du serveur au client (`PlanningBarPalette`), les écrans existants
reçoivent les pastilles et titres du thème, et la garde readiness contrôle la maturité déclarée
des domaines (le domaine 07 devient fonctionnel).

## Ce qui diffère du commit source

- Les migrations portent de nouveaux horodatages (`20261209000100` à `20261209001200`) ; leurs
  `Designer` intermédiaires incluent les entités de la branche de travail (avoirs, fiscalité…).
- `DateOnly.FromDateTime(DateTime.UtcNow)` est remplacé par `BusinessClock.Today()` dans le code
  repris. L'exception du domaine (`TimeClockEntities`), qui ne peut pas référencer la couche
  application, est levée à la relecture : la journée du pointage est fournie par le service
  d'import (`BusinessClock.DateOf`).
- `create-app-role.sql` accorde aussi le schéma `integration`, que le commit source oubliait.
- Les fiches readiness sont ajoutées dans l'ordre des lots, et non dans celui du commit source.

## Relecture après fusion (8 décembre 2026)

Les cinq points laissés ouverts par le découpage ont été repris un par un.

| Point | Constat | Suite |
|---|---|---|
| Designers intermédiaires reconstruits à la main | Pour les 42 migrations, les opérations de chaque `Up` sont exactement l'écart que le comparateur d'EF calcule entre le Designer précédent et le sien (colonnes et types, clés, index, contraintes) ; le snapshot égale le dernier Designer | Test permanent sans base : `MigrationDesignerConsistencyTests` |
| Base ayant appliqué les anciens identifiants `20260909…` | Les corps `Up`/`Down` des douze migrations sont identiques ligne à ligne ; seul l'identifiant change. Une telle base verrait les douze migrations comme nouvelles et `database update` s'arrêterait sur la première table existante | `deploy/postgres/remap-decoupage-migrations.sql` renomme les lignes de l'historique EF (idempotent, sans effet ailleurs) ; `update-server.ps1` le joue avant les migrations. EF n'applique ensuite que `CreditNotes` et `RatePlansEnumBackfill`, qui ne touchent aucune table des lots |
| Convertisseur `UtcInstant` sur `AuditLog.OccurredAt` | La colonne reste `timestamptz` (migration vide confirmée par le comparateur) ; Npgsql écrit un `DateTime` UTC dans ce type et le relit en UTC | Test PostgreSQL `PostgresAuditInstantTests` (offset +01:00, ligne écrite hors EF, filtre borné), joué par le job `postgres-integration` |
| Date métier du pointage en UTC | Confirmé, ainsi que trois autres dates UTC : délai de réservation des KPI, date de paiement POS des KPI, « aujourd'hui » des contrats fournisseurs | Corrigés (`BusinessClock`), tests du pointage à 0 h 30 |
| Description de l'écran POS | Confirmé dans l'arbre fonctionnel et dans `operations-v1-installation.md` | Textes mis à jour |

Pour une base migrée sans `update-server.ps1` (`dotnet ef database update` à la main), jouer le
script avant la mise à jour :

~~~
psql -h <hôte> -U <compte-admin> -d raqmi_system -v ON_ERROR_STOP=1 -f deploy/postgres/remap-decoupage-migrations.sql
~~~
