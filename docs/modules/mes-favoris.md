# Mes favoris (module 1.8)

Épingler les écrans dont on se sert tous les jours et les retrouver sur tous ses postes. Troisième
des six sous-modules planifiés de « Mon espace » à être livré
([cahier des charges](../reorganisation/14-cahier-des-charges-mon-espace.md), § 4).

## Trois surfaces, une seule liste

| Surface | Rôle |
|---|---|
| **Étoile** à gauche du fil d'Ariane | épingle ou retire l'écran affiché ; pleine si l'écran est un favori |
| **Section « Mes favoris »** en tête de la liste de la barre latérale | ouvre un favori en un clic, dans l'ordre choisi |
| **Section « Mes favoris »** de l'accueil, au-dessus des derniers écrans ouverts | les mêmes, en puces |
| **Écran « Mes favoris »** (onglet 56) | réordonner, retirer, ajouter un écran sans l'ouvrir |

Les trois surfaces lisent la **dernière liste rendue par le serveur**. Aucune ne la modifie sans
passer par lui : un favori affiché est toujours un favori enregistré. Chaque geste est enregistré
aussitôt, il n'y a pas de bouton « Enregistrer ».

Les **derniers écrans ouverts** de l'accueil restent ce qu'ils étaient : propres **au poste**. Ils
ne deviennent pas des favoris, et la migration ne reprend aucune donnée.

## Règles

- **Un favori vise un écran par son identifiant stable** de l'arbre fonctionnel
  (`01.compte.securite.ma-securite`), jamais par son onglet : l'ordre des onglets est un détail du
  client Windows.
- **On n'épingle que ce qu'on peut ouvrir.** Les écrans permis sont ceux de l'écran d'accueil des
  préférences (`AccountScreens.Openable`, source commune) : chemins primaires ouvrables dont le
  compte a la permission de lecture. Le serveur refuse (400) un écran inconnu, interdit, vide ou en
  double.
- **Vingt favoris visibles au plus.** Le vingt et unième est refusé ; l'étoile et l'écran le disent
  avant même d'appeler le serveur.
- **Un favori dont le droit a été retiré est masqué, pas supprimé.** Il n'est plus rendu, la réponse
  en donne le nombre (`HiddenCount`), l'écran le signale, et il revient **à sa place** si le droit
  revient. Les favoris masqués ne comptent pas dans la limite : le compte ne peut pas les retirer,
  puisqu'il ne les voit pas.

## Remplacer la liste sans perdre les favoris masqués

Le client n'envoie que la liste **visible**, entière et ordonnée (`PUT`). `UserFavorite.Arrange`
recompose la liste enregistrée :

- chaque place masquée de l'ancienne liste reste à son indice ;
- les places visibles reçoivent la liste demandée, dans l'ordre ;
- ce qui reste de la demande s'ajoute à la fin.

Avec `[A, H, B]` où `H` est masqué : demander `[B, A]` donne `[B, H, A]`, demander `[B]` donne
`[B, H]`, demander `[B, A, C]` donne `[B, H, A, C]`.

Rejouer la même liste ne réécrit rien et ne laisse pas de trace.

## Données

Table `security.user_favorites` (migration `20261210000300_UserFavorites`) :

| Colonne | Rôle |
|---|---|
| `user_id`, `screen_id` | clé primaire : un même écran ne s'épingle qu'une fois par compte |
| `position` | rang d'affichage, de 0 à n-1 |
| `created_at` | date d'épinglage |

La position **n'est pas unique**. Échanger deux favoris réécrit deux positions dans la même
transaction, et une contrainte vérifiée ligne à ligne le refuserait. Le service, seul à écrire,
numérote toujours de 0 à n-1. L'identifiant d'écran n'est pas une clé étrangère : l'arbre vit dans
le code. Un écran disparu d'une version à l'autre reste en base comme un favori masqué. Les favoris
sont supprimés avec le compte.

## API

| Route | Clé | Effet |
|---|---|---|
| `GET /api/v1/account/favorites` | `workspace.self.read` | favoris visibles dans l'ordre, nombre de masqués, limite |
| `PUT /api/v1/account/favorites` | `workspace.self.read` | remplace la liste ordonnée des favoris **visibles** |

Le compte vient du jeton, jamais du corps. Même clé que « Ma sécurité » et « Mes préférences »,
semée dans tous les profils. Chaque favori reste gardé par la clé de lecture de son propre écran.

## Audit

| Action | Quand |
|---|---|
| `account.favorites.updated` | chaque changement de la liste, avec les écrans ajoutés, retirés et le total |

## Écran

Onglet 56, sous **Mon espace › Mes documents et favoris › Mes favoris**.

- À gauche, la liste dans l'ordre de la barre latérale. On la réordonne par glisser-déposer, ou au
  clavier : **Alt+Haut / Alt+Bas** déplacent la ligne sélectionnée, **Suppr** la retire, **Entrée**
  ouvre l'écran. Les boutons Ouvrir, Monter, Descendre et Retirer font la même chose.
- À droite, « Ajouter un écran » : les écrans ouvrables pas encore épinglés, dans l'ordre de l'arbre.
- En tête, le compteur « n / 20 favoris ». Un bandeau signale les favoris masqués.

L'étoile, la barre latérale et l'accueil suivent chaque geste aussitôt.

Les boutons « Mes préférences » et « Ma sécurité » de l'en-tête de l'accueil mènent désormais aux
écrans 1.7 et 1.6. Avant leur livraison, ils ouvraient Paramétrage global et la fenêtre du mot de
passe. Ils y retombent pour un profil qui ne peut pas ouvrir ces écrans.

## Écart assumé par rapport au cahier des charges

Le § 4 ne prévoyait **pas d'écran dédié** : une étoile, une section en tête de la barre latérale et
de l'accueil, « réordonnable par glisser-déposer ». L'étoile et les deux sections sont livrées.
Le rangement vit dans un écran à part, pour deux raisons :

- les rangées de la barre latérale sont des boutons qui ont leur propre navigation au clavier
  (flèches, Origine, Fin, Échap). Y greffer un glisser-déposer aurait mélangé le clic qui ouvre et le
  geste qui déplace ;
- le glisser-déposer doit avoir un équivalent clavier, qui demande une liste sélectionnable.

L'écran sert aussi à ajouter un écran sans l'ouvrir et à voir les favoris masqués.

## Hors périmètre

- Les favoris d'enregistrements (un client, un fournisseur) : à reprendre si la v1 sert.
- Les favoris propres à un poste : les derniers écrans ouverts en tiennent lieu.

## Tests

- `AccountFavoritesEndpointTests` :
  - un compte neuf n'a aucun favori ;
  - la liste enregistrée est relue dans l'ordre, rejouée sans trace, vidée, et tracée (4 entrées pour
    5 envois) ;
  - un écran inconnu, interdit ou vide ne s'épingle pas ;
  - un écran en double ou un vingt et unième favori est refusé ;
  - un favori devenu interdit est masqué, garde sa place en base et survit au remplacement, même par
    une liste vide ;
  - les favoris d'un compte ne sont pas ceux d'un autre ;
  - les routes exigent un jeton ;
  - tous les identifiants d'écran tiennent dans la colonne.
- `UserFavoriteTests` : forme des identifiants et positions, rang des favoris masqués (cinq cas),
  doublons et identifiants vides, limite portée par les seuls favoris visibles.
- `MigrationDesignerConsistencyTests` : la migration est l'écart exact entre son Designer et le
  précédent.
