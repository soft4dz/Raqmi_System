# Mon agenda (module 1.11)

Voir sur un calendrier ce qui attend la personne, et y noter ses propres rendez-vous. Dernier des
six sous-modules planifiés de « Mon espace » à être livré
([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md), § 7, décision 2).

## Deux couches

1. **Les échéances déjà présentes dans l'ERP**, en lecture seule. Chacune n'apparaît que si le
   compte a la clé de lecture de son module **et** son unité dans son périmètre. Un clic ouvre
   l'écran d'origine.
2. **Les événements personnels** : titre, début et fin (heure d'Alger), journée entière, lieu, note,
   rappel. **Visibles par leur seul auteur**, administrateurs compris.

L'agenda partagé (salles, équipes, invitations) est hors v1 (décision 8), comme la synchronisation
avec Outlook ou Google.

## Les échéances lues

| Source | Clé de lecture | Ce qui s'affiche | Date | Onglet ouvert |
|---|---|---|---|---|
| Anomalies | `quality.anomaly.read` | celles **affectées au compte**, encore ouvertes | `DueOn` | 40 |
| Instructions de direction | `quality.instruction.read` | diffusées au groupe ou à une unité du compte, **pas encore accusées** par lui | `DueOn` | 37 |
| Ordres de travail | `maintenance.intervention.read` | ceux des unités du compte, ni terminés ni annulés | `DueDate` | 33 |
| Échéances réglementaires | `legal.watch.read` | ouvertes, du groupe ou d'une unité du compte | `DueOn` | 36 |
| Contrats fournisseurs | `legal.contract.read` | en cours | `EndDate` | 42 |
| Factures fournisseurs | `purchasing.invoice.read` | saisies ou approuvées, pas encore payées | `DueDate` | 50 |
| Ordres de paiement | `finance.treasury.read` | brouillons ou approuvés (sans unité : la clé suffit, comme à l'écran de trésorerie) | `DueDate` | 6 |
| Événements MICE | `mice.read` | non annulés | `EventDate` | 28 |
| Absences validées | `hr.employee.read` | du premier au dernier jour | `StartDate`–`EndDate` | 22 |
| Fins de CDD | `hr.employee.read` | contrats à durée déterminée actifs | `EndDate` | 22 |

Une échéance passée et non soldée est marquée **en retard**. Chaque source est bornée à 200 lignes
par lecture ; une source illisible (clé absente) est retirée entièrement, et la réponse dit quelles
sources le compte voit (`visibleSources`) pour que l'écran n'affiche que leur légende.

## Règles des événements personnels

- **Titre** obligatoire (200 caractères), **lieu** (200) et **note** (2 000) facultatifs.
- **Fin après ou au début** ; un événement sans durée est permis (un appel à 10 h).
- **Journée entière** : seules les dates comptent. Du premier au dernier jour inclus, rangé de minuit
  à minuit (heure d'Alger) ; une journée entière dure donc au moins un jour.
- **Trente et un jours au plus** par événement.
- **Rappel** facultatif, de 0 minute à 14 jours avant le début.
- **Seul l'auteur** lit, modifie et supprime ses événements. Pour tout autre compte, administrateur
  compris, l'événement n'existe pas (404).
- **Supprimer** retire vraiment la ligne : un rendez-vous personnel n'a pas de valeur de preuve.

## Rappels : calculés à la lecture

L'API n'a **aucune tâche de fond** : rien ne « déclenche » un rappel. Un rappel est **dû** de son
heure (début moins le délai choisi) jusqu'à la fin de l'événement — au moins une heure après le
début pour un événement sans durée. Il est recalculé à chaque lecture :

- **dans « Mes alertes »** : une alerte de nature `Agenda` (« Rappel : … » avant le début,
  « En cours : … » ensuite, alors urgente), qui ouvre l'agenda. Elle s'écarte ou se reporte comme
  toute alerte. Sa clé porte le début de l'événement : un événement déplacé fait revenir son rappel.
  La nature `Agenda` **ne se coupe pas** dans les préférences et n'a pas de réglage de groupe : on
  retire le rappel sur l'événement ;
- **dans la barre latérale** : « Agenda : N rappel(s) », relevé toutes les 60 s par un
  `DispatcherTimer` qui n'appelle que `/workspace/agenda/reminders/due-count` (décision 2), jamais
  pendant un appel de l'opérateur, jamais deux fois à la fois, jamais hors session ; un échec est
  avalé. L'écran de l'agenda relance ce relevé après chaque enregistrement.

Un rappel n'est jamais vu par un autre compte : la source ne lit que les événements de l'appelant.

## Données

Schéma `workspace` (créé par ce lot ; migration `20261210000600_Agenda`), avec les droits du rôle
applicatif dans `deploy/postgres/create-app-role.sql` :

| Table | Rôle |
|---|---|
| `calendar_events` | auteur, titre, début et fin (UTC), journée entière, lieu, note, rappel en minutes, traces de création et de modification |

Contraintes tenues par la base, même hors du domaine :

- `ck_calendar_events_period` : la fin n'est pas avant le début ;
- `ck_calendar_events_all_day` : une journée entière dure ;
- `ck_calendar_events_reminder` : rappel nul ou entre 0 et 20 160 minutes ;
- `fk_calendar_events_owner` : un compte qui tient un agenda ne se supprime pas sous ses
  événements ;
- index `(owner_user_id, starts_at)` pour la lecture d'une période.

## API

Toutes les routes exigent `workspace.agenda.use`. Le compte vient du jeton.

| Route | Effet |
|---|---|
| `GET /api/v1/workspace/agenda?from=&to=` | les deux couches sur la période (bornes incluses, 93 jours au plus : 400 sinon, comme pour une borne absente ou inversée) |
| `POST /api/v1/workspace/agenda/events` | crée un événement (201) |
| `PUT /api/v1/workspace/agenda/events/{id}` | le modifie (auteur seul, 404 sinon) |
| `DELETE /api/v1/workspace/agenda/events/{id}` | le supprime et le renvoie (auteur seul, 404 sinon) |
| `GET /api/v1/workspace/agenda/reminders/due-count` | nombre de rappels dus — la seule route relevée par le minuteur |

Les heures sont renvoyées à l'heure d'Alger ; une journée entière porte aussi son premier et son
dernier jour (`firstDay`, `lastDay`).

## Permissions

`workspace.agenda.use` est une clé cible **semée dans tous les profils** : chacun tient son agenda.
Elle n'ouvre **aucune** échéance par elle-même — chaque source exige encore la clé de lecture de son
module — et ne donne accès à l'agenda de personne d'autre.

## Audit

| Action | Quand |
|---|---|
| `agenda.event.created` | création |
| `agenda.event.updated` | modification |
| `agenda.event.deleted` | suppression |

Le détail garde les dates, la journée entière et le rappel, **jamais le titre, le lieu ni la note**.

## Écran

Onglet 59, sous **Mon espace › Communication › Mon agenda**.

- **Vues jour, semaine et mois** (‹, Aujourd'hui, ›). Le mois est une grille de six semaines ; le
  jour et la semaine sont des listes chronologiques par jour.
- **Couleur par famille de sources** (personnel, exploitation, conformité, achats, finance,
  événements, RH), avec sa légende limitée aux sources visibles.
- **« 14 prochains jours »** à droite : événements et échéances à venir, dans l'ordre.
- **Formulaire** : titre, journée entière, début et fin, lieu, note, rappel. Un clic sur un
  événement personnel le charge ; **Supprimer** demande confirmation.
- **Un clic sur une échéance** ouvre l'écran de sa source.

Une seule lecture couvre la période affichée et les quatorze jours qui suivent quand l'ensemble
tient dans 93 jours ; sinon, deux lectures.

## Jeu de démonstration

`tools/demo-seed/parts/70-pilotage.ps1` pose trois rendez-vous personnels à la Direction (un comité
demain avec rappel, deux journées de visite des unités d'Oran, un point avec le Contrôle de gestion).

## Écarts assumés par rapport au cahier des charges

- Clé `workspace.agenda.use` (trois segments).
- Instructions « confiées » : diffusées dans les unités du compte et pas encore accusées par lui.
- Ordres de travail : tous ceux, ouverts, des unités du compte (pas de porteur nommé).
- Ordres de paiement : sans unité, ils suivent la règle de l'écran de trésorerie.
- Absences affichées du premier au dernier jour.
- Couleurs par famille de sources ; vues jour et semaine en listes, sans grille horaire.
- Rappel sous la forme d'une alerte `Agenda` qu'on ne coupe pas dans les préférences.
- Route supplémentaire `reminders/due-count` ; `DELETE` renvoie l'événement supprimé.
- Audit sans le titre, le lieu ni la note.

## Hors périmètre

- Agenda partagé, salles, invitations (décision 8).
- Synchronisation Outlook ou Google, export iCalendar.
- Événements récurrents.
- Notification hors de l'ERP (courriel, SMS, push).

## Tests

- `CalendarEventTests` (domaine) : bornes en UTC et textes nettoyés ; fin avant le début, journée
  entière sans durée, 31 jours, rappel hors bornes refusés ; fenêtre du rappel dû ; modification
  qui déplace le rappel et refus sans effet ; chevauchement d'une période.
- `AgendaEndpointTests` :
  - un événement n'appartient qu'à son auteur, administrateur compris (404, invisible en lecture) ;
  - modification, suppression, audit `agenda.event.*` sans le titre ni la note ;
  - journée entière normalisée en dates ;
  - saisies invalides (400) ;
  - période obligatoire, ordonnée, 93 jours au plus ;
  - chaque source suit la clé de son module (lecteur, RH, administrateur) et l'affectation ;
  - périmètre d'unités (anomalies, échéances réglementaires du groupe ou d'une unité) ;
  - rappel dû dans le compteur et dans « Mes alertes », jamais chez un collègue, écarté puis revenu
    après un déplacement, absent des préférences ;
  - sans jeton, les routes répondent 401.
- `PostgresConstraintTests` : contraintes de contrôle et clé étrangère de l'auteur sur un vrai
  PostgreSQL.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent.
