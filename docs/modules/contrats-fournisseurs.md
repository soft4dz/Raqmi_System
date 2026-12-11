# Contrats fournisseurs (module 20)

Les contrats passés avec les fournisseurs : blanchisserie, maintenance ascenseurs, denrées,
sécurité, télécoms.

## Périmètre : réduit à ce qui manquait vraiment

L'ordre 20 s'appelait « **Contrats & conventions** » et annonçait « contrats, allotements et
échéances ». Vérification faite, ses trois morceaux existaient déjà :

| Ce qui était annoncé | Où ça vit déjà |
|---|---|
| conventions clients | module 14.5 — `CustomerConvention`, validité et chevauchement |
| allotements | module 10.6 — `RoomAllotment` |
| échéances | module 23.6 — `ComplianceDeadline` |

Les redévelopper aurait fait **trois doublons**. Le contrat **fournisseur**, lui, n'existait nulle
part : c'est lui qui est livré, et l'entrée du catalogue a été renommée en conséquence.

## La reconduction tacite est la raison d'être du module

Un contrat qui se reconduit tout seul coûte une année de plus à chaque fois que personne n'a pensé
à le dénoncer dans le délai de préavis. C'est **la fuite d'argent la plus banale et la plus
silencieuse** d'un établissement.

~~~
NoticeDeadline = EndDate − NoticeDays        (nul hors reconduction tacite)
IsNoticeDue(aujourd'hui) = en cours ET tacite ET deadline ≤ aujourd'hui ≤ EndDate
~~~

Les deux sont **calculés à la lecture**. Une colonne « à dénoncer » serait fausse le lendemain de
son écriture.

Hors reconduction tacite, `NoticeDeadline` est **nul** : sans reconduction, laisser courir le terme
suffit, il n'y a rien à dénoncer. Le champ de préavis s'éteint alors dans le formulaire et l'aide
dit pourquoi.

### Un préavis plus long que le contrat est refusé

Il serait déjà échu à la signature et afficherait une alerte le jour même. C'est une saisie
fautive, pas un cas limite.

## Terminer n'est pas résilier

| Geste | Sens | Statut |
|---|---|---|
| **Arrivé à échéance** | le contrat est allé à son terme | `Termine` |
| **Résilier** | rupture avant le terme | `Resilie` |

Les deux exigent un motif — c'est ce qu'on relira avant de retravailler un jour avec ce
fournisseur — et les deux laissent la ligne lisible (`includeClosed=true`). Un fournisseur ne se
juge pas pareil dans les deux cas, et un booléen dans un corps de requête se remplit de travers :
ce sont deux **routes** distinctes.

Résilier vaut aussi pour un **brouillon** : un contrat signé puis abandonné avant sa mise en
vigueur se classe, il ne se supprime pas.

## Le référentiel fournisseur est lu, jamais écrit

Ce module s'appuie sur le module 12 (Achats) et n'y touche pas : il ne crée aucun fournisseur, n'en
modifie aucun, **n'émet aucun bon de commande**. La clé étrangère est en `RESTRICT` et non en
`CASCADE` — supprimer un fournisseur ne doit pas emporter silencieusement ses contrats.

## Ce qu'il ne fait pas

Ni facturation, ni rapprochement des factures reçues au contrat, ni suivi des engagements
consommés. **Le montant annuel est indicatif** et sert à trier, pas à comptabiliser.

Pas d'alerte non plus : l'écran **montre** le préavis à échéance, il ne le notifie pas — il n'existe
aucun canal de diffusion dans le produit (dépendance 25.2).

## Portée

`HotelUnitCode` est facultatif : la maintenance des ascenseurs se négocie souvent pour le groupe
entier. Un responsable restreint voit les contrats de ses unités **et** ceux du groupe, jamais ceux
d'une autre unité — même règle que les échéances de veille.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `legal.contract.read` | consulter les contrats, leurs échéances et leurs préavis |
| `legal.contract.manage` | créer, mettre en vigueur, terminer, résilier |

## Écran

Onglet 42. Liste triée par **terme le plus proche** — celui dont le préavis court. La colonne de
préavis dit **combien de jours restent**, pas une date à soustraire de tête, et bascule en « À
dénoncer » quand le délai est entamé. C'est le seul indicateur en encre d'alerte du module.

## Tests

`tests/RaqmiSystem.Tests/SupplierContractTests.cs` — le préavis qui ne court que sur un contrat en
vigueur à reconduction tacite, l'absence de date limite sans reconduction, terminer contre
résilier, et le préavis plus long que le contrat refusé à la saisie.

## Reste à faire

1. Alerte et relance à l'approche du préavis (dépend du module 25.2).
2. Rapprochement des factures reçues au contrat, et suivi de l'engagement consommé.
3. Pièce jointe du contrat signé (dépend du module 27, GED).
4. Reconduction effective : aujourd'hui un contrat tacite dépassé reste affiché tel quel, il ne
   crée pas automatiquement la période suivante.
