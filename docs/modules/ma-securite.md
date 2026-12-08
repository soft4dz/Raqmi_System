# Ma sécurité (module 1.6)

Voir et maîtriser l'accès à **son** compte : dernières connexions, postes connectés, mot de passe.
Premier des six sous-modules planifiés de « Mon espace » à être livré
([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md), § 2).

## Une session est une famille de jetons

Le jeton de renouvellement est à usage unique : chaque renouvellement le consomme et en émet un
autre. Un jeton isolé ne dit donc rien de la connexion qui l'a fait naître. Depuis ce module,
chaque jeton porte :

| Colonne (`security.refresh_tokens`) | Rôle |
|---|---|
| `session_id` | identifiant de la session, **hérité à chaque rotation** |
| `session_started_at` | la connexion par mot de passe qui a ouvert la session |
| `station_key`, `station_label`, `client_version` | le poste, **tel qu'il se déclare** à la connexion |
| `ip_address` | l'adresse vue par l'API à l'émission du jeton |

« Mes postes connectés » montre une ligne par session dont le jeton est encore renouvelable.
**Déconnecter un poste révoque toute la famille**, pas un jeton que la prochaine rotation aurait
remplacé.

Le poste est **déclaratif** : la clé d'installation, le nom de machine et la version sont envoyés
par le client Windows (`StationIdentity`) sans preuve. Ils servent à reconnaître une ligne à
l'écran, jamais à autoriser.

La migration `20261210000100_AccountSessions` ajoute les colonnes et fait de chaque jeton déjà émis
sa propre session. Elle est numérotée `20261210…` parce que les identifiants `202612090…` et
`202612091…` sont réservés aux douze migrations du découpage.

## Déconnecter agit au renouvellement

Un poste déconnecté ne peut plus obtenir de nouveau jeton et devra se reconnecter. **Son jeton
d'accès en cours reste valable jusqu'à son expiration, une heure au plus** : l'API ne relit pas la
base à chaque appel, et c'est ce qui la garde rapide. L'écran le dit au lieu de laisser croire à une
coupure immédiate.

## Un compte verrouillé ne renouvelle plus

Défaut relevé par le cahier des charges et corrigé dans ce lot. Le verrouillage (cinq mots de passe refusés) arrêtait les connexions
par mot de passe, mais une session déjà ouverte le traversait en se renouvelant indéfiniment.
`AuthenticationService.RefreshAsync` refuse désormais le renouvellement d'un compte verrouillé
(`auth.refresh.failed`, motif `locked_out`) ; le jeton présenté est consommé, la session s'arrête.

## La déconnexion ferme la session côté serveur

Le bouton « Se déconnecter » appelait seulement la fermeture locale : le jeton de renouvellement
restait valable quatorze jours, et le poste quitté serait resté parmi « mes postes connectés ». Il
appelle désormais `POST /account/sessions/current/revoke`, au mieux : cinq secondes au plus, et un
serveur injoignable n'empêche jamais de se déconnecter.

## API

| Route | Clé | Effet |
|---|---|---|
| `GET /api/v1/account/security` | `workspace.self.read` | dernière connexion, échecs récents, verrouillage, dernier changement de mot de passe, 30 dernières tentatives |
| `GET /api/v1/account/sessions` | `workspace.self.read` | les sessions actives, la courante en tête |
| `POST /api/v1/account/sessions/{id}/revoke` | `workspace.self.read` | ferme une session **de l'appelant** |
| `POST /api/v1/account/sessions/revoke-others` | `workspace.self.read` | ferme toutes ses sessions sauf la courante |
| `POST /api/v1/account/sessions/current/revoke` | aucune | la déconnexion |

**Le compte et la session courante viennent du jeton**, jamais de la requête. La session courante
est portée par le claim `session_id` de chaque jeton d'accès. Seul l'identifiant d'une session à
fermer voyage, et le service le cherche **parmi celles de l'appelant** : la session d'un autre
compte répond 404, exactement comme une session qui n'existe pas.

Un jeton émis avant ce module n'a pas de `session_id` : « déconnecter les autres postes » le refuse
(sans session courante, « les autres » voudrait dire « toutes »), et l'écran invite à se reconnecter.

### Pourquoi `workspace.self.read`, et pas aucune clé

Le changement de mot de passe reste ouvert à tout compte connecté : la fenêtre obligatoire de
première connexion l'appelle avant tout écran. « Ma sécurité » est un écran du domaine Mon espace,
et ses routes suivent la clé qui ouvre ce domaine — **semée dans tous les profils**. La déconnexion,
elle, n'exige aucune clé : un compte doit toujours pouvoir se déconnecter.

## Historique des connexions

Lu dans le journal d'audit, **par identifiant de compte** (`auth.login.success`, `auth.login.failed`,
`auth.login.locked_out`). Une tentative sur un identifiant inconnu n'a pas de compte et n'apparaît
chez personne. Le poste déclaré est désormais écrit dans le détail de chaque tentative
(`{"reason":…,"station":…}`), sérialisé et borné à 64 caractères.

Lire ses propres connexions n'exige pas `audit.read`, pour la même raison que « Mon activité ».

**L'adresse affichée derrière le proxy Caddy est celle du proxy** tant que P1-14
(`X-Forwarded-For`) n'est pas traité : l'écran le dit.

## Audit

| Action | Quand |
|---|---|
| `account.session.revoked` | un poste déconnecté (ou la déconnexion) : session, poste, adresse |
| `account.session.revoked_others` | « déconnecter tous les autres postes » : nombre et postes |
| `auth.refresh.failed` (`locked_out`) | renouvellement refusé à un compte verrouillé |

## Écran

Onglet 54, sous **Mon espace › Mon compte › Ma sécurité**. En-tête : dernière connexion, postes
connectés, échecs récents (en rouge s'il y en a), verrouillage, état du mot de passe. Deux onglets :

- **Mes postes connectés** — « Ce poste » est marqué et ne se déconnecte pas d'ici (c'est le bouton
  « Se déconnecter » de l'en-tête) ; « Déconnecter ce poste » et « Déconnecter tous les autres
  postes » demandent confirmation, Non par défaut.
- **Mes connexions** — les trente dernières tentatives, réussies ou refusées, avec leur poste.

« Changer mon mot de passe » ouvre la fenêtre existante, par la fenêtre principale : c'est elle qui
efface les identifiants mémorisés du poste après un changement.

Les instants sont rendus à l'heure d'Alger par le serveur (`BusinessClock`).

## Hors périmètre

- La double authentification (hors v1, décision du cahier des charges).
- La coupure **immédiate** d'un jeton d'accès : elle supposerait une lecture de la base à chaque
  appel, ou une liste de révocation partagée.
- La gestion des sessions **des autres** par un administrateur (`Sessions et politiques de sécurité`,
  domaine 02, reste planifié).

## Tests

- `AccountSecurityEndpointTests` : une session par connexion avec son poste, la courante reconnue ;
  la rotation garde session et poste ; un poste déconnecté ne renouvelle plus et les autres si ;
  « déconnecter les autres » garde la courante ; la session d'un autre compte est introuvable et
  reste ouverte ; un compte verrouillé ne renouvelle plus ; l'historique ne montre que les
  tentatives du compte, avec leur poste ; la déconnexion ferme la session ; les routes exigent un
  jeton.
- `RefreshTokenTests` : ouverture de session, rotation (session, poste, début, adresse), bornage des
  données déclarées.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent ; le snapshot est son Designer.
