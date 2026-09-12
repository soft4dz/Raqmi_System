# Journal des anomalies (module 22.6)

Le registre de ce qui ne va pas, d'où que ça vienne.

## Ce qu'il ajoute aux checklists, qui enregistrent déjà des « non conforme »

Le module 22.4 tient des **grilles d'inspection** : il voit ce qu'il inspecte, quand il est joué.
Une anomalie signalée spontanément — un client qui se plaint du bruit, un serveur qui trouve une
porte coupe-feu bloquée — n'entre dans aucune grille et n'avait nulle part où aller.

Ce registre est cet endroit. Il porte en plus ce qu'une réponse de checklist ne porte pas : **un
responsable nommé, une correction datée, une vérification par quelqu'un d'autre.**

## Corriger et clôturer sont deux gestes

~~~
Déclarée ──Assign()──> Affectée ──Correct(compte rendu)──> Corrigée ──Close(constat)──> Clôturée
    │                      │                                    │
    └──────────────────────┴────── Dismiss(motif) ──────────────┴──> Sans suite
~~~

Celui qui répare déclare la correction ; **quelqu'un d'autre constate qu'elle tient** et ferme la
ligne. Les deux noms et les deux dates sont conservés séparément — c'est ce qu'un contrôleur
regarde.

On ne clôture pas une anomalie que personne n'a déclarée corrigée : ce serait la faire disparaître.
Le compte rendu est obligatoire aux deux étapes — « corrigé » sans dire **quoi** ne permet ni de
vérifier, ni de retrouver la cause si le défaut revient.

### Pourquoi le module ne bloque pas quand c'est la même personne

Dans un établissement de dix salariés, interdire à celui qui répare de constater serait
ingérable — et **un garde qu'on contourne en se prêtant un compte est pire que pas de garde**. La
séparation est donc portée par une **clé distincte** (`quality.anomaly.close`) et par la trace, pas
par un refus. Les colonnes « Corrigée par » et « Clôturée par » disent la vérité ; à l'exploitant
d'en tirer sa règle interne.

## Une anomalie ne se supprime jamais

« Sans suite » existe — doublon, fait non avéré, hors périmètre — **avec un motif obligatoire**.
Effacer la ligne effacerait le fait constaté, ce qu'un registre sert précisément à empêcher. Les
lignes fermées sortent de la file courante ; `includeClosed=true` les rend.

## Le numéro et le retard

`ANO-{année}-{0001}`, attribué par le serveur en transaction **Serializable**, unique pour tout le
groupe (index unique). Le comptage vaut séquence parce qu'une anomalie ne se supprime jamais —
c'est un invariant du domaine, pas une hypothèse.

`IsLate` se calcule **à la lecture** (`ouverte && DueOn < aujourd'hui`), jamais stocké. Une échéance
dépassée sur une anomalie fermée n'est plus un retard : elle est traitée.

## L'unité est obligatoire

Un fait se produit quelque part. Contrairement aux échéances de veille ou aux contrats, une
anomalie porte **toujours** une unité — et le périmètre du jeton filtre la file en conséquence.

`SourceReference` est en revanche du **texte libre** (« checklist CH-2026-014 », « réclamation
233 ») : rattacher en dur obligerait ce module à connaître tous ceux qui peuvent produire une
anomalie, et il n'y en a pas de liste fermée.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `quality.anomaly.read` | consulter la file et son avancement |
| `quality.anomaly.manage` | signaler, affecter, déclarer la correction |
| `quality.anomaly.close` | constater et clôturer, ou classer sans suite |

## Écran

Onglet 40. Une file de travail triée par **gravité puis ancienneté** — l'ordre dans lequel on
traite, pas l'ordre de saisie. Le traitement se fait sous la liste, sur la ligne sélectionnée ;
chaque bouton s'éteint quand l'état de la ligne le refuserait.

Le retard prime sur l'état dans la pastille : c'est ce qui appelle une action.

## Tests

`tests/RaqmiSystem.Tests/AnomalyTests.cs` — la boucle correction/clôture avec ses deux traces, le
refus de clôturer l'incorrigé, le classement sans suite avec motif obligatoire, le numéro unique et
le retard calculé.

## Reste à faire

1. Alerte à l'approche de l'échéance et relance du porteur (dépend du module 25.2).
2. Analyse des causes récurrentes : regrouper les anomalies par emplacement ou par famille.
3. Rattachement réel à une exécution de checklist (22.4) et à une réclamation client (18), le jour
   où ce dernier existera.
4. Photo jointe au signalement (dépend du module 27, GED).
