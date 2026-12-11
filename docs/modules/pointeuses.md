# Pointeuses & badgeuses (module 21.2)

Import des passages relevés par les badgeuses, et rapprochement avec les collaborateurs.

## Ce module n'alimente pas la paie

Il **constitue et fiabilise la matière** des heures : des passages horodatés, rattachés à un
matricule. Le report vers les temps et absences du module RH (21) est un lot distinct et n'existe
pas.

Le prétendre ferait croire à un exploitant que ses heures sont payées à partir de ces pointages.
C'est écrit dans le bandeau de l'écran et dans la description du catalogue.

Le module **ne parle pas non plus aux boîtiers** : aucune badgeuse n'est interrogée directement.
L'exploitant exporte son fichier depuis le logiciel du constructeur et le dépose ici.

## L'idempotence est la raison d'être du module

Un fichier de badgeuse se réimporte sans cesse — réseau coupé, opérateur qui recommence, boîtier
qui renvoie la journée entière. Le triplet

~~~
(badgeuse, numéro de badge, instant)  ->  UN passage et un seul
~~~

identifie donc un passage, et l'unicité est garantie par un index en base. **Sans elle, chaque
réimport doublerait les heures du mois, et la paie avec.**

Les doublons sont détectés **avant** l'écriture, pas rattrapés sur violation d'index : sinon
l'import entier échouerait sur la première ligne déjà connue au lieu de n'écarter qu'elle. Un
doublon répété *à l'intérieur* d'un même fichier est écarté de la même façon — certains boîtiers
renvoient deux fois la même ligne dans un seul export. L'index reste la garantie ultime contre
deux imports simultanés.

Le compte rendu d'import distingue les quatre nombres : lues, rattachées, rejetées, **doublons
écartés sans effet**.

## La journée d'un passage est celle d'Alger

Chaque passage porte sa journée (`BusinessDate`), qui sert au relevé du jour et au rapprochement.
Elle est calculée à l'heure d'Alger (`BusinessClock.DateOf`), pas en UTC : un passage à 0 h 30
appartient au jour qui commence, pas à la veille. Prise en UTC, l'arrivée de l'équipe de nuit
disparaissait du relevé de sa journée. Le domaine ne connaît pas le fuseau d'exploitation : la
journée lui est fournie par le service d'import, et il refuse une journée à plus d'un jour de la
date UTC de l'instant.

Les passages importés avant cette correction (8 décembre 2026) gardent leur journée UTC ; seuls
ceux enregistrés entre minuit et 1 h, heure d'Alger, sont concernés.

## Un pointage non rattaché n'est jamais jeté

| Motif | Ce qu'il signifie | Où on le corrige |
|---|---|---|
| `UnknownBadge` | badge absent du référentiel RH | créer le collaborateur / son badge |
| `InactiveEmployee` | badge connu, collaborateur suspendu ou sorti | dossier RH |
| `OtherUnit` | badge d'une autre unité que la badgeuse | affectation |
| `Duplicate` | déjà connu | rien à faire |

Supprimer ces lignes effacerait une **présence réelle** parce que le référentiel RH avait du
retard. Elles sont conservées avec leur motif, et le geste qui les répare est explicite :
**rejouer le rapprochement** de la journée (`POST /records/{date}/reconcile`) après avoir créé le
badge manquant. Les lignes déjà rattachées ne sont pas retouchées ; le rapprochement ne contourne
pas le référentiel RH, il le relit — un collaborateur toujours suspendu reste rejeté.

Le rapprochement se fait sur `Employee.BadgeId`, qui existait déjà dans le domaine RH : ce module
lit le référentiel, il n'y ajoute rien et ne le modifie pas.

## Format de fichier

Une ligne par passage, trois colonnes, séparateur `;` ou tabulation, ligne d'en-tête tolérée :

~~~
badge ; date et heure ; sens
B-1001 ; 12/03/2026 08:02 ; E
B-1001 ; 12/03/2026 17:05 ; S
~~~

Le sens accepte `E`/`S`, `Entrée`/`Sortie`, `In`/`Out`, sans distinction de casse. **`0` et `1` ne
sont volontairement pas acceptés** : les constructeurs ne s'accordent pas sur leur sens, et une
entrée lue comme une sortie inverse une journée de travail entière sans que rien ne le signale. Un
fichier codé en 0/1 doit être converti avant dépôt.

La lecture est **tolérante sur la forme et stricte sur le fond** : une ligne dont l'instant ou le
sens ne se lit pas est refusée et **nommée par son numéro**, jamais devinée. Le fichier est lu en
entier avant tout envoi — un import à moitié appliqué laisserait une journée tronquée que personne
ne verrait.

Un lot porte au maximum 20 000 pointages.

## Badgeuse muette

`IsSilent` signale une badgeuse sans import récent : elle est peut-être débranchée. C'est calculé,
jamais stocké, et affiché en colonne — sinon personne ne remarque l'absence de données, seulement
leur présence.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `integration.clocking.read` | consultation des badgeuses, imports et pointages |
| `integration.clocking.manage` | déclarer une badgeuse, importer, rejouer un rapprochement |

## Écran

Onglet 38, trois volets : *Badgeuses*, *Imports*, *Pointages*. L'import se fait par sélection de
fichier ; le compte rendu s'affiche en clair sous le formulaire.

## Tests

`tests/RaqmiSystem.Tests/TimeClockTests.cs` — le même fichier réimporté n'ajoute aucun passage,
les doublons internes sont écartés, les deux motifs de rejet sont distingués et conservés, et le
rapprochement rejoué récupère la présence réelle sans contourner le référentiel RH.

## Reste à faire

1. **Report vers les temps et absences** du module RH : c'est le lot qui donnera sa valeur à
   celui-ci.
2. Appariement entrée/sortie et calcul des durées de présence.
3. Lecture directe des formats constructeurs courants (ZKTeco, Anviz) sans conversion préalable.
4. Recette avec un boîtier réel : ce module n'a jamais vu de badgeuse physique.
