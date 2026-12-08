# Appels d'offres — module 12.5

> Onglet 52 · permissions `purchasing.tender.read` / `.manage` / `.open` / `.award`

## Le dernier maillon du domaine 12

La commande, la réception et la facture fournisseur existaient depuis des mois. La **mise en
concurrence qui les précède** n'existait nulle part — et le sous-module « Demandes de prix et
comparatifs » l'annonçait sans écran depuis le premier jour.

## Le secret des plis

C'est l'invariant central, et ce qui distingue un appel d'offres d'une négociation : une
consultation dont on peut lire les montants avant l'ouverture est une négociation où le dernier
arrivé gagne.

**Il est tenu par la projection du serveur, pas par l'écran.** Tant que la consultation n'est pas
ouverte, `TenderBidResponse.Total` et `.Lines` valent `null` — le serveur ne les envoie pas. Masquer
une colonne n'arrêterait personne qui tient un client HTTP ; et dans une consultation, celui qui
dépouille est précisément celui qui a le plus de raisons de vouloir regarder avant les autres.

**`null` et non liste vide** : « scellé » et « aucun lot chiffré » ne sont pas la même nouvelle.
L'écran affiche « — scellé — » sur l'un et « aucun lot chiffré » sur l'autre.

**Même l'audit ne porte aucun montant** au dépôt d'un pli. Une trace d'audit se lit, et la lire en
avance reviendrait exactement à ouvrir le pli. On y inscrit qui a déposé, quand, et sur combien de
lots — jamais combien.

## L'ouverture : un acte unique et daté

Elle ne se rejoue pas. Une seconde ouverture voudrait dire qu'entre les deux, quelqu'un a pu déposer
en connaissant les offres déjà faites. Il n'existe **aucun chemin de retour**, et la confirmation de
l'écran le dit en toutes lettres.

Une contrainte `CHECK` en base lie l'état à la présence de la date d'ouverture :

```sql
("Status" IN ('Ouvert','Attribue') AND "OpenedAt" IS NOT NULL)
OR ("Status" NOT IN ('Ouvert','Attribue') AND "OpenedAt" IS NULL)
```

Une ligne qui la violerait rendrait des plis lisibles sans que personne n'ait ouvert quoi que ce
soit.

## Quatre clés, et la séparation est le module

| Clé | Ce qu'elle ouvre |
|---|---|
| `…tender.read` | consulter — sans jamais voir un montant avant l'ouverture |
| `…tender.manage` | créer, composer les lots, publier, **enregistrer** les plis |
| `…tender.open` | **ouvrir** les plis |
| `…tender.award` | attribuer un lot, ou le déclarer infructueux |

Celui qui enregistre les plis ne doit pas être celui qui les ouvre : sinon il connaît les montants
avant tout le monde et rien ne l'empêche d'en déposer un de plus. Et celui qui ouvre n'est pas
forcément celui qui attribue : **dépouiller est un constat, attribuer est une décision.**

## Attribuer hors moins-disant exige un motif écrit

Cela arrive tous les jours pour de bonnes raisons — délai, qualité, capacité. Ce qui est
inacceptable n'est pas de le faire, c'est de le faire **sans que personne ne l'ait dit**. Le domaine
refuse l'attribution ; l'écran demande le motif *avant* l'appel plutôt que de laisser découvrir le
refus après avoir tout composé.

Le moins-disant est **calculé à la lecture, jamais figé** : un pli retiré change la réponse, et un
« moins-disant » gelé mentirait dès le lendemain. Ce qui est figé, c'est ce que quelqu'un a
**décidé** : le montant retenu et le motif, portés par le lot.

## Trois autres gardes, dans le domaine

1. **Aucun dépôt après la date limite** — un dépôt le jour même passe, le lendemain non.
2. **Un seul pli par fournisseur**, garanti aussi par un index unique : deux dépôts simultanés
   passeraient tous deux la vérification applicative.
3. **Aucune attribution à qui n'a pas chiffré le lot** — ce ne serait pas une attribution, mais un
   gré à gré déguisé.

L'état « Attribuée » est **dérivé** des lots, jamais saisi : le saisir permettrait de déclarer la
consultation terminée en laissant un lot en suspens.

## Routes

| Méthode | Route | Clé |
|---|---|---|
| `GET` | `/api/v1/tenders` | `…read` |
| `GET` | `/api/v1/tenders/{id}` | `…read` |
| `POST` | `/api/v1/tenders` | `…manage` |
| `PUT` | `/api/v1/tenders/{id}` | `…manage` |
| `POST` / `DELETE` | `…/{id}/lots` · `…/lots/{lotId}` | `…manage` |
| `POST` | `…/{id}/publish` | `…manage` |
| `POST` / `DELETE` | `…/{id}/bids` · `…/bids/{bidId}` | `…manage` |
| `POST` | `…/{id}/open` | `…open` |
| `POST` | `…/{id}/lots/{lotId}/award` · `…/unsuccessful` | `…award` |
| `POST` | `…/{id}/cancel` | `…manage` |

## Ce que le module ne fait pas

Dit ici plutôt que découvert à l'usage :

- **aucun bon de commande généré à l'attribution** : la commande reste le geste du module 12 ;
- **aucune publication vers un portail fournisseur** : les plis sont saisis par l'acheteur d'après le
  papier ou le courriel reçu ;
- **aucune pièce jointe au pli** — la GED (module 27) ne connaît pas encore ce sujet ;
- **aucune notation multicritère** : le prix et le délai sont saisis, la pondération reste humaine.

## Tests

`tests/RaqmiSystem.Tests/TenderTests.cs` — les invariants du domaine, qui tiennent quel que soit
l'appelant : écran, route HTTP ou futur import.
