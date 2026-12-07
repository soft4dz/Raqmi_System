# Sauvegarde & restauration (module 28)

## Objectif

Montrer l'état des sauvegardes de la base PostgreSQL produites sur le serveur (dernière sauvegarde,
ancienneté, retard, fichiers par palier) et permettre d'en **déclencher une à la demande**. La
**restauration n'est pas dans l'écran ni dans l'API**, par choix : c'est un acte d'administration
serveur, et il n'existe aujourd'hui **aucun script de restauration** (P1-7).

Écran : onglet `BackupTabItem` (en-tête « Sauvegarde »), vue `Views/BackupView.xaml`, domaine
cible 22 Administration Système.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Liste des fichiers des trois paliers (`daily`, `weekly`, `monthly`) | `GET maintenance/backups` | `maintenance.read` |
| État : dernière sauvegarde, âge, retard, seuil appliqué | `GET maintenance/backups/status` | `maintenance.read` |
| Déclencher un `pg_dump` immédiat (requête sans corps) | `POST maintenance/backups/trigger` | `maintenance.backup` |
| Restaurer | aucune route | — |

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

1. **Pas de script de restauration** (P1-7). `deploy/` ne contient que la sauvegarde
   (`onpremise/backup-raqmi.ps1`, `backup/pg-backup.sh` et son minuteur systemd).
   `docs/deployment-onpremise.md` donne les commandes d'une **restauration d'essai** dans une base
   jetable (section « Testing a restore ») et décrit en prose le retour arrière sur la base réelle
   (« Go-live checklist ») ; aucune restauration jouée n'est consignée.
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
6. **Sauvegardes sur le disque du serveur** : aucun script ne les copie ailleurs ni ne vérifie
   qu'un dump se relit.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `n/a` : aucune entité métier ; la politique de rétention (`BackupPolicy`) vit dans `Application.Maintenance` et la sauvegarde porte sur la base elle-même |
| Application | `src/RaqmiSystem.Application/Maintenance`, `src/RaqmiSystem.Infrastructure/Maintenance` |
| API | `src/RaqmiSystem.Api/Endpoints/MaintenanceEndpoints.cs` |
| PostgreSQL | `n/a` : l'écran déclenche et consulte des `pg_dump` ; il ne persiste rien dans la base applicative |
| Desktop | `src/RaqmiSystem.Desktop/Views/BackupView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/MaintenanceBackupPolicyTests.cs`, `tests/RaqmiSystem.Tests/MaintenanceBackupServiceTests.cs`, `tests/RaqmiSystem.Tests/MaintenanceEndpointTests.cs` |

Les tests couvrent le nommage et son tri, le seuil de 26 h à la seconde près, les paliers, la
lecture du dossier (configuré, absent, palier manquant, fichiers étrangers), le calcul du retard,
les trois refus de déclenchement, et les droits sur les routes (401, 403 sans `maintenance.read`,
403 au déclenchement pour un lecteur). Le déclenchement réussi et l'échec de `pg_dump` sont testés
avec un faux `pg_dump`, **sous Linux seulement** (ignorés sous Windows). Rien ne teste un vrai
`pg_dump` contre PostgreSQL, le délai de 15 min, ni une restauration.

Reste à faire pour **Production Ready** : écrire et jouer le script de restauration (P1-7), aligner
le délai du poste sur celui du serveur, jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`) et le scénario E2E.
