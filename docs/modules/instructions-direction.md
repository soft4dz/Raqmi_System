# Décisions & instructions de direction (module 22.8)

La note qu'un dirigeant adresse à ses équipes, et la preuve de qui l'a lue.

## Une instruction diffusée est du même ordre qu'une facture émise

C'est la règle qui porte tout le module :

~~~
Brouillon --révisable librement--> Brouillon
    |
    | Issue()   <-- le texte se fige ICI
    v
Diffusée --Acknowledge(), une fois par personne--> Diffusée
    |
    | Close(compte rendu)
    v
Clôturée
~~~

**Après diffusion, le texte ne se réécrit plus.** Si l'on pouvait le modifier, les accusés de
réception porteraient sur un texte qui n'existe plus : ils ne prouveraient rien. L'écran reflète
la règle plutôt que de la contourner — le bouton « Enregistrer les modifications » s'éteint dès la
diffusion, mais le texte reste **affiché**, en lecture : le cacher obligerait à le relire dans une
colonne de grille.

## On n'accuse réception qu'une fois

L'unicité est garantie **deux fois** : par le domaine (`Acknowledge` refuse un acteur déjà
présent) et par un index unique en base. La seconde n'est pas redondante — deux clics rapides sur
le même bouton partent en parallèle et lisent tous deux « pas encore accusé ». Sans l'index, le
compteur de lecteurs gonflerait sans qu'un lecteur de plus ait lu.

On n'accuse pas réception d'un **brouillon** : personne n'est censé l'avoir lu. Ni d'une
instruction **close** : elle n'attend plus rien.

## Annuler ne concerne que le brouillon

Une instruction diffusée **ne s'annule pas** : des gens l'ont lue et appliquée. Elle se **clôture**
avec un compte rendu, obligatoire — clôturer sans dire ce qui a été décidé reviendrait à la faire
disparaître.

Un brouillon jamais parti s'annule, avec un motif. Les deux sortent de la liste courante sans être
effacés (`includeClosed=true` les rend).

## Deux clés, et c'est voulu

| Clé | Ce qu'elle ouvre |
|---|---|
| `quality.instruction.read` | lire les instructions |
| `quality.instruction.manage` | rédiger, réviser, diffuser, clôturer, annuler |
| `quality.instruction.acknowledge` | **accuser réception** |

Rédiger et accuser réception sont deux clés distinctes parce que ce sont deux populations : tout
le personnel doit pouvoir accuser réception d'une note qu'il ne pourra jamais écrire.

## Portée

`HotelUnitCode` est facultatif : une instruction vaut soit pour une unité, soit pour le groupe
entier. `IsLate` se calcule à la lecture (`Issued && DueOn < today`), jamais stocké.

L'accusé de réception est nominatif : il porte le **nom du compte**, pas un identifiant technique,
parce qu'il sera relu par un humain longtemps après.

## Écran

Onglet 37, deux volets : *Instructions* et *Accusés de réception*. Le formulaire suit la
sélection ; un brouillon s'y charge pour révision, une instruction diffusée s'y affiche en
lecture, et le bandeau du formulaire dit laquelle des deux situations on est en train de regarder.

## Tests

`tests/RaqmiSystem.Tests/DirectiveTests.cs` — le texte figé à la diffusion (et vérifié inchangé
après refus), l'accusé unique et jamais sur un brouillon, l'annulation réservée au brouillon et la
clôture avec compte rendu obligatoire.

## Reste à faire

1. Relance des destinataires n'ayant pas accusé réception (dépend du module 25.2).
2. Ciblage par rôle ou par service plutôt que par unité seule.
3. Pièce jointe à l'instruction (dépend du module 27, GED).
