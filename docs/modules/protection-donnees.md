# Protection des données (module 23.2)

Le registre des traitements et celui des consentements.

## Ce module enregistre et rend compte — il n'exécute rien

Il **ne purge aucune donnée** à l'échéance de sa durée de conservation, et **n'empêche
techniquement aucun traitement** après un retrait de consentement. C'est écrit dans le bandeau de
l'écran et dans la description du catalogue, parce qu'un exploitant qui croirait ses purges
automatiques ne les ferait pas.

Ce qu'il donne : la fiche qu'on présente en contrôle, et la preuve datée de ce qui a été consenti.

## La durée de conservation fait tout le travail

Un registre qui ne dit pas combien de temps la donnée est gardée ne sert à rien. C'est la question
posée en contrôle, et la seule qui **oblige à décider quelque chose**.

`RetentionMonths` est donc obligatoire, jamais nul, et borné entre **1 et 600 mois**. Zéro n'est
pas « pas de limite » : c'est l'absence de décision, et le module la refuse.

## Le consentement n'est qu'une base légale sur quatre

| Base | Exemple hôtelier | Consentement à recueillir ? |
|---|---|---|
| `LegalObligation` | fiche de police, registre du personnel | **non** |
| `Contract` | réservation, facturation | **non** |
| `LegitimateInterest` | vidéosurveillance des accès | **non** |
| `Consent` | newsletter, photos, programme de fidélité | oui |

**C'est le refus central du module.** Enregistrer un consentement sur un traitement fondé sur une
obligation légale laisserait croire au client qu'un retrait ferait cesser un traitement que la loi
impose. Le module le dit — le message nomme la base légale réelle et explique qu'un retrait ne
ferait pas cesser le traitement — et ne l'enregistre pas.

L'écran ne propose d'ailleurs que les traitements **en cours et fondés sur le consentement** ; le
serveur refuse de toute façon, mais ne pas offrir le geste évite d'avoir à expliquer le refus.

## Un retrait date, il n'efface pas

`WithdrawnOn` est renseigné, la ligne reste. Supprimer la ligne rendrait l'établissement incapable
de prouver qu'il avait le droit de traiter la donnée **avant** le retrait — exactement la période
sur laquelle on lui demandera des comptes.

Trois gardes :

- Un retrait **antérieur** au recueil est une date impossible : refusé.
- Un retrait ne se rejoue pas — sa date fait autorité et serait réécrite.
- Deux consentements **en cours** pour la même personne et le même traitement n'ont pas de sens :
  le second serait un doublon, pas un renouvellement. Un index unique filtré le refuse. Après
  retrait, un nouveau consentement peut être enregistré.

Le traitement compte ses consentements **en vigueur** et **retirés** séparément.

## Clore un traitement

Un traitement clos n'accueille plus de consentement, mais reste lisible (`includeInactive=true`) :
sa fiche est la preuve de ce qui a été fait tant qu'il était exercé.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `legal.privacy.read` | consultation des deux registres |
| `legal.privacy.manage` | inscrire un traitement, le clore, recueillir et retirer un consentement |

Le registre se **consulte** largement — c'est ce qu'on présente en contrôle — et ne se tient qu'à
quelques mains.

## Écran

Onglet 39, deux volets : *Registre des traitements* et *Consentements*. Le choix de la base légale
annonce immédiatement sa conséquence : « ce traitement apparaîtra dans l'onglet Consentements » ou
« aucun accord n'est à recueillir ». Le dire au moment du choix évite de créer un traitement dont
on cherchera ensuite en vain les consentements.

## Tests

`tests/RaqmiSystem.Tests/DataProtectionTests.cs` — le refus explicite du consentement sur une base
légale, la durée de conservation obligatoire et bornée, le retrait qui date sans effacer, le
doublon refusé et le traitement clos qui reste lisible.

## Reste à faire

1. Purge assistée à l'échéance de conservation : proposer, pas exécuter — la suppression réelle
   touche des données de tous les autres modules.
2. Registre des violations de données et des demandes d'accès (droits des personnes).
3. Rattachement d'un traitement aux tables qu'il concerne réellement, aujourd'hui décrites en
   texte libre.
