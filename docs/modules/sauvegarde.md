# Sauvegarde & restauration (module 28)

## Objectif

Montrer l'état des sauvegardes de la base PostgreSQL produites sur le serveur (dernière sauvegarde,
ancienneté, retard, fichiers par palier) et permettre d'en **déclencher une à la demande**. La
**restauration n'est pas dans l'écran ni dans l'API**, par choix : c'est un acte d'administration
serveur, porté par des scripts (`deploy/onpremise/restore-raqmi.ps1` sur site,
`deploy/backup/pg-restore.sh` sous Docker) et par l'exercice de restauration décrit plus bas (P1-7).

Écran : onglet `BackupTabItem` (en-tête « Sauvegarde »), vue `Views/BackupView.xaml`, domaine
cible 22 Administration Système.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Liste des fichiers des trois paliers (`daily`, `weekly`, `monthly`) | `GET maintenance/backups` | `maintenance.read` |
| État : dernière sauvegarde, âge, retard, seuil appliqué | `GET maintenance/backups/status` | `maintenance.read` |
| Déclencher un `pg_dump` immédiat (requête sans corps) | `POST maintenance/backups/trigger` | `maintenance.backup` |
| Restaurer | aucune route : scripts serveur (voir « Restauration ») | — |

Les politiques acceptent aussi les clés cibles `system.backup.read` et `system.backup.execute`.
Rôles du jeu de sécurité (`SecuritySeeder`) : `maintenance.read` va à `system.administrator` et à
`direction` ; `maintenance.backup` n'est donné qu'à `system.administrator`.

L'écran affiche trois indicateurs (dernière sauvegarde, ancienneté avec alerte de retard, dossier),
la liste des fichiers, un bouton « Sauvegarder maintenant » avec confirmation, et un encadré
« Restauration » qui renvoie à `docs/deployment-onpremise.md` sans aucun bouton.

## Données et cycle de vie

Aucune entité ni table : le module lit des fichiers sur le disque du serveur, sous
`RAQMI_BACKUP_DIR/{daily,weekly,monthly}/`, nommés `raqmi_{base}_{yyyyMMdd_HHmmss}.dump`
(`BackupPolicy.BuildFileName`). Ils viennent de deux sources :

- la tâche planifiée « Raqmi System Backup », chaque jour à 03:30
  (`deploy/onpremise/backup-raqmi.ps1`), qui copie aussi le dump du dimanche en `weekly` et celui
  du 1er en `monthly`, puis garde 7 / 4 / 6 fichiers par palier ;
- le déclenchement depuis l'écran, qui écrit **seulement** en `daily` et n'applique aucune
  rétention.

Cycle d'un fichier de sauvegarde (API comme script) :

```mermaid
stateDiagram-v2
    [*] --> Partiel : pg_dump écrit .dump.part
    Partiel --> Valide : code retour 0 et fichier non vide, renommé en .dump
    Partiel --> [*] : échec, délai dépassé ou annulation (fichier supprimé)
    Valide --> [*] : rétention du script (palier plein)
```

## Restauration

Deux scripts, un par mode de déploiement, qui relisent **exactement** le format produit :

| Script | Format accepté | Produit par |
|---|---|---|
| `deploy/onpremise/restore-raqmi.ps1` (copié dans `C:\RaqmiSystem\scripts`) | `pg_dump -Fc --no-owner --no-privileges`, en-tête `PGDMP`, `raqmi_{base}_{yyyyMMdd_HHmmss}.dump` | `backup-raqmi.ps1`, `BackupService`, `update-server.ps1` (`pre-update\`), le script lui-même (`pre-restore\`) |
| `deploy/backup/pg-restore.sh` | le `.sql.gz` de `pg-backup.sh` (SQL brut, mêmes options, `gzip -t`) **et** le `.dump` ci-dessus (bascule du pilote vers le VPS) | `pg-backup.sh`, ou un serveur sur site |

Aucune autre couche de compression ni de chiffrement n'existe : le format personnalisé est compressé
par `pg_dump` lui-même. Les deux scripts suivent la même séquence :

1. contrôles sans effet : fichier présent, non vide, pas un `.part`, signature du format, table des
   matières lisible (`pg_restore --list`) ou intégrité gzip ;
2. confirmation par saisie du nom de la base (sauf `-Force` / `--force`) ;
3. arrêt de l'API (tâche planifiée désactivée puis arrêtée, ou `docker compose stop api`) et, sur
   site, de la tâche de sauvegarde ;
4. **sauvegarde de sécurité** de la base courante dans `pre-restore\` (hors rétention) ;
5. restauration dans une **base temporaire** `{base}_restore_{horodatage}`, en une seule transaction
   — tant que l'échange n'a pas eu lieu, la base réelle n'est pas touchée ;
6. vérification : autant de tables que l'archive en porte, historique EF présent, schémas
   compatibles avec `create-app-role.sql` ;
7. **échange par renommage** : la base courante devient `{base}_before_restore_{horodatage}`
   (conservée, sauf `-DropPreviousDatabase` / `--drop-previous`), la base temporaire prend le nom ;
8. **rejeu de `create-app-role.sql`** — une sauvegarde `--no-privileges` ne porte aucun `GRANT` —
   puis contrôle que `raqmi_app` lit chaque table et se connecte avec son mot de passe ;
9. redémarrage de l'API et sondage de `/health` et `/health/database`.

Une sauvegarde **plus ancienne** que les scripts (retour arrière d'une mise à jour) est acceptée :
les droits des schémas qu'elle n'a pas encore sont sautés, avec un avertissement. Une sauvegarde
**plus récente** (schéma non accordé par le script) est refusée avant l'échange.

La mise à jour du serveur sur site (`deploy/onpremise/update-server.ps1`) prend une sauvegarde
`pre-update\` avant toute modification, garde les binaires précédents dans `api.previous` et
imprime la procédure de retour arrière : remettre `api.previous`, puis `restore-raqmi.ps1` sur la
sauvegarde `pre-update`. Détail : `docs/deployment-onpremise.md`.

### Exercice de restauration (restauration réellement jouée)

Une sauvegarde jamais relue n'est pas une sauvegarde. L'exercice se joue **sur le serveur pilote**
avant l'ouverture, puis après chaque mise à jour et au moins une fois par trimestre. Il dure une
quinzaine de minutes d'interruption ; le prévoir hors service (nuit, après la clôture).

Préparation :

- [ ] prévenir les utilisateurs : l'API est coupée pendant l'exercice, chacun devra se reconnecter ;
- [ ] noter un **témoin** connu de tous : le nombre de comptes (`SELECT count(*) FROM security.users;`)
      et une donnée visible à l'écran (dernière facture émise, dernière recette saisie) ;
- [ ] vérifier la place disque : l'exercice garde la base précédente et une sauvegarde de sécurité
      (compter trois fois la taille de la base) ;
- [ ] déclencher une sauvegarde fraîche : bouton « Sauvegarder maintenant », ou
      `Start-ScheduledTask 'Raqmi System Backup'`, et noter le fichier produit dans `backups\daily\`.

Exercice :

- [ ] **après** la sauvegarde, faire une modification repérable depuis un poste (par exemple une
      recette de test) : elle doit **disparaître** après la restauration — c'est la preuve qu'on a
      bien rechargé la sauvegarde et pas seulement redémarré ;
- [ ] console PowerShell **en administrateur** :
      `powershell -NoProfile -ExecutionPolicy Bypass -File C:\RaqmiSystem\scripts\restore-raqmi.ps1 -BackupFile <fichier noté>` ;
- [ ] saisir le mot de passe administrateur PostgreSQL, puis le nom de la base pour confirmer ;
- [ ] le script se termine par « RESTORE COMPLETED », code de sortie 0 (`$LASTEXITCODE`).

Contrôles :

- [ ] `C:\RaqmiSystem\scripts\check-health.ps1` répond `HEALTHY` ;
- [ ] connexion réelle depuis un poste ; le témoin est retrouvé ; la modification faite après la
      sauvegarde a disparu ;
- [ ] l'écran Sauvegarde affiche toujours la liste des fichiers ;
- [ ] le lendemain, la tâche de 03:30 a produit un nouveau fichier (la tâche a bien été réactivée).

Clôture :

- [ ] une fois validé, supprimer la base conservée (`DROP DATABASE raqmi_system_before_restore_<horodatage>;`,
      commande imprimée par le script) ; garder la sauvegarde de sécurité `pre-restore\` une semaine ;
- [ ] archiver le journal `C:\RaqmiSystem\logs\restore_<horodatage>.log` et remplir le registre
      ci-dessous.

En cas d'échec avant l'échange, le script supprime la base temporaire et relance l'API sur les
données intactes. Après l'échange, il imprime la sauvegarde de sécurité à restaurer pour revenir
en arrière (`restore-raqmi.ps1 -BackupFile <pre-restore\...>`).

Registre des exercices joués :

| Date | Serveur | Fichier restauré | Durée d'interruption | Témoin retrouvé | Code de sortie | Opérateur |
|---|---|---|---|---|---|---|
| *(aucun exercice joué à ce jour sur le serveur pilote)* | | | | | | |

## Règles

| Règle | Où |
|---|---|
| Retard si la dernière sauvegarde (tous paliers) a **plus de 26 h** ; 26 h pile = à jour | `BackupPolicy.IsOverdue` |
| Dossier configuré mais vide = en retard ; dossier non configuré = jamais en retard | `BackupService.GetStatusAsync` |
| Variable absente ou dossier absent → 200 avec `Configured = false`, jamais une erreur | `BackupService.ListBackups` |
| Seuls les fichiers `*.dump` sont listés ; un palier illisible est ignoré | `BackupService.ListBackups` |
| Déclenchement refusé (400) sans `RAQMI_BACKUP_DIR`, sans `RAQMI_PG_BIN` ou sans `pg_dump` | `BackupService.TriggerBackupAsync` |
| Ligne de commande et nom de fichier construits côté serveur, aucune entrée client | `BackupService.TriggerBackupAsync`, `MaintenanceEndpoints.cs` |
| Mot de passe passé par `PGPASSWORD`, jamais en argument | `BackupService.TriggerBackupAsync` |
| `.part` résiduels supprimés avant le dump ; jamais d'écrasement (409) | `BackupService.TriggerBackupAsync` |
| Délai maximal de 15 min : processus tué, `.part` supprimé | `BackupService.DumpTimeout` |
| Succès tracé `maintenance.backup.triggered` (nom, taille) | `BackupService.TriggerBackupAsync` |
| Bouton « Sauvegarder maintenant » actif seulement avec `maintenance.backup` | `BackupView.xaml.cs` |

## Limites connues

1. **Restauration scriptée, mais jamais jouée sur le serveur pilote** (P1-7). Les scripts
   `restore-raqmi.ps1`, `pg-restore.sh` et `update-server.ps1` existent ; seul `pg-restore.sh` est
   exercé automatiquement (job CI `backup-restore-drill` : sauvegarde, base abîmée, restauration,
   vérification, pour les deux formats). Les scripts PowerShell sur site — tâches planifiées,
   `pg_restore.exe` natif, mise à jour avec publication et migrations — n'ont été **validés que par
   l'analyseur syntaxique de PowerShell**, jamais exécutés : le premier exercice sur le serveur
   pilote (checklist ci-dessus) est ce qui les valide, et le registre est vide tant qu'il n'a pas
   eu lieu.
   - **Restauration de la base entière seulement** : pas de restauration d'une table, d'une unité
     ou d'une période. Tout ce qui a été saisi après la sauvegarde restaurée est perdu (il reste
     dans la sauvegarde de sécurité `pre-restore\`, à exploiter à la main).
   - **Une sauvegarde plus ancienne que la version installée** se restaure, mais l'API doit revenir
     à la version correspondante (`api.previous`, ou migration en avant) ; le script ne compare pas
     le niveau de migration de la sauvegarde aux binaires installés, il l'affiche.
   - **Interruption de service** pendant toute la restauration (API arrêtée) ; les jetons de
     session émis après la sauvegarde ne correspondent plus à rien, chacun se reconnecte.
2. **On-premise Windows seulement.** L'image Docker de l'API n'embarque pas `pg_dump` (`Dockerfile`)
   et `docker-compose.prod.yml` ne définit pas `RAQMI_BACKUP_DIR` : l'écran y affiche « non
   configuré ». De plus `pg-backup.sh` produit des `*.sql.gz`, que l'écran ne liste pas.
3. **Délai du poste plus court que celui du serveur** : le client abandonne après 30 s par défaut
   (`RaqmiApiClient.DefaultRequestTimeout`, 300 s au plus via
   `RAQMI_DESKTOP_HTTP_TIMEOUT_SECONDS`) alors que le serveur accorde 15 min. Une sauvegarde plus
   longue est annulée avec la requête et son `.part` supprimé.
4. **Les sauvegardes manuelles entrent dans les 7 du palier `daily`** : plusieurs déclenchements
   dans la journée chassent d'autant les sauvegardes quotidiennes plus anciennes au passage suivant
   du script.
5. **Seuls les succès sont tracés** : un échec de `pg_dump` n'écrit rien au journal d'audit ; il
   revient en 400 avec la sortie d'erreur de `pg_dump` (2 000 caractères au plus).
6. **Sauvegardes sur le disque du serveur** : aucun script ne les copie ailleurs (disque externe,
   autre machine) ; la perte du disque du serveur emporte la base **et** ses sauvegardes. La
   relecture d'un dump n'est vérifiée qu'au moment d'une restauration (`pg_restore --list` puis
   restauration réelle), pas à chaque sauvegarde.
7. **Les sauvegardes de sécurité ne sont jamais purgées** : `pre-update\` et `pre-restore\`, ainsi
   que la base `{base}_before_restore_*` conservée par défaut, s'accumulent jusqu'à suppression
   manuelle ; l'écran ne les liste pas (il ne lit que `daily`, `weekly`, `monthly`).

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `n/a` : aucune entité métier ; la politique de rétention (`BackupPolicy`) vit dans `Application.Maintenance` et la sauvegarde porte sur la base elle-même |
| Application | `src/RaqmiSystem.Application/Maintenance`, `src/RaqmiSystem.Infrastructure/Maintenance` |
| API | `src/RaqmiSystem.Api/Endpoints/MaintenanceEndpoints.cs` |
| PostgreSQL | `n/a` : l'écran déclenche et consulte des `pg_dump` ; il ne persiste rien dans la base applicative |
| Desktop | `src/RaqmiSystem.Desktop/Views/BackupView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/MaintenanceBackupPolicyTests.cs`, `tests/RaqmiSystem.Tests/MaintenanceBackupServiceTests.cs`, `tests/RaqmiSystem.Tests/MaintenanceEndpointTests.cs` |
| Scripts serveur | `deploy/onpremise/backup-raqmi.ps1`, `deploy/onpremise/restore-raqmi.ps1`, `deploy/onpremise/update-server.ps1`, `deploy/backup/pg-backup.sh`, `deploy/backup/pg-restore.sh` |
| CI | job `backup-restore-drill` de `.github/workflows/dotnet.yml` |

Les tests couvrent le nommage et son tri, le seuil de 26 h à la seconde près, les paliers, la
lecture du dossier (configuré, absent, palier manquant, fichiers étrangers), le calcul du retard,
les trois refus de déclenchement, et les droits sur les routes (401, 403 sans `maintenance.read`,
403 au déclenchement pour un lecteur). Le déclenchement réussi et l'échec de `pg_dump` sont testés
avec un faux `pg_dump`, **sous Linux seulement** (ignorés sous Windows). Le job CI
`backup-restore-drill` joue un vrai `pg_dump` (par `pg-backup.sh`, et au format `-Fc` des
sauvegardes sur site) puis une vraie restauration par `pg-restore.sh` contre PostgreSQL 16, et
vérifie tables, historique EF et droits de `raqmi_app`. Rien ne teste le délai de 15 min, ni les
scripts PowerShell sur site au-delà de leur analyse syntaxique.

Reste à faire pour **Production Ready** : jouer l'exercice de restauration sur le serveur pilote et
le consigner au registre (P1-7), aligner le délai du poste sur celui du serveur, jouer le protocole
d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) et le scénario E2E.
