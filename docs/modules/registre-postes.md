# Registre des postes & erreurs clients (module 29)

## Objectif

Savoir quels postes clients sont déployés, qui s'en est servi en dernier, avec quelle version, et
quand ils ont parlé au serveur pour la dernière fois ; voir après coup les erreurs que ces postes
signalent eux-mêmes. C'est de la **supervision seule** : le module ne synchronise rien, n'a ni file
de rejeu ni mode hors-ligne. Tous les postes écrivent dans la même base à travers la même API ; le
nom historique « Synchronisation multi-postes » vient de l'ancien produit.

Écran : onglet `SyncTabItem` (en-tête « Postes & erreurs »), vue `Views/SyncView.xaml`, domaine
cible 22 Administration Système.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Battement du poste : création ou mise à jour de sa fiche | `POST sync/stations/heartbeat` | authentification seule |
| Signalement d'un lot d'erreurs (50 au plus) | `POST sync/stations/failures` | authentification seule |
| Registre : postes vus depuis 30 jours, ou tous | `GET sync/stations?includeAllKnown=` | `sync.read` |
| Journal des erreurs, du plus récent (100 par défaut, 200 au plus) | `GET sync/failures?maxItems=` | `sync.read` |

L'asymétrie est voulue (`SyncEndpoints.cs`) : les postes à surveiller sont tenus par des profils
sans droit d'administration, qui doivent pouvoir se déclarer. Les lectures acceptent aussi la clé
cible `system.workstation.read`, qu'utilise la tuile du même registre sur l'écran d'accueil
(`HomeWorkQueueCatalog`). Rôles du jeu de sécurité (`SecuritySeeder`) : `sync.read` va à
`system.administrator` et à `direction`.

**Côté poste.** Le client envoie un battement au plus toutes les 5 minutes, à la fin d'une action
déjà en cours (`MainWindow.SendHeartbeatIfDueAsync`, sans minuteur). Il garde en mémoire les
50 dernières erreurs d'appel (`ClientFailureBuffer`) et les envoie après un battement réussi. Les
échecs des routes `/api/v1/sync` elles-mêmes ne sont pas retenus.

## Données et cycle de vie

| Entité | Table | Contenu |
|---|---|---|
| `Workstation` | `security.workstations` | identifiant choisi par le poste (Guid de son fichier de réglages), nom de machine, dernier utilisateur (pris du jeton), version, dernière unité, dernier contact (horloge serveur) ; `CreatedAt` = premier contact |
| `WorkstationFailure` | `audit.workstation_failures` | identifiant d'événement du poste (clé de dédoublonnage), verbe, route sans paramètres, code HTTP, nature (`Network`, `Timeout`, `HttpError`, `Unexpected`), message assaini, heure annoncée, heure de réception, écart d'horloge |

Aucun statut n'est stocké et il n'y a pas d'indicateur « en ligne ». La fraîcheur est calculée par
le serveur à chaque lecture, à partir du dernier contact : **récent** sous 15 min, **sans contact
récent** de 15 à 59 min, **silencieux** à partir de 60 min (`SyncSupervisionService.Map`). Le
registre rend aussi le nombre de versions distinctes en service.

## Règles

| Règle | Où |
|---|---|
| Identifiant du poste, nom et version obligatoires, sinon 400 | `SyncSupervisionService.HeartbeatAsync` |
| Utilisateur pris du jeton, jamais du corps | `SyncSupervisionService.HeartbeatAsync` |
| Dernier contact et heure de réception posés par l'horloge du serveur | `Workstation.Touch`, `WorkstationFailure.Record` |
| Champs trop longs tronqués, jamais refusés (nom 128, version 32, unité 16, route 256, message 512) | `Workstation.Normalize`, `WorkstationFailure.Truncate` |
| Deux premiers battements simultanés : relecture et mise à jour, pas d'erreur | `SyncSupervisionService.HeartbeatAsync` |
| Lot de plus de 50 erreurs → 400 ; poste inconnu → 400 ; lot vide → 0 | `SyncSupervisionService.ReportFailuresAsync` |
| Une erreur déjà reçue (même identifiant) est ignorée | `SyncSupervisionService.ReportFailuresAsync` |
| Message réassaini côté serveur (`Bearer`, jetons JWT, couples mot de passe / jeton / clé) | `FailureMessageSanitizer.Sanitize` |
| Paramètres de requête retirés de la route | `FailureMessageSanitizer.StripQuery` |
| Nature inconnue enregistrée comme `Unexpected` | `SyncSupervisionService.ParseKind` |
| Écart d'horloge borné à ± 30 jours | `WorkstationFailure.ComputeDrift` |
| Registre limité aux 30 derniers jours sauf `includeAllKnown=true` | `SyncSupervisionService.GetRegistryAsync` |
| Aucune écriture au journal d'audit, par choix (bruit) | `SyncSupervisionService` (résumé de classe) |

## Limites connues

1. **Identité déclarative** : l'identifiant et le nom du poste viennent du client, sans
   authentification. Tout utilisateur connecté peut créer ou mettre à jour une fiche. C'est un
   inventaire, jamais une preuve.
2. **Battement lié à l'activité** : un poste ouvert mais inactif passe « silencieux » au bout d'une
   heure ; un poste qui ne s'est jamais connecté n'apparaît pas.
3. **Journal incomplet par construction** : tampon de 50 en mémoire, perdu à la fermeture ; les
   entrées retirées du tampon sont perdues si l'envoi échoue. Le compteur d'entrées perdues
   (`ClientFailureBuffer.LostCount`) n'est **jamais transmis** au serveur et il est remis à zéro
   après chaque envoi (`MainWindow.xaml.cs`) : une perte ne se voit pas à l'écran.
4. **Unité remontée** : c'est l'unité choisie dans l'écran Recettes journalières
   (`RevenueUnitComboBox`), pas l'unité du poste réglée dans le Paramétrage. Pour un compte limité à
   certaines unités, un battement qui en porte une autre est refusé (403) par
   `UnitScopeEndpointFilter`, qui n'exempte pas `/api/v1/sync` ; le poste l'ignore en silence.
5. **Aucune purge** : les tables `security.workstations` et `audit.workstation_failures` grossissent
   sans limite ; aucun code ne les vide.
6. **Lecture brute du journal** : les 200 plus récentes au plus, sans pagination ni filtre par
   poste ou par période.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Sync` |
| Application | `src/RaqmiSystem.Application/Sync`, `src/RaqmiSystem.Infrastructure/Sync` |
| API | `src/RaqmiSystem.Api/Endpoints/SyncEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260831113500_WaveSyncSupervision.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/SyncView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/SyncSupervisionTests.cs`, `tests/RaqmiSystem.Tests/SyncEndpointTests.cs` |

Les tests de service (SQLite) couvrent la création et la mise à jour d'un poste, deux battements
simultanés, les seuils de fraîcheur, la fenêtre de 30 jours, le compte des versions, le
dédoublonnage d'un lot renvoyé, le plafond de lot, le poste inconnu, l'horloge absurde,
l'assainissement côté serveur, l'ordre et le plafond du journal. Les tests d'endpoint couvrent
l'asymétrie des droits (battre sans `sync.read`, lire avec) et le 401 sur les quatre routes. Rien
ne couvre PostgreSQL réel, le comportement du poste (battement, tampon), ni le filtre de périmètre
sur ces routes.

Reste à faire pour **Production Ready** : transmettre le compteur de pertes, décider d'une
rétention des deux tables, jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`), ajouter la preuve PostgreSQL en CI et le scénario E2E.
