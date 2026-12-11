# Alertes & notifications (module 25.2)

La boîte : ce qui arrive à échéance, et ce qu'on vous a signalé.

## Le module qui efface une phrase de neuf fiches

Neuf modules livrés portaient, noir sur blanc, *« aucun canal de diffusion dans le produit »* :
anomalies, réclamations, contrats fournisseurs, veille juridique, instructions de direction,
prospection, conformité hôtelière, gestion documentaire, maintenance technique.

**Il n'ouvre aucun canal externe pour autant.** Ni courriel, ni SMS, ni passerelle : il n'y a pas une
ligne de SMTP dans tout le dépôt, et en ajouter une supposerait une configuration, des identifiants,
une file d'envoi et un service de fond — dont aucun n'existe.

> La boîte est **dans l'application**, et l'écran le dit en bandeau. Un exploitant qui croit avoir
> été prévenu par courriel ne viendra jamais l'ouvrir.

## Deux natures, une boîte

| | **Alerte d'échéance** | **Notification d'événement** |
|---|---|---|
| Décrit | un **état qui dure** | un **fait passé** |
| Exemple | « ce préavis tombe dans 12 jours » | « on vous a affecté cette réclamation » |
| Stockée ? | **non — recalculée** à chaque ouverture | **oui** |
| Disparaît | d'elle-même, quand sa cause disparaît | jamais ; on la marque **lue** |
| Geste | **écarter**, avec report possible | **marquer lue** |

**C'est la distinction centrale du module.** Une alerte stockée resterait affichée après la clôture
de l'anomalie qu'elle annonce, et il faudrait une invalidation — « effacer les alertes devenues
fausses » — qu'**aucune tâche de fond ne pourrait exécuter** : il n'y a pas un `IHostedService` dans
tout le produit.

Calculée, elle est **toujours juste**. Une anomalie clôturée ce matin n'alerte plus cet après-midi,
sans que personne ait rien effacé. Un test le prouve.

Proposer « marquer lue » sur une alerte serait une promesse impossible : elle reviendrait au calcul
suivant, et l'opérateur conclurait que le bouton ne marche pas.

## Aucun ordonnanceur

Rien ne « se déclenche » à une heure : **la boîte calcule quand on l'ouvre**. C'est une limite — un
retard n'est vu que si quelqu'un regarde — et c'est aussi ce qui rend les alertes exactes.

## Sept sources, et un filtre par module

| Source | Ce qu'elle surveille | Défaut |
|---|---|---|
| Anomalies (22.6) | échéance de traitement | 3 j |
| Réclamations (18) | client **sans première réponse** | 1 j, **compté en heures** |
| Contrats fournisseurs (20) | préavis de dénonciation | 30 j |
| Veille juridique (23.6) | échéance de mise en conformité | 21 j |
| Instructions (22.8) | échéance d'application | 7 j |
| Prospection (20.2) | relance prévue | 2 j |
| Gestion documentaire (27) | fin de conservation | 90 j |

Chaque délai est justifié **par le geste qu'il faut préparer**, pas par une symétrie d'affichage :
dénoncer un contrat demande de rédiger, faire signer et envoyer en recommandé ; rappeler un client
demande une heure. Un délai unique serait faux pour les deux.

### Le filtre de droit, source par source

> La boîte agrège sept sources derrière **une seule route**. Sans filtre par module, elle
> contournerait sept politiques d'autorisation d'un coup — et deviendrait une fenêtre sur tout le
> produit pour qui détient la seule clé « alertes ».

Le service retire donc chaque source dont l'appelant n'a pas la clé de lecture, via un port ambiant
`ICurrentPermissions` — calqué sur `ICurrentUnitScope`, la convention du dépôt. Un profil
« lecture seule » ouvre sa boîte et n'y voit aucune anomalie ; un test le vérifie.

Les unités sont filtrées en plus, par la source elle-même.

**Une source qui échoue n'emporte pas la boîte** : l'exception est consignée et cette source rendue
vide. Un module en panne prive de *son* alerte, pas des six autres.

## L'écartement, et pourquoi il a une clé stable

Une alerte recalculée n'a pas de ligne où poser un état « lue ». Sans registre d'écartements, un
responsable reverrait indéfiniment la même alerte sur un contrat dont il a déjà décidé de ne rien
faire — et **une boîte dont on ne peut rien retirer est une boîte que personne ne regarde**.

La clé (`{source}:{identifiant}:{aspect}`) **ne contient ni date ni nombre de jours**. Un écartement
posé aujourd'hui doit retrouver son alerte demain, alors que le libellé sera passé de « dans 2
jours » à « demain ». Une clé qui bougerait avec l'affichage rendrait l'écartement inutile dès le
lendemain. Un test le vérifie.

**Le report existe parce que l'écartement définitif est dangereux** : sur une échéance légale,
écarter pour toujours revient à s'aveugler soi-même. Un report dans le passé est refusé — l'alerte
reviendrait aussitôt et l'opérateur croirait avoir agi.

## L'alerte mène quelque part

Chaque alerte porte l'onglet qui montre son objet, et le bouton « Ouvrir le module » y va. Sans lui,
l'alerte dit qu'il y a un problème sans dire où, et l'opérateur doit retrouver l'écran à la main —
ce que personne ne fait deux fois.

Cela a demandé d'exposer la navigation aux vues (`ModuleViewContext.NavigateTo`), par **le même
chemin** que la barre latérale et les cartes d'accueil : une seconde façon de changer d'onglet
désynchroniserait la barre latérale de l'écran affiché.

## Qui notifie, et comment

Les autres modules passent par `INotificationDispatcher`, **délibérément hors HTTP** — comme
`ILodgingService.PostModuleFolioChargeAsync`. Notifier n'est pas un geste d'utilisateur, c'est la
conséquence d'un geste métier ; l'exposer en route permettrait d'écrire dans la boîte de n'importe
qui sans qu'aucun fait ne se soit produit.

**Deux producteurs sont branchés :**

- affectation d'une **anomalie** (22.6),
- affectation d'une **réclamation** (18) — dont la fiche disait *« l'affectation se dit de vive
  voix »*.

La notification part **dans la même transaction** que le geste qu'elle annonce, ou pas du tout : une
notification qui annonce une affectation qui n'a pas eu lieu serait pire que pas de notification.

Deux règles du dispatcher :

1. **Il ne lève jamais.** Le métier passe d'abord ; une affectation refusée parce qu'une boîte pose
   problème serait incompréhensible.
2. **Il ne notifie pas l'auteur du geste.** Se notifier soi-même remplirait la boîte de celui qui
   travaille, et de lui seul.

Le destinataire est **un nom**, pas un identifiant de compte : c'est la convention de tout le dépôt
(les anomalies, les réclamations et les contrats nomment leur porteur par la chaîne d'acteur).

## La boîte est personnelle

Aucune route ne prend de destinataire. On ouvre **sa** boîte, on écarte **son** alerte, on marque
**sa** notification lue. Un test vérifie qu'un identifiant deviné ne permet pas de vider la boîte de
quelqu'un d'autre.

`notification.inbox.read` est **semée dans tous les profils** — comptoir compris : une boîte que la
moitié du personnel ne peut pas ouvrir ne prévient personne. Ce qu'elle *montre* reste borné par les
autres clés du profil.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `notification.inbox.read` | ouvrir sa boîte, écarter, reporter, marquer lu |
| `notification.alert.configure` | **régler les délais de prévenance, pour tout le groupe** |

Régler est séparé de consulter : le délai de prévenance d'un préavis engage l'établissement, et le
baisser silencieusement ferait rater des dénonciations sans que personne comprenne pourquoi.

## Limites dites

1. **Aucun canal externe** : ni courriel, ni SMS, ni notification poussée. Tout se lit dans
   l'application.
2. **Aucun ordonnanceur** : rien ne part la nuit. La boîte calcule à l'ouverture — un retard n'est
   vu que si quelqu'un regarde.
3. **Les réglages sont de portée groupe**, pas par unité ni par personne : le délai qu'il faut pour
   dénoncer un contrat ne dépend pas de l'hôtel.
4. **Deux producteurs de notifications seulement.** Les autres modules alertent par leurs
   **échéances**, calculées — ce qui couvre la demande de sept d'entre eux. Le dépôt d'une pièce
   (27), la diffusion d'une instruction (22.8) et l'accusé manquant ne notifient encore personne.
5. **Pas de messagerie interne, pas d'agenda** : les deux autres sous-modules de « Communication »
   restent planifiés.
6. **Pas de règle d'alerte libre.** Les sources sont celles du code ; on règle leur délai et on les
   active, on n'en écrit pas de nouvelles depuis l'écran.
7. **La transmission réglementaire du module 23** (services de police, ministère) **n'est toujours
   pas possible** : elle demandait un canal *externe*, que ce module n'apporte pas. La fiche de 23
   reste exacte sur ce point.

## Écran

Onglet 48, rangé sous **Mon Espace** et non sous Pilotage : une boîte d'alertes est personnelle
avant d'être un module de direction. Trois onglets internes — Échéances, Signalements, Réglages.

**Ce qui est en retard est le seul chiffre qui passe en rouge.** Peindre aussi le total des
échéances banaliserait celui-là : il y a toujours des échéances, il ne devrait jamais y avoir de
retard.

## Tests

`tests/RaqmiSystem.Tests/AlertTests.cs` — une alerte apparaît puis **disparaît d'elle-même** quand
l'anomalie est clôturée ; un profil « lecture seule » ne voit aucune alerte d'anomalie ; un
écartement survit au recalcul, un report dans le passé est refusé, et l'alerte se retrouve ; la
personne affectée est prévenue **et elle seule**, l'auteur du geste ne l'étant pas ; on ne marque pas
lue la notification d'un autre.

## Reste à faire

1. **Canal externe** (courriel) : configuration serveur, identifiants, file d'envoi — et un service
   de fond, qui n'existe pas encore dans le produit.
2. **Ordonnanceur** : un résumé quotidien suppose que quelque chose tourne sans que personne ouvre
   l'application.
3. Brancher les producteurs manquants : dépôt d'une pièce (27), diffusion d'une instruction (22.8),
   relance des accusés de réception manquants.
4. Messagerie interne et agenda — les deux autres sous-modules de « Communication ».
5. Réglage par personne, en plus du réglage de groupe.
