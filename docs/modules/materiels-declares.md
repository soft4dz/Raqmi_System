# Matériels déclarés — module 13.5

> Onglet 53 · permissions `integration.device.read` / `.manage`

## Ce module ne pilote rien

C'est la première chose à savoir, et elle est écrite **en tête de l'écran** plutôt qu'en note de bas
de page. Il n'ouvre aucune porte, ne compose aucun numéro, n'imprime rien et n'encode aucune carte.
Chacun de ces gestes suppose le protocole propriétaire d'un constructeur donné, sous licence, et le
produit n'en détient aucun.

Le catalogue annonçait « Intégrations matérielles — serrures, PBX, TPE CIB et imprimantes ». Cette
formule laisse spontanément croire le contraire, et **un exploitant qui le croit ne commande pas le
logiciel de serrure dont il a besoin**. L'entrée est donc renommée « Matériels déclarés », et sa
description dit ce qui est livré.

## Ce qu'il fait, et qui manquait

| | |
|---|---|
| **Registre** | ce qui est installé : où, quelle marque, quelle adresse, dans quelle unité |
| **Joignabilité** | un essai réel vers les matériels réseau |
| **Main courante** | la trace datée de ces essais et des observations |

Un exploitant qui doit dire à un installateur « **la serrure du 204 ne répond plus depuis mardi
14 h** » a enfin de quoi le dire.

## L'essai est une vraie connexion TCP

Pas un ping : un hôte allumé dont le service est mort répond au ping. Ce qui intéresse l'exploitant,
c'est « est-ce que ça accepte une connexion » — et c'est exactement ce qu'on teste, avec un délai de
**3 secondes**. Au-delà, on ne saurait pas dire si le matériel est lent ou absent, et l'exploitant
attend devant son écran.

**Un port série ou USB est branché sur le poste, pas sur le serveur.** Celui-ci n'a aucun moyen de
l'atteindre : l'essai est **refusé plutôt que simulé**. Un « joignable » inventé sur un `COM3` qu'on
n'a pas ouvert serait pire que pas d'essai du tout.

Une adresse réseau doit s'écrire `hôte:port`, port entre 1 et 65535 — le domaine la refuse sinon.
Sans cette garde, `192.168.1.40` serait accepté et l'essai échouerait plus tard avec un message que
personne ne saurait relier à la saisie.

## La main courante s'ajoute, elle ne se modifie jamais

C'est ce qui en fait une main courante et non un champ de commentaire : « depuis mardi 14 h » ne vaut
que si personne n'a pu réécrire mardi. **Aucune méthode de mutation n'existe sur `DeviceEvent`**, et
un test le vérifie par réflexion.

L'écran en affiche les **100 dernières lignes** : un matériel éprouvé chaque matin pendant deux ans
en porte 700, et personne n'en lit la fin. Le journal d'audit garde tout.

## Un matériel se retire, il ne se supprime pas

Sa main courante reste lisible — et c'est souvent elle qu'on relit : « depuis quand cette serrure
posait-elle problème ? » se demande justement **après** l'avoir remplacée. Le retrait porte toujours
sa date et son motif, garanti par une contrainte `CHECK`.

La remise en service repart d'une ardoise propre : un « joignable » d'avant le remplacement parlerait
d'un autre appareil.

## Deux clés seulement

Là où les appels d'offres en demandent quatre. Il n'y a ici **aucun geste engageant** à séparer d'une
simple saisie : déclarer un matériel n'engage pas d'argent et ne décide de rien.

| Méthode | Route | Clé |
|---|---|---|
| `GET` | `/api/v1/devices` · `/{id}` | `…device.read` |
| `POST` / `PUT` | `/api/v1/devices` · `/{id}` | `…device.manage` |
| `POST` | `…/{id}/probe` · `/observations` · `/retire` · `/restore` | `…device.manage` |

Le code d'un matériel est unique **par unité**, pas globalement : « IMP-CUISINE » a du sens dans
chaque hôtel du groupe, et exiger « IMP-CUISINE-HTL02 » obligerait chaque établissement à connaître
les autres pour nommer ses propres imprimantes.

## Ce que le module ne fait pas

- **tout pilotage** — c'est dit plus haut, et c'est la limite structurante ;
- **aucune découverte automatique** des équipements sur le réseau ;
- **aucune supervision périodique** : les essais sont déclenchés par quelqu'un. Le produit ne contient
  aucun `IHostedService`, et en inventer un pour ce seul module serait un précédent ;
- **aucune alerte** sur matériel injoignable dans la boîte du module 25.2.

## Tests

`tests/RaqmiSystem.Tests/DeviceTests.cs` — forme des adresses, cycle de retrait puis remise en
service, et l'immuabilité de la main courante vérifiée par réflexion.
