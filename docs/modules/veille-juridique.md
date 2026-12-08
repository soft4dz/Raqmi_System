# Veille juridique & réglementaire (module 23.6)

Le registre des textes que l'établissement suit, la décision prise sur chacun, et les échéances
qu'ils créent.

## Ce module ne va chercher aucun texte

Il n'y a **ni abonnement au Journal officiel, ni collecte automatique, ni alerte**. Quelqu'un
enregistre le texte, quelqu'un le qualifie, quelqu'un porte l'échéance.

C'est écrit dans le bandeau de l'écran et dans la description du catalogue — le mot « registre » y
a remplacé la promesse implicite du mot « veille ». Un exploitant qui croirait sa veille assurée
par le logiciel serait **moins bien couvert avec lui que sans** : c'est le seul vrai risque du
module, et il est de communication, pas de code.

## Qualifier, c'est trancher — et motiver

~~~
À qualifier  --Assess(impact, motif)-->  Applicable
                                     \-> Non applicable
~~~

Deux règles portent la qualification :

- **« À qualifier » n'est pas une qualification.** C'est l'absence de décision, et le module
  refuse de l'enregistrer comme un choix.
- **Le motif est obligatoire, y compris — et surtout — pour un « non applicable ».** C'est la
  seule trace qui permettra, dans deux ans, de savoir pourquoi l'établissement a décidé que ce
  texte ne le concernait pas. C'est exactement la question qu'un contrôleur pose.

Un texte **non qualifié ne s'archive pas** : le faire disparaître du registre reviendrait à
effacer une décision qui n'a jamais été prise. L'archivage retire de la liste courante ; il
n'efface rien (`includeArchived=true` les rend).

## Une échéance a toujours un porteur

`ComplianceDeadline.Owner` est obligatoire. Une échéance sans porteur est une échéance que
personne ne tient — c'est le défaut le plus courant des registres de conformité, et il se corrige
à la saisie, pas en réunion.

`HotelUnitCode` est en revanche facultatif : une échéance vaut soit pour une unité, soit pour le
groupe entier.

## « En retard » se calcule, ne se stocke pas

`IsLate(today) = Status == Open && DueOn < today`, évalué **à la lecture**. Une colonne « en
retard » serait fausse dès le lendemain de son écriture, et il faudrait un travail de nuit pour la
tenir à jour.

## Faite et écartée ferment toutes deux, et se comptent à part

| Statut | Sens |
|---|---|
| `Done` | l'échéance a été tenue |
| `Waived` | l'échéance est fermée **sans avoir été faite** |

Les deux exigent un compte rendu : fermer une échéance sans dire comment reviendrait à la faire
disparaître. Les deux sont distinguées parce qu'un contrôleur doit pouvoir compter les échéances
**écartées** séparément — c'est là que se lisent les angles morts d'un établissement.

Une échéance soldée ne se solde pas deux fois. `Reopen(motif)` existe au domaine pour le cas d'une
fermeture erronée ; il n'est pas exposé par l'API de ce lot.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `legal.watch.read` | consultation des textes et des échéances |
| `legal.watch.manage` | enregistrer, qualifier, archiver ; créer et solder une échéance |

La veille se **consulte** largement — direction, exploitation, RH sont tous concernés — et ne se
tient qu'à quelques mains.

## Écran

Onglet 36, deux volets : *Textes suivis* et *Échéances de conformité*. Une échéance ne peut
s'accrocher qu'à un texte non archivé.

## Tests

`tests/RaqmiSystem.Tests/RegulatoryWatchTests.cs` — le motif obligatoire (y compris pour écarter),
le refus d'archiver l'inqualifié, le porteur obligatoire, le retard calculé, et « faite » contre
« écartée ».

## Reste à faire

1. Rappel avant échéance (dépend du module 25.2, Alertes & notifications).
2. Pièce jointe au texte (dépend du module 27, GED).
3. Rattachement d'une échéance à une checklist de contrôle (module 22.4) pour prouver l'exécution.
