# Pipeline de prospection (module 20.2)

Les affaires **avant** qu'elles ne deviennent des clients.

## Ce que le CRM ne couvrait pas

Le module 10.4 tient les clients **acquis** : segments, fidélité, campagnes, satisfaction, NPS.
Aucune de ses entités — `GuestProfile`, `CustomerSegment`, `Campaign`, `LoyaltyTransaction`,
`SatisfactionEntry` — ne représente une affaire en cours, une proposition envoyée, une négociation.

C'est le chaînon **amont**, et il manquait entièrement. L'entrée du catalogue, qui s'appelait
« Commercial & partenariats » et annonçait large, a été renommée à ce qui est livré.

## Perdu exige un motif

C'est la seule chose qui rend un entonnoir utile. Un pipeline qui n'enregistre que les affaires
gagnées dit **ce qu'on a fait** ; celui qui enregistre pourquoi on a perdu dit **ce qu'il faut
changer** — le prix, le délai, la concurrence et l'absence de réponse ne se corrigent pas au même
endroit.

## Gagné et perdu sont terminaux

Rouvrir une affaire close falsifierait le taux de conversion de la période où elle a été comptée.
**Une affaire qui repart est une nouvelle affaire**, et c'est aussi la vérité commerciale.

Les deux ont leurs **propres routes** (`/win`, `/loss`), distinctes du changement d'étape. Passer
« Perdu » par la route d'étape aurait permis de clore une affaire d'un clic sans dire pourquoi ;
l'écran ne les propose donc pas dans la liste déroulante, et le serveur les y refuse.

## Reculer dans l'entonnoir est permis

~~~
Nouveau → Qualifié → Proposition → Négociation ─┬─> Gagné   (terminal)
             ↑___________________________________│
                    (retour permis)             └─> Perdu + motif (terminal)
~~~

Une négociation qui retombe en proposition est un fait commercial courant. L'interdire pousserait à
fermer l'affaire pour en rouvrir une autre — ce qui fausserait tout.

`StageChangedAt` est daté à chaque mouvement : la colonne « Depuis » donne l'âge de l'affaire dans
son étape.

## Une affaire sans relance est signalée

`IsStale(today)` = ouverte **et** (aucune relance prévue **ou** date dépassée).

Une affaire neuve est donc dormante dès la première lecture, et c'est voulu : **une affaire que
personne ne relance meurt sans qu'on le voie.** C'est le seul vrai défaut d'un pipeline, et le seul
indicateur en encre d'alerte du module.

Gagner ou perdre efface la relance : une affaire close n'attend plus rien.

## Le client est un code, pas une clé étrangère

`CustomerCode` est du texte indexé, sans contrainte. Une affaire naît souvent **avant** la fiche
client, et exiger le client d'abord obligerait à créer des fiches pour des prospects qui ne
signeront jamais.

## Ce qu'il ne fait pas

**Gagner ne crée rien ailleurs.** Aucune fiche client, aucune réservation, aucun allotement : la
suite se fait à la main dans les modules 10.4, 10 et 10.6. Automatiser la création depuis ici ferait
écrire ce module dans trois autres — exactement le couplage que ce lot évite.

Pas de prévision pondérée par étape, pas de relance automatique (dépendance 25.2), pas d'historique
des étapes traversées : seule la date du **dernier** changement est conservée.

## Portée

`HotelUnitCode` est facultatif : un séminaire réparti sur deux hôtels ne porte pas d'unité. Un
responsable restreint voit ses unités et le groupe.

Référence `OPP-{année}-{0001}`, attribuée en transaction Serializable, unique pour tout le groupe.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `commercial.opportunity.read` | consulter les affaires et l'entonnoir |
| `commercial.opportunity.manage` | ouvrir, faire avancer, gagner, perdre |

## Écran

Onglet 43. Les étapes qui **engagent** sont peintes — proposition envoyée, négociation en cours —
les autres restent neutres : si toutes le sont, aucune ne ressort. La colonne de relance porte un
point vert ou rouge selon que l'affaire est suivie ou dormante.

Le montant du bandeau ne compte que les affaires **ouvertes** : additionner une affaire perdue
gonflerait un carnet de commandes qui n'existe pas.

## Tests

`tests/RaqmiSystem.Tests/OpportunityTests.cs` — le motif obligatoire à la perte, les deux états
terminaux non réouvrables, le refus de clore par un simple changement d'étape, le retour en arrière
autorisé, et la détection des affaires dormantes.

## Reste à faire

1. Relance automatique du responsable à la date prévue (dépend du module 25.2).
2. Prévision pondérée : un taux de conversion par étape appliqué au montant estimé.
3. Historique des étapes traversées, pour mesurer où les affaires se bloquent.
4. Passerelle assistée vers la fiche client et l'allotement à la signature — proposée, jamais
   automatique.
