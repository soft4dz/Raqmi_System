# POS — points de vente (V2 : plan de salle, encaissement, caisse)

La V1 prenait des commandes et les envoyait en préparation. Elle n'encaissait rien : elle
libérait la table sans jamais enregistrer un dinar. Ce lot ferme cet écart.

Un ticket réglé produit désormais ses effets **hors du module**, et c'est là tout l'objet du lot :

~~~
Ticket servi (PosOrder, statut Served)
        v
Règlement (PosPayment) --- espèces / carte ---> ITreasuryService : encaissement créé PUIS confirmé
        |                                                            (référence = numéro de ticket)
        +----------------- transfert chambre ---> ILodgingService.PostModuleFolioChargeAsync
        |                                          une ligne de folio PAR TAUX DE TVA,
        |                                          clé d'idempotence POS:<ticket>:<taux>
        v
Solde nul -> statut Settled
        v
IStockOperationService.RegisterSaleAsync (référence = numéro de ticket, idempotente)
~~~

**Une seule transaction Serializable** couvre l'ensemble. Un refus à n'importe quelle étape —
pièce justificative manquante en trésorerie, folio fermé, stock insuffisant — annule tout le
règlement : jamais d'encaissement en face d'un ticket resté impayé, jamais de sortie de stock
sans vente.

## Le numéro de ticket est la référence partagée

Alloué **à l'ouverture** (`PosTicketSequence`, un compteur par point de vente et par journée
métier, jeton de concurrence sur le dernier numéro), de la forme `T-20260914-0042`.

Il sert de référence à l'encaissement en trésorerie, de clé d'idempotence à la sortie de stock et
de clé d'idempotence à la ligne de folio. C'est ce qui rend un rejeu — réseau coupé, double clic,
reprise après incident — inoffensif de bout en bout. Alloué à l'ouverture et non au règlement pour
qu'un serveur puisse l'annoncer pendant tout le service ; un numéro brûlé par un ticket annulé est
sans conséquence, à la différence d'un numéro de facture.

## La date métier vient du PMS

Un ticket ouvert à 01h00 appartient au service de la veille tant que la journée n'a pas été
clôturée : le module lit `ILodgingOperationsService.GetBusinessDateAsync`, la même date que le
reste du produit. Utiliser la date système ferait basculer la recette du bar dans une journée que
personne n'a contrôlée, et le Z du soir ne retrouverait pas ses tickets.

## La session de caisse

**Aucun encaissement en espèces ou par carte n'est possible hors d'une session ouverte.** Ce n'est
pas une commodité, c'est le contrôle interne du module : sans session, il n'existe aucun montant
attendu à confronter au tiroir en fin de service, donc aucun écart imputable à quelqu'un — la
faille exacte par laquelle disparaît la recette d'un bar.

| | |
|---|---|
| Ouverture | fond de caisse, journée métier, caissier. **Une seule session ouverte par point de vente**, garantie par un index unique filtré. |
| Pendant | la session accumule elle-même espèces et carte, dans la même transaction que le règlement qui les produit. |
| Clôture Z | **refusée tant qu'un ticket attend son règlement** : clôturer sur un service inachevé produirait un attendu faux. |
| Écart | `écart = compté − attendu`, avec `attendu = fond + espèces encaissées`. Les deux sont conservés : on ne corrige jamais l'attendu pour faire tomber l'écart à zéro. |

La carte est un **total de contrôle**, pas de la caisse : elle sert à rapprocher le bordereau du
terminal, indépendant du tiroir.

## Règlement partagé

Un ticket porte plusieurs règlements : au restaurant, deux convives qui partagent l'addition sont
la règle. Le ticket accumule jusqu'à son solde et bascule seul en `Settled`. Un règlement qui
dépasse le solde est **refusé plutôt qu'arrondi** — rendre la monnaie est un geste de caisse, pas
une écriture.

**Le transfert chambre prend le ticket entier et doit être le seul règlement.** Si une partie
avait déjà été encaissée en espèces, il faudrait décider quel taux de TVA part en chambre et lequel
reste en caisse : une règle que personne ne peut deviner et qui fausserait la TVA des deux côtés.
La limite est donc dite plutôt que devinée.

## Carte, articles et stock

Un produit peut être rattaché à un **code article du catalogue**. Ce rattachement — et lui seul —
permet à un ticket réglé de sortir la marchandise du stock, via le magasin déclaré sur le point de
vente. Un produit sans article reste vendable : un couvert ou un droit de bouchon n'a rien à sortir
d'un magasin.

Quand le produit est rattaché, **la TVA vient de l'article**, pas de la saisie : un ticket transféré
sur une note finit dans une facture et dans le registre TVA, et deux taux différents pour le même
article selon le point de vente rendraient la déclaration fausse. Le **prix**, lui, reste celui de
la carte — une boisson se vend plus cher en terrasse que le prix catalogue, et c'est légitime.

Un ticket portant un article suivi mais dont le point de vente n'a **pas** de magasin est refusé au
règlement, plutôt que vendu en silence pendant que l'inventaire continue de le compter.

## Plan de salle

Le plan est une **grille de salle** (rangée, colonne), pas un dessin vectoriel : une grille se
saisit sans souris, se relit sur un écran tactile médiocre et ne casse pas quand la fenêtre change
de taille. Créer un point de vente pose d'emblée N tables en grille de dix par rangée ; chaque table
se renomme, se redimensionne et se déplace ensuite.

Une table occupée affiche son numéro de ticket et son montant courant, le tout en **une seule
requête** pour la salle entière. Le numéro 0 n'est jamais une table : c'est le comptoir, et
plusieurs ventes simultanées y sont normales.

## Autorisations : cinq clés qui ne se recouvrent pas

| Clé | Geste |
|---|---|
| `fnb.pos.read` | consulter |
| `fnb.pos.manage` | ouvrir un ticket, saisir, envoyer, terminer le service, annuler |
| `fnb.pos.prepare` | avancer un bon au poste |
| `fnb.pos.settle` | encaisser |
| `fnb.cash_session.manage` | ouvrir et clôturer le tiroir |

C'est la séparation des tâches réelle en restauration : un serveur saisit, un caissier encaisse, un
responsable déclare l'écart. Donner les cinq à la même clé viderait la clôture de caisse de son
sens.

**Périmètre d'unité :** ces routes désignent un point de vente par son identifiant, jamais par un
code d'unité — le filtre d'API ne peut donc rien en dire. C'est `PosService` qui filtre **chacune**
de ses requêtes sur le périmètre du jeton (`ICurrentUnitScope`), listes comme accès par identifiant.

## Garanties de base

- une seule addition vivante par table (index unique filtré sur `Open`/`Served`) — **un ticket
  servi mais non réglé tient toujours la table** ;
- une seule session de caisse ouverte par point de vente (index unique filtré) ;
- numéro de ticket unique par point de vente ;
- jeton de concurrence sur le ticket : deux serveurs sur la même table, le second est refusé ;
- jeton de concurrence sur le compteur de tickets : deux ouvertures simultanées n'allouent pas le
  même numéro ;
- quantité et montant strictement positifs (contraintes CHECK).

## Limites explicites, dites aussi à l'écran

- **Aucune écriture comptable, et aucune alimentation du CA journalier.** L'interface comptable du
  produit n'existe pas : la recette du bar n'arrive pas en comptabilité toute seule. C'est la
  limite la plus coûteuse du module et elle ne lui appartient pas.
- **Pas de contre-passation d'un ticket réglé.** Un ticket qui porte un règlement ne s'annule plus ;
  la correction passe par l'annulation de l'encaissement en trésorerie.
- **Pas de remise, ni sur ligne ni sur ticket.** Pas d'annulation d'une ligne isolée.
- **Pas d'impression matérielle** : ni bon cuisine, ni ticket client. Les bons sont à l'écran.
- **Pas de mode hors connexion**, pas de tiroir-caisse piloté, pas de terminal de paiement intégré :
  le montant carte est saisi, il n'est pas lu du TPE.
- Les transferts chambre ne sont **pas** rattachés à une session de caisse : ils n'entrent dans
  aucun tiroir et sont encaissés par le PMS au départ du client. Les compter au Z ferait compter
  deux fois le même argent.
- La liste montre les 250 tickets prioritaires (vivants d'abord, puis récents) ; l'historique de
  caisse, les 120 dernières sessions.

## Validation

`PosSettlementTests` joue en HTTP de bout en bout : refus hors session, encaissement espèces avec
vérification de l'encaissement **réellement confirmé en trésorerie**, règlement partagé
espèces + carte, refus de la carte sans compte encaisseur, clôture Z refusée sur service inachevé
puis écart figé, sortie de stock réelle et refus quand le magasin manque, transfert chambre avec
une ligne de folio par taux de TVA et rien en caisse.

`OperationsV1EndpointTests` couvre la prise de commande, les prix, la préparation, les conflits de
version et le cloisonnement hôtelier. `OperationsV1PostgresTests` prouve contre du vrai PostgreSQL
les deux index uniques filtrés (table vivante, session ouverte).

Aucun de ces tests ne remplace une recette sur terminal tactile.
