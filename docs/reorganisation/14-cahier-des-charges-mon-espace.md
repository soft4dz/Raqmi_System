# 14 - Cahier des charges : les six sous-modules planifiés de « Mon espace »

Statut : **validé par le propriétaire le 8 décembre 2026**, avec les propositions du § 8 telles
quelles.

| Lot | État |
|---|---|
| Ma sécurité | ✅ livrée — module 1.6, onglet 54, [fiche](../modules/ma-securite.md) |
| Mes préférences | ✅ livrée — module 1.7, onglet 55, [fiche](../modules/mes-preferences.md) |
| Mes favoris | ✅ livrée — module 1.8, onglet 56, [fiche](../modules/mes-favoris.md) |
| Mes délégations | ✅ livrée — module 1.9, onglet 57, [fiche](../modules/mes-delegations.md) |
| Messagerie interne | ✅ livrée — module 1.10, onglet 58, [fiche](../modules/messagerie-interne.md) |
| Mon agenda | ✅ livrée — module 1.11, onglet 59, [fiche](../modules/mon-agenda.md) |

Écarts assumés de « Mes préférences » par rapport au § 3 :

- le format des nombres offre **deux** choix (« selon Windows » ou « 1 234,56 » partout) et non un
  choix libre des séparateurs. Les liaisons XAML de WPF ignorent toute personnalisation, et un même
  écran aurait montré deux formats ;
- l'unité par défaut s'applique à la saisie des recettes et à l'accueil d'un poste sans unité. Les
  seize autres listes d'unités l'adopteront écran par écran.

Écarts assumés de « Mes favoris » par rapport au § 4 :

- le rangement a **un écran** (onglet 56), alors que le § 4 n'en prévoyait pas. L'étoile et les
  sections de la barre latérale et de l'accueil sont livrées comme prévu, mais le glisser-déposer se
  fait dans cet écran, avec son équivalent clavier. Les rangées de la barre latérale ont déjà leur
  propre navigation au clavier, et un déplacement à la souris s'y serait confondu avec le clic qui
  ouvre ;
- la limite de 20 porte sur les favoris **visibles**. Un favori masqué (droit retiré) ne compte pas :
  le compte ne le voit pas et ne pourrait donc pas le retirer pour faire de la place.

Écarts assumés de « Mes délégations » par rapport au § 5 :

- la clé qui permet d'agir pour un absent s'appelle `workflow.delegation.manage` et non
  `approvals.delegations.manage` : elle rejoint la famille `workflow.*` des clés cibles du
  registre ;
- le délégataire doit **déjà** pouvoir décider des validations (`approvals.decide`). La délégation
  lui prête un rôle d'étape, pas l'accès à l'écran ;
- « le créateur d'une demande » (décision 4) est celui qui l'a **ouverte**
  (`ApprovalInstance.CreatedBy`). Il ne la valide pas, et personne ne la valide pour son compte. Une
  demande ouverte par le système n'exclut personne ;
- le délégataire ne peut pas révoquer ce qu'il a reçu (400) : seuls le délégant et un administrateur
  le peuvent ;
- le jeu de démonstration ouvre désormais ses demandes avec le compte administrateur, pour que les
  directeurs puissent les valider, et pose une délégation Direction vers Contrôle de sept jours.

Écarts assumés de la « Messagerie interne » par rapport au § 6 :

- la clé s'appelle `messaging.conversation.use` et non `messaging.use` : le registre des
  permissions exige trois segments (domaine, ressource, action) pour une clé cible ;
- une **quatrième table**, `messaging.message_documents`, porte les liens vers la GED. Une pièce
  est désignée par sa référence et doit être lisible par **tous** les participants (permission
  `document.file.read` et unité dans leur périmètre) ;
- une conversation naît avec son **premier message** : une conversation vide n'apprend rien à son
  destinataire ;
- retirer un message efface son texte **et** ses liens GED ; la trace « message retiré » garde le
  rang, l'auteur et les dates ;
- une conversation **rattachée à un dossier** exige que chaque destinataire ait l'unité du dossier
  dans son périmètre. La décision 6 (aucune restriction par unité) vaut pour les conversations
  libres ; sans cette borne, « Discuter de ce dossier » ferait lire un dossier à qui ne le voit pas ;
- un non-participant reçoit 404 et non 403 : l'existence d'une conversation ne se révèle pas ;
- les marques de lecture ne sont pas auditées (une écriture à chaque ouverture de fil, sans valeur
  de preuve). Les créations, envois et retraits le sont, **jamais avec le texte** ;
- la rétention (décision 7) passe par la purge du journal d'audit : une conversation dont le
  dernier message est plus ancien que le seuil est supprimée avec ses messages ;
- route supplémentaire `GET /messaging/recipients` (comptes actifs, pour le sélecteur) et route de
  retrait `POST /messaging/conversations/{id}/messages/{messageId}/withdraw`.

Écarts assumés de « Mon agenda » par rapport au § 7 :

- la clé s'appelle `workspace.agenda.use` (trois segments, comme toute clé cible) ; elle est semée
  dans tous les profils et n'ouvre aucune échéance par elle-même : chaque source exige encore la
  clé de lecture de son module ;
- une **instruction de direction** n'a pas de destinataire nommé : est « confiée » à la personne
  une instruction diffusée à tout le groupe ou à l'une de ses unités, qu'elle n'a pas encore
  accusée ;
- les **ordres de travail** n'ont pas de porteur nommé non plus : l'agenda montre ceux, encore
  ouverts, des unités de la personne ;
- les **ordres de paiement** n'ont pas d'unité : ils suivent la règle de l'écran de trésorerie
  (la clé de lecture suffit) ;
- une **absence validée** s'affiche du premier au dernier jour, pas seulement à sa date de fin ;
- les couleurs vont **par famille** de sources (personnel, exploitation, conformité, achats,
  finance, événements, RH), en reprenant les pinceaux du planning ;
- les vues jour et semaine sont des **listes chronologiques** par jour, pas une grille horaire ;
- un rappel dû est **une alerte de nature `Agenda`** dans « Mes alertes » : on peut l'écarter ou le
  reporter comme les autres, mais pas couper la nature (on retire le rappel sur l'événement). Un
  rappel est dû de son heure jusqu'à la fin de l'événement (au moins une heure après le début) ;
- route supplémentaire `GET /workspace/agenda/reminders/due-count`, la seule relevée toutes les
  60 s par le poste (décision 2), pour le compteur de la barre latérale ;
- `DELETE` supprime vraiment la ligne (un rendez-vous personnel n'a pas de valeur de preuve) et
  renvoie l'événement supprimé ; le journal d'audit garde les dates et le rappel, **jamais le
  titre, le lieu ni la note** ;
- un autre compte, administrateur compris, reçoit 404 et non 403 ;
- la période lue est bornée à 93 jours (400 au-delà), chaque source à 200 échéances et les
  événements à 500.

Le domaine 01 « Mon espace » compte six sous-modules déclarés dans l'arbre fonctionnel
(`FunctionalArchitectureCatalog.Tree.cs`) mais sans écran : **Ma sécurité**, **Mes préférences**,
**Mes favoris**, **Mes délégations**, **Messagerie interne** et **Mon agenda**. La fiche
[`docs/modules/mon-espace.md`](../modules/mon-espace.md) dit pourquoi chacun l'est resté. Ce
document décrit ce que chacun ferait, en partant de ce qui existe déjà dans le code, et liste les
décisions à prendre (§ 8).

## 1. Principes communs

- **Par compte, pas par poste.** Tout ce qui est décrit ici suit l'utilisateur d'un poste à
  l'autre et vit en base. Les réglages propres au poste restent dans `DesktopSettings`
  (adresse de l'API, unité du poste, derniers écrans ouverts).
- **Libre-service.** Chacun gère ses propres données sans permission d'administration, comme le
  changement de mot de passe aujourd'hui (`POST /api/v1/account/change-password`). Agir pour un
  autre demande une permission explicite et laisse une trace.
- **Le périmètre d'unité s'applique.** Rien ne montre à quelqu'un une donnée d'une unité à laquelle
  il n'est pas affecté (`UserUnitAssignment`), ni une donnée dont il n'a pas la permission de
  lecture : même filtre que les alertes et que « Mon espace ».
- **Heure d'Alger.** Dates et journées passent par `BusinessClock`.
- **Journal d'audit** pour toute écriture (`IAuditLogWriter`), avec des actions `account.*`,
  `approvals.delegation.*`, `messaging.*`, `agenda.*`.
- **Pas de rafraîchissement automatique aujourd'hui.** Le client Windows est monothread et
  n'appelle l'API qu'au fil des actions de l'utilisateur ; le seul envoi périodique, le battement du
  poste, profite d'un appel déjà fait (`MainWindow.xaml.cs`). L'API n'a aucune tâche de fond
  (`AddHostedService` absent). La messagerie et les rappels d'agenda en dépendent (§ 8, question 2).
- **Chaque lot est complet** : domaine, migration PostgreSQL (et droits dans
  `deploy/postgres/create-app-role.sql` si un schéma est créé), API, écran WPF, tests (SQLite, plus
  PostgreSQL pour les contraintes), fiche `docs/modules/`, entrée `tools/readiness/screens.json`,
  remplacement du nœud planifié de l'arbre par un écran, puis commit et push.

## 2. Ma sécurité

**But.** Voir et maîtriser l'accès à son compte : dernières connexions, postes connectés,
changement de mot de passe.

**Existant.** `User` porte `LastLoginAt`, `FailedLoginAttempts`, `LockedOutUntil`. Les jetons de
renouvellement (`RefreshToken` : `UserId`, `TokenHash`, `CreatedAt`, `ExpiresAt`, `RevokedAt`) ne
disent ni de quel poste, ni de quelle adresse, ni quand ils ont servi. Le journal d'audit trace déjà
`auth.login.success`, `auth.login.failed`, `auth.login.locked_out`, `auth.refresh.*` et
`security.account.password_changed`. La fenêtre `ChangePasswordWindow` existe.

**Écran.**
- En-tête : dernière connexion, nombre d'échecs récents, verrouillage éventuel.
- « Mes connexions » : les 30 dernières tentatives (date, réussite ou échec, adresse, poste), lues
  dans le journal d'audit.
- « Mes postes connectés » : une ligne par session ouverte (poste, version du client, ouverte le,
  dernière activité). Boutons **Déconnecter ce poste** et **Déconnecter tous les autres postes**.
- « Changer mon mot de passe » : la fenêtre existante.

**Règles.**
- Une session est une **famille de jetons** : la rotation d'un jeton garde l'identifiant de session.
  Déconnecter un poste révoque toute la famille ; le poste devra se reconnecter.
- Le renouvellement est refusé à un compte verrouillé. C'est le défaut P1 encore ouvert
  (`AuthenticationService.RefreshAsync` ne teste que `IsActive`) : il se corrige dans ce lot.
- On ne voit que ses propres connexions et sessions.
- Tant que P1-14 (`X-Forwarded-For`) n'est pas traité, l'adresse affichée derrière le proxy Caddy
  est celle du proxy : l'écran le dit.

**Données.** Colonnes ajoutées à `refresh_tokens` : `session_id`, `station_key` (déjà connu du
poste : `DesktopSettings.StationKey`), `client_version`, `ip_address`, `last_used_at`.

**API.** `GET /account/security` (résumé et historique), `GET /account/sessions`,
`POST /account/sessions/{id}/revoke`, `POST /account/sessions/revoke-others`.

**Acceptation.** Un poste déconnecté ne peut plus renouveler son jeton ; un compte verrouillé non
plus ; l'historique ne contient que les entrées de l'utilisateur ; chaque révocation est tracée
(`account.session.revoked`).

**Taille : S-M.**

## 3. Mes préférences

**But.** Retrouver son environnement de travail sur n'importe quel poste.

**Existant.** Uniquement des réglages de poste (`DesktopSettings`) : `Apparence`, `Densite`,
`RecentTabs`, `SidebarExpandedDomains`, `StationUnitCode`, `RememberedUserName`. Rien au niveau du
compte.

**Préférences proposées (v1).**

| Préférence | Effet |
|---|---|
| Écran d'accueil | l'écran ouvert après la connexion (parmi ceux autorisés) |
| Unité par défaut | présélectionnée dans les listes et saisies, parmi les unités affectées |
| Apparence et densité | suivent le compte ; le poste peut encore les forcer |
| Format des nombres | séparateur décimal et des milliers, indépendant de la langue de Windows : le même montant s'affiche et se saisit pareil sur tous les postes |
| Alertes | types d'alertes non critiques que l'on choisit de ne plus recevoir |

**Règles.** L'unité par défaut doit faire partie des affectations ; si l'affectation est retirée,
on revient à la première unité affectée. Une alerte de gravité critique ne peut pas être coupée.
Pas de choix de langue tant que l'arabe n'existe pas : l'écran ne propose pas ce qui n'existe pas.

**Données.** Table `security.user_preferences` (une ligne par utilisateur, colonnes typées).

**API.** `GET /account/preferences`, `PUT /account/preferences`.

**Taille : S.**

## 4. Mes favoris

**But.** Épingler les écrans dont on se sert tous les jours, sur tous ses postes.

**Existant.** « Derniers écrans ouverts » à l'accueil, propres au poste (`RecentTabs`). Chaque
écran a un identifiant stable dans l'arbre fonctionnel, indépendant de son onglet.

**Écran.** Pas d'écran dédié : une étoile sur chaque écran ouvert, une section « Mes favoris » en
tête de la barre latérale et sur l'accueil, réordonnable par glisser-déposer. Au plus 20 favoris.

**Règles.** Un favori vise un écran par son identifiant stable. Un écran dont on a perdu le droit
est masqué, pas supprimé : il revient si le droit revient.

**Données.** Table `security.user_favorites` (`user_id`, `screen_id`, `position`), unique par
couple utilisateur-écran.

**API.** `GET /account/favorites`, `PUT /account/favorites` (la liste ordonnée entière).

**Hors v1.** Les favoris d'enregistrements (un client, un fournisseur) : à reprendre si la v1 sert.

**Taille : S.**

## 5. Mes délégations

**But.** Pendant une absence, confier ses validations à un collègue, sans lui prêter tous ses droits.

**Existant.** Une étape de circuit exige un rôle (`ApprovalStep.RequiredRole`) ; `ApprovalService`
accepte la décision si ce rôle figure parmi ceux du décideur. La décision garde son auteur
(`ApprovalDecision.DecidedBy`). Le modèle de rôles n'a aucune notion de délégation. Je n'ai pas
trouvé de règle qui empêche le créateur d'une demande de la valider lui-même (§ 8, question 4).

**Périmètre v1 : la validation seulement.** Une délégation donne au délégataire, sur une période,
le droit de décider les étapes qui exigent un rôle du délégant. Elle ne lui donne aucune autre
permission : ni lecture supplémentaire, ni saisie.

**Écran « Mes délégations ».** Délégations données et reçues, actives, à venir et passées ;
création (délégataire, rôle ou tous les rôles de validation, période, motif) ; révocation. Dans
« Workflows & validations », une étape décidable par délégation est marquée « par délégation
de X ».

**Règles.**
- Délégataire actif, différent du délégant, et affecté aux unités concernées.
- Pas de délégation en chaîne : un délégataire ne peut pas déléguer ce qu'il a reçu.
- Durée maximale à fixer (proposition : 90 jours). La période est en journées d'Alger.
- Révocable à tout moment par le délégant ou un administrateur.
- La décision enregistre le délégant : « validé par Y pour le compte de X », dans la décision et
  dans le journal d'audit.
- Un administrateur peut créer la délégation d'un absent (permission
  `approvals.delegations.manage`).
- Le délégataire est prévenu par une notification (`AlertService.NotifyAsync` existe).

**Données.** Table `approvals.approval_delegations` ; colonne `on_behalf_of` ajoutée à
`approval_decisions`.

**API.** `GET /approvals/delegations`, `POST /approvals/delegations`,
`POST /approvals/delegations/{id}/revoke`.

**Acceptation.** Hors période, la délégation n'ouvre rien ; une délégation révoquée n'ouvre plus
rien ; la décision montre les deux noms ; la création, la révocation et chaque décision par
délégation sont tracées.

**Taille : M.**

## 6. Messagerie interne

**But.** Échanger entre collègues sans quitter l'ERP, de préférence **à propos d'un dossier** : une
facture, une réclamation, une anomalie, une réservation.

**Existant.** Les notifications (`UserNotification` : destinataire, titre, corps, source, lu le)
sont à sens unique. La GED sait déjà rattacher une pièce à un sujet (`DocumentSubjectType`).

**Écran.** Liste des conversations (non lues en tête, compteur), fil de messages, nouvelle
conversation (un ou plusieurs destinataires, sujet facultatif). Depuis un dossier qui le permet :
« Discuter de ce dossier », qui ouvre ou crée la conversation rattachée. Compteur de non-lus dans
la barre latérale et dans « Mon espace ».

**Règles.**
- Texte seul en v1 (4 000 caractères au plus par message), plus des liens vers des pièces de la GED
  déjà accessibles aux participants.
- **Un message envoyé ne se modifie pas et ne se supprime pas** ; son auteur peut le retirer, ce
  qui laisse une trace « message retiré ».
- Seuls les participants lisent une conversation. Un administrateur ne lit pas les messages des
  autres (§ 8, question 5).
- Accusé de lecture par participant (dernier message lu).
- Destinataires : utilisateurs actifs (§ 8, question 6 pour une restriction par unité).
- Pas de courriel, de SMS, d'appel ni de temps réel en v1.

**Données.** Nouveau schéma `messaging` : `conversations` (sujet facultatif), `participants`
(dernier lu), `messages`.

**API.** `GET /messaging/conversations`, `POST /messaging/conversations`,
`GET /messaging/conversations/{id}/messages`, `POST /messaging/conversations/{id}/messages`,
`POST /messaging/conversations/{id}/read`, `GET /messaging/unread-count`.

**Permission.** `messaging.use`, semée dans tous les profils.

**Taille : L.**

## 7. Mon agenda

**But.** Voir sur un calendrier ce qui attend la personne, et y noter ses propres rendez-vous.

**Deux couches.**

1. **Échéances déjà présentes dans l'ERP**, en lecture seule, chacune filtrée par la permission de
   lecture de sa source et par les unités de l'utilisateur. Un clic ouvre l'écran d'origine.

   | Source | Date lue |
   |---|---|
   | Anomalies et instructions de direction confiées à la personne | `DueOn` |
   | Ordres de travail de maintenance | `WorkOrder.DueDate` |
   | Échéances réglementaires | `DueOn` |
   | Contrats fournisseurs | `SupplierContract.EndDate` |
   | Factures fournisseurs et ordres de paiement | `DueDate` |
   | Événements MICE | `EventBooking.EventDate` |
   | Absences validées, fins de CDD (profils RH) | `AbsenceRequest.EndDate`, `EmploymentContract.EndDate` |

2. **Événements personnels** : titre, début et fin (heure d'Alger), journée entière, lieu, note,
   rappel. Visibles par leur seul auteur en v1.

**Écran.** Vues jour, semaine et mois ; liste « 14 prochains jours » ; couleur par source ;
création et modification des événements personnels.

**Règles.** Les rappels sont **calculés à la lecture** (l'API n'a pas de tâche de fond) : un
rappel échu apparaît dans « Mes alertes » au prochain appel. Pas de synchronisation avec Outlook ou
Google en v1.

**Données.** Table `workspace.calendar_events` (le schéma `workspace` est à créer : « Mon espace »
n'a aujourd'hui aucune table).

**API.** `GET /workspace/agenda?from=&to=` (les deux couches),
`POST`, `PUT`, `DELETE /workspace/agenda/events/{id}`.

**Taille : L.**

## 8. Décisions à prendre

| # | Question | Proposition |
|---|---|---|
| 1 | Ordre des lots | Ma sécurité, Préférences, Favoris, Délégations, Messagerie, Agenda |
| 2 | Rafraîchissement des non-lus et des rappels | une interrogation légère toutes les 60 s, limitée aux compteurs, dans un minuteur du client : c'est une exception assumée à la règle « aucun minuteur » |
| 3 | Délégations : quoi déléguer | les validations seulement, 90 jours au plus, sans chaîne |
| 4 | Créateur d'une demande | interdire qu'il la valide, en direct comme par délégation (aucune règle trouvée aujourd'hui) |
| 5 | Confidentialité des messages | aucun administrateur ne les lit ; seule une décision de justice ferait exception, par export base de données hors application |
| 6 | Destinataires de la messagerie | tout utilisateur actif ; pas de restriction par unité |
| 7 | Conservation des messages | celle du journal d'audit (paramètre global existant) |
| 8 | Agenda partagé (salles, équipes, invitations) | hors v1 ; à reprendre avec la messagerie |

## 9. Estimation

| Lot | Taille | Nouvelles tables | Dépend de |
|---|---|---|---|
| Ma sécurité | S-M | colonnes de `refresh_tokens` | — |
| Mes préférences | S | `security.user_preferences` | — |
| Mes favoris | S | `security.user_favorites` | — |
| Mes délégations | M | `approvals.approval_delegations` | décisions 3 et 4 |
| Messagerie interne | L | schéma `messaging` (3 tables) | décisions 2, 5, 6, 7 |
| Mon agenda | L | schéma `workspace` (1 table) | décision 2 |

Une fois les six livrés, le domaine 01 n'a plus de nœud planifié et la fiche « Mon espace » perd sa
section « Ce qui reste planifié ».
