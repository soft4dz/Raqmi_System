# Qualité & réclamations clients (module 18)

Les réclamations, les deux délais, et l'analyse des causes.

## Deux horloges, et c'est le sujet du module

Un client à qui on répond en vingt minutes et qu'on dépanne en trois jours n'a pas vécu la même
chose qu'un client laissé sans nouvelles pendant trois jours puis dépanné. **Ne mesurer que la
résolution masque exactement le pire des deux.**

| Date | Ce qu'elle dit |
|---|---|
| `FirstRespondedAt` | quelqu'un a **parlé au client** |
| `ResolvedAt` | le problème est **réglé** |

Elles sont indépendantes, et l'écran ouvre sur la première : « sans réponse » est le seul état où
un client est en train de se dire qu'on l'ignore. C'est aussi le seul chiffre du bandeau qui passe
en rouge — peindre aussi « en cours » banaliserait celui-là.

**La première réponse ne se réécrit pas.** C'est une date de performance ; la corriger après coup
reviendrait à effacer un délai réel. Le serveur refuse, et le bouton s'éteint.

En revanche, **traiter vaut première réponse** quand personne n'en avait noté : on a bien parlé au
client pour lui dire que c'était réglé. Sans cette règle, un délai de réponse courrait éternellement
sur une réclamation traitée.

## Une réclamation se ferme avec une cause, pas seulement une réponse

C'est ce qui sépare ce module d'une boîte de réception. **Sans cause, on traite cent fois le même
incident sans jamais voir qu'il est le même.** La cause est donc obligatoire pour déclarer une
réclamation traitée — même exigence que le motif d'une affaire perdue (20.2), et pour la même
raison.

### La cause n'est pas le sujet

~~~
Sujet (ComplaintCategory)  → ce dont le client se plaint     → « Bruit »
Cause (ComplaintRootCause) → ce qu'il faut changer            → « Procédure absente »
~~~

Deux listes distinctes, parce qu'une seule ne répondrait qu'à la première question. L'onglet
« Analyse des causes » les rend côte à côte, et c'est délibéré : **la colonne de gauche dit quoi
corriger, celle de droite dit ce que les clients ressentent.**

Le sujet est connu dès la réception ; la cause ne l'est qu'au traitement. Une réclamation non
traitée figure donc dans la répartition par sujet et **pas** dans celle par cause. Elle n'est pas
rangée sous « Autre » : cela mélangerait « on ne sait pas encore » et « on sait, c'est autre
chose ».

## L'analyse ne ment pas par omission

Les moyennes ne portent que sur **ce qui a réellement été fait** : une réclamation encore sans
réponse n'entre pas dans le délai moyen de première réponse — on ne connaît pas encore son délai.

C'est précisément pour cela que « sans réponse » est rendu **à côté** des moyennes et non ailleurs.
« 2 h de délai moyen » à côté de « 5 sans réponse » se lit correctement ; seul, le premier chiffre
mentirait.

Quand rien n'a été mesuré, le délai vaut **« — »** et non « 0 h » : aucune réponse mesurée n'est
pas une réponse immédiate.

**La période porte sur la date de réception**, pas de traitement : une réclamation appartient au
mois où le client s'est plaint. Compter sur la résolution ferait disparaître de périodes entières
les réclamations restées ouvertes — exactement celles qu'il faut voir.

## Le geste commercial est enregistré, pas facturé

Savoir ce que les réclamations coûtent est précisément ce qu'un module qualité doit dire, et le
total par cause est le chiffre qui fait arbitrer une réparation. Mais **poser la remise sur la note
serait un autre geste**, avec d'autres droits : il se fait en facturation, et il n'est pas livré
ici.

## Il alimente le journal des anomalies, il ne le remplace pas

| Registre | Ce qu'il enregistre |
|---|---|
| **22.6 Anomalies** | un **fait** : ce qui ne va pas |
| **18 Réclamations** | ce qu'un **client** en a subi, et pourquoi c'est arrivé |

« Ouvrir une anomalie » crée la ligne **dans le registre 22.6**, par son service — jamais en
écrivant la table directement : ce chemin porte la numérotation sérialisée et le journal d'audit du
registre. Le dupliquer donnerait deux façons d'inscrire une anomalie, dont une sans numéro fiable.

L'anomalie reprend la description **telle quelle** — les mots du client — et porte le numéro de la
réclamation d'où elle vient : en lisant le registre des anomalies seul, on sait qu'un client attend
derrière. **Une seule par réclamation** : la seconde signifierait que le lien n'est pas fiable.

Le geste exige **les deux clés**, `quality.complaint.manage` et `quality.anomaly.manage`. Ne
demander que la première ouvrirait un chemin pour inscrire une anomalie sans jamais avoir reçu le
droit d'en inscrire une.

## Une réclamation ne se supprime pas

| Geste | Effet |
|---|---|
| **Traiter** | déclare ce qui a été fait, **avec la cause** |
| **Clôturer** | quelqu'un d'autre constate que la réponse a tenu |
| **Sans suite** | doublon, fait non avéré, hors périmètre — **motif obligatoire** |

Clôturer relève d'une clé distincte de traiter : le geste qui ferme la boucle n'est pas celui qui la
parcourt. Le module **ne bloque pas** le cas où c'est la même personne — ingérable à dix salariés,
et un garde qu'on contourne en se prêtant un compte est pire que pas de garde. Il le rend visible :
deux noms, deux dates, deux clés.

## Le séjour se désigne par son numéro

Pas par un identifiant technique. C'est ce qu'un réceptionniste a sous les yeux ; exiger un `Guid`
l'obligerait à passer par un sélecteur, donc par une route du registre des voyageurs (23) qu'il n'a
pas forcément le droit de lire.

Le numéro est cherché **dans l'unité de la réclamation** — les numéros se répètent d'un hôtel à
l'autre — puis l'identifiant et le code client sont **relus dans le dossier**, jamais recopiés de la
requête : une réclamation qui affiche un numéro inexistant enverrait la réception chercher un
dossier qui n'est pas là.

## Limites dites

1. **Aucune notification.** Ni au client, ni au collaborateur affecté. Il n'existe aucun canal de
   diffusion dans le produit (dépendance module 25.2) : l'affectation se dit de vive voix, et
   « sans réponse » au bandeau est ce qui tient lieu de rappel.
2. **Aucun engagement de délai.** Pas de seuil « à répondre sous 4 h » ni d'alerte de dépassement :
   le module **mesure** les délais, il n'en promet aucun. Poser un seuil sans canal pour le
   signaler ne ferait qu'afficher un retard que personne ne voit.
3. **L'analyse porte sur tout le périmètre du jeton, sans filtre par unité.** Pour un groupe, les
   chiffres agrègent les hôtels. La liste des réclamations a la même propriété, comme le journal
   des anomalies.
4. **Le geste commercial n'atteint jamais la note.** Il est enregistré et totalisé ; la remise se
   pose en facturation, à la main.
5. **Pas de questionnaire de satisfaction ni de NPS.** `QuestionnaireSejour` n'est qu'un canal
   d'arrivée : le NPS vit en 10.4 (CRM), et le rapprocher des réclamations n'est pas fait.
6. **Pas de pièce jointe.** Ni photo, ni courriel d'origine (dépendance module 27, GED).

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `quality.complaint.read` | consulter les réclamations, les délais, l'analyse |
| `quality.complaint.manage` | enregistrer, affecter, répondre, traiter |
| `quality.complaint.close` | **constater que la réponse a tenu**, ou classer sans suite |

## Écran

Onglet 46, deux onglets internes. « Réclamations » répond à *qui attend* — la file est triée par
attente de première réponse, puis par ancienneté : l'ordre dans lequel on rappelle des clients.
« Analyse des causes » répond à *qu'est-ce qu'il faut changer*.

La liste de cause **n'a pas de valeur par défaut**. Présélectionner « Erreur humaine » ferait
enregistrer cette cause chaque fois que personne ne touche à la liste, et l'analyse entière
reposerait sur un réflexe d'interface.

## Tests

`tests/RaqmiSystem.Tests/CustomerComplaintTests.cs` — les deux horloges avancent séparément et la
première réponse survit à la résolution ; la cause est exigée et la première réponse ne se réécrit
pas ; l'analyse compte à part le client sans réponse et l'exclut du délai moyen ; une réclamation
ouvre une anomalie réelle dans le registre 22.6, une seule, portant son numéro.

L'analyse est vérifiée **en écart** et non en absolu : le jeton de test est celui d'un
administrateur, dont le périmètre est le groupe entier.

## Reste à faire

1. **Notifier** le collaborateur affecté et accuser réception au client (dépend du module 25.2).
2. Engagements de délai par catégorie, et alerte au dépassement — une fois le canal disponible.
3. Filtre par unité sur la liste et sur l'analyse, pour un groupe multi-hôtels.
4. Rapprochement avec le NPS et les questionnaires de séjour (module 10.4).
5. Pièces jointes : photo, courriel d'origine (dépend du module 27).
6. Poser le geste commercial sur la note en un geste, depuis la réclamation.
