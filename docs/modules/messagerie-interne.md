# Messagerie interne (module 1.10)

Échanger entre collègues sans quitter l'ERP, de préférence **à propos d'un dossier** : une facture
fournisseur, une réclamation, une anomalie. Cinquième des six sous-modules planifiés de « Mon
espace » à être livré ([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md),
§ 6, décisions 2, 5, 6 et 7).

## Ce que la messagerie est, et ce qu'elle n'est pas

Une conversation réunit deux participants ou plus autour d'un fil de messages texte, avec un sujet
facultatif et, si elle a été ouverte depuis un dossier, le rappel de ce dossier. Chaque participant
a sa marque de lecture ; un compteur de non-lus le suit dans la barre latérale et dans « Mon
espace ».

Ce n'est ni un courriel, ni un SMS, ni une messagerie instantanée : pas d'envoi hors de l'ERP, pas
de temps réel. Le compteur est relevé toutes les 60 secondes (décision 2).

## Règles

- **Texte seul**, de 1 à 4 000 caractères par message, plus au plus cinq liens vers des pièces de la
  GED, désignées par leur référence.
- **Un message envoyé ne se modifie pas et ne se supprime pas.** Son auteur, et lui seul, peut le
  **retirer** : le texte et les liens disparaissent, la trace « message retiré » reste à son rang,
  avec l'auteur et les dates. Un second retrait répond 409, un retrait par un autre participant 400.
- **Seuls les participants lisent une conversation**, administrateurs compris (décision 5). Pour
  tout autre compte, la conversation n'existe pas (404) : aucune route ne permet de lire les messages
  des autres.
- **Destinataires** : des comptes actifs, autres que soi, sans restriction d'unité (décision 6).
  Cinquante participants au plus, l'auteur compris. La liste est figée à la création.
- **Une conversation naît avec son premier message.**
- **Un dossier se rattache en entier ou pas du tout** (type, identifiant, référence). Il doit être
  dans le périmètre de l'auteur, et **chaque destinataire** doit avoir l'unité du dossier dans son
  périmètre : sans cette borne, « Discuter de ce dossier » ferait lire le dossier à qui ne le voit
  pas.
- **Les pièces GED jointes** doivent être actives et lisibles par **tous** les participants
  (`document.file.read` et unité de la pièce dans leur périmètre). Le message ne copie rien : il
  garde la référence et le titre, et la pièce s'ouvre dans la GED avec les droits de celui qui
  clique.
- **Accusé de lecture par participant** : le rang du dernier message lu. Il n'avance que vers
  l'avant ; ouvrir un fil le marque lu jusqu'au dernier message affiché.
- **Rétention** (décision 7) : la purge du journal d'audit supprime aussi les conversations dont le
  dernier message est plus ancien que le seuil, avec leurs participants, messages et liens.

## Données

Schéma `messaging` (migration `20261210000500_Messaging`), avec les droits du rôle applicatif dans
`deploy/postgres/create-app-role.sql` :

| Table | Rôle |
|---|---|
| `conversations` | sujet facultatif, dossier rattaché (`linked_subject_type`, `_id`, `_reference`), nombre de messages, date du dernier |
| `participants` | un compte par conversation (unique), date d'entrée, rang et date du dernier message lu |
| `messages` | rang unique dans la conversation, auteur, texte (nul une fois retiré), envoi, retrait |
| `message_documents` | liens d'un message vers des pièces GED (identifiant, référence, titre) |

Contraintes tenues par la base, même hors du domaine :

- dossier rattaché : trois colonnes toutes nulles ou toutes renseignées ;
- un texte **ou** un retrait, jamais les deux, jamais aucun ;
- rang de message strictement positif, unique par conversation ; nombre de messages et marque de
  lecture positifs ou nuls ;
- les comptes (participants, auteurs) ne se suppriment pas sous une conversation ; supprimer une
  conversation emporte ses participants, messages et liens.

## API

Toutes les routes exigent `messaging.conversation.use`. Le compte vient du jeton.

| Route | Effet |
|---|---|
| `GET /api/v1/messaging/conversations?subjectType=&subjectId=` | mes conversations, non lues en tête (filtrables sur un dossier) |
| `POST /api/v1/messaging/conversations` | crée une conversation et son premier message (201) |
| `GET /api/v1/messaging/conversations/{id}/messages` | fil complet, participants et accusés de lecture |
| `POST /api/v1/messaging/conversations/{id}/messages` | envoie un message (201) |
| `POST /api/v1/messaging/conversations/{id}/messages/{messageId}/withdraw` | retire son message |
| `POST /api/v1/messaging/conversations/{id}/read?upTo=` | avance sa marque de lecture (jusqu'au dernier message par défaut) |
| `GET /api/v1/messaging/unread-count` | messages et conversations non lus — la seule route relevée par le minuteur |
| `GET /api/v1/messaging/recipients` | comptes actifs proposés comme destinataires |

## Audit

| Action | Quand |
|---|---|
| `messaging.conversation.created` | création : participants, dossier rattaché, nombre de pièces |
| `messaging.message.sent` | envoi : rang, nombre de pièces |
| `messaging.message.withdrawn` | retrait : rang |

**Jamais le texte d'un message**, ni à la création ni au retrait. Les marques de lecture ne sont pas
auditées : une écriture à chaque ouverture de fil, sans valeur de preuve.

## Écran

Onglet 58, sous **Mon espace › Communication › Messagerie interne**.

- À gauche, la liste des conversations : non lues en tête, avec leur compteur, le dernier message
  et son auteur.
- À droite, le fil : messages dans l'ordre, « message retiré » à la place d'un message retiré,
  pièces GED, accusés de lecture. Le bouton **Retirer** n'apparaît que sur ses propres messages et
  demande confirmation. La zone de réponse accepte des références GED.
- **Nouvelle conversation** : destinataires (liste filtrable, choix multiple), sujet facultatif,
  premier message, références GED.
- **« Discuter de ce dossier »**, livré sur les factures fournisseurs (module 6) : ouvre la
  conversation la plus récente du dossier, ou prépare une nouvelle conversation rattachée, que
  l'opérateur peut encore détacher.

Le compteur de non-lus est relevé par un `DispatcherTimer` de 60 s qui n'appelle que
`/messaging/unread-count`. Il ne part jamais pendant un appel de l'opérateur, jamais deux fois à la
fois, jamais hors session, et un échec est avalé : le compteur garde sa dernière valeur. Il
s'affiche dans la barre latérale (seulement s'il y a des non-lus) et dans l'en-tête de « Mon
espace » ; un clic ouvre la messagerie.

## Jeu de démonstration

`tools/demo-seed/parts/70-pilotage.ps1` ouvre une conversation de la Direction vers le Contrôle de
gestion à propos de la délégation de signature, et le Contrôle y répond : la Direction trouve un
message non lu à sa connexion.

## Écarts assumés par rapport au cahier des charges

- Clé `messaging.conversation.use` au lieu de `messaging.use` : le registre des permissions exige
  trois segments.
- Quatrième table `message_documents` pour les liens GED.
- Une conversation naît avec son premier message.
- Un dossier rattaché borne les destinataires à ceux qui voient son unité.
- 404 et non 403 pour un non-participant.
- Les marques de lecture ne sont pas auditées.
- Routes supplémentaires : retrait et liste des destinataires.

## Hors périmètre

- Mon agenda (§ 7), lot suivant.
- Pièces jointes téléversées hors GED, courriel, SMS, temps réel.
- Ajout ou retrait de participants après la création.
- Réponse automatique d'absence.

## Tests

- `MessagingTests` (domaine) :
  - 1 à 4 000 caractères, blancs ignorés, rang positif ;
  - retrait par l'auteur seul, une fois, texte effacé ;
  - marque de lecture qui ne recule pas ;
  - rangs successifs et date du dernier message ;
  - dossier rattaché en entier ou pas du tout.
- `MessagingEndpointTests` :
  - seuls les participants lisent, administrateur compris (404) ;
  - compteur de non-lus et marque de lecture ;
  - retrait par l'auteur seul, 409 au second, audit sans le texte ;
  - 4 000 caractères au plus ;
  - destinataires actifs seulement ;
  - rattachement à un dossier et périmètre des destinataires ;
  - référence GED inconnue refusée ;
  - sans jeton, les routes répondent 401.
- `PostgresConstraintTests` : contraintes de contrôle, rang unique, clés étrangères des comptes et
  suppression en cascade, sur un vrai PostgreSQL.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent.
