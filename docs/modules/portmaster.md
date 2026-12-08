# PortMaster — emplacements, bateaux et contrats d'amarrage (module 26)

Un port de plaisance rattaché à un complexe hôtelier : le référentiel des emplacements, celui des
bateaux, et les contrats qui lient les deux.

## Ce qui n'est pas livré, et il faut le lire avant le reste

**Aucune facturation.** Le contrat porte un tarif mensuel figé à la signature, et c'est tout : le
module n'émet aucune facture, ne calcule aucun prorata au départ anticipé, n'alimente ni la
trésorerie ni le CA journalier. Le catalogue annonçait « bateaux, emplacements, contrats et
facturation » ; sa description a été réduite à ce qui existe (`ModuleCatalog.cs`), parce qu'un
exploitant qui compterait sur ce module pour facturer ses amodiataires découvrirait le trou en fin
de mois.

Pas de plan de port graphique non plus, pas de gestion des fluides (eau, électricité au ponton),
pas de mouvements journaliers (entrées/sorties du bassin), pas de liste d'attente.

## La règle qui porte le module est physique, pas commerciale

Un emplacement a **trois** dimensions : longueur, largeur (bau) et tirant d'eau admissibles. Un
bateau doit tenir sur les trois.

~~~
Berth.Accepts(Vessel) -> string?   (null = accepté ; sinon le motif exact du refus)
   longueur   > MaxLengthMeters -> « Le bateau mesure 15 m de long ; l'emplacement A01 en admet 12. »
   largeur    > MaxBeamMeters   -> « … de large ; … »
   tirant     > MaxDraftMeters  -> « … tire 3 m d'eau ; … »
~~~

C'est l'équivalent marina de la survente d'une chambre, en pire : une chambre survendue se
reloge, un bateau trop profond touche le fond et un bateau trop large empêche son voisin
d'entrer. La vérification vit donc dans le domaine, pas dans l'écran, et **le refus nomme le côté
qui bloque** — un refus muet obligerait la capitainerie à tâtonner sur trois mesures.

L'écran ne recalcule rien : il affiche le refus du serveur.

## Le chevauchement est le second risque

Deux contrats actifs sur le même emplacement aux mêmes dates, c'est deux bateaux à la même place.
La règle est vérifiée au service, en transaction **Serializable**, parce que deux saisies
simultanées lisent toutes deux « libre ».

L'index unique filtré en base ne ferme que le cas de deux contrats **démarrant le même jour** :
exprimer un chevauchement général demanderait une contrainte d'exclusion PostgreSQL sur un
intervalle, hors de portée d'EF Core et de SQLite. La transaction sérialisable est donc la vraie
garantie ; l'index est la ceinture.

## Le tarif est copié, pas relu

`BerthAssignment.MonthlyRate` est figé à la signature depuis l'emplacement. Changer la grille du
port demain ne réécrit pas un contrat en cours — exactement comme une ligne de facture ne relit
pas le prix de l'article.

## Terminer n'est pas annuler

| Geste | Quand | Ce qu'il laisse |
|---|---|---|
| **Terminer** | contrat commencé | statut `Ended`, une date de départ, un motif |
| **Annuler** | contrat jamais commencé | statut `Cancelled`, un motif |

Un contrat dont la période a débuté **ne s'annule pas** : le bateau a occupé la place, le service
a été consommé. Il se termine, avec une date, pour que la facturation au prorata ait une borne le
jour où elle existera et que l'emplacement se libère à une date connue.

Un départ anticipé est légitime et attendu — un plaisancier part avant terme — mais il est
**daté**.

## Périmètre d'unité

Les routes désignent leurs objets par `Guid` : le filtre d'unité n'est donc pas porté par
`UnitScopeEndpointFilter` mais par `MarinaService`, qui restreint chacune de ses requêtes au
périmètre du jeton. Un bateau et son emplacement doivent appartenir à la même unité.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `marina.berth.read` | consultation des emplacements, bateaux et contrats |
| `marina.berth.manage` | tenue du référentiel : créer un emplacement, enregistrer un bateau |
| `marina.contract.manage` | **signer**, terminer ou annuler un contrat d'amarrage |

La troisième est séparée des deux autres à dessein : tenir le référentiel du port n'est pas le
même geste qu'engager une place et un tarif.

## Écran

Onglet 35, trois volets : *Emplacements*, *Bateaux*, *Contrats d'amarrage*. La règle des trois
côtes est annoncée dans le bandeau ; seuls les emplacements **actifs** sont proposés à la
signature.

## Tests

`tests/RaqmiSystem.Tests/MarinaTests.cs` — les trois côtés refusés séparément et nommés, le
chevauchement, le tarif figé et le refus d'annuler un contrat commencé.

## Reste à faire

1. Facturation : émission d'une facture mensuelle, prorata au départ anticipé, lien trésorerie.
2. Fluides au ponton (relevés eau/électricité) et refacturation.
3. Mouvements journaliers et liste d'attente.
