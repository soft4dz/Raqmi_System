# Conformité hôtelière (module 23)

Le registre des voyageurs, la taxe de séjour et la fréquentation.

## C'est le premier module qui écrit sur la note d'un client

Les neuf modules des lots précédents étaient des registres autonomes. Celui-ci **pose une ligne sur
le folio** — de l'argent que le client paiera — et c'est ce qui gouverne toutes ses gardes.

Le passage se fait par `ILodgingService.PostModuleFolioChargeAsync`, **jamais** en écrivant
`FolioCharge` directement. Ce chemin porte la clé d'idempotence décidée par le serveur, refuse un
folio fermé, et tient l'index unique qui empêche la double pose. Le court-circuiter pour aller plus
vite serait ouvrir une seconde porte sur la note d'un client.

Seule exception, et elle est **dans** le service d'hébergement : la liquidation d'office au départ
(`LodgingService.TouristTax.cs`) pose la ligne dans la transaction de préparation du départ, avec
la **même** clé `SourceReference` — l'index unique du folio la protège de la même façon.

La nature `ChargeKind.Tax` **existait déjà** dans le folio, et son commentaire nommait littéralement
la taxe de séjour : « une taxe posée séparément de la prestation qu'elle accompagne […] elle ne se
remise pas et part souvent sur un compte comptable différent ». Le folio avait été conçu pour ça.

## Une seule liquidation par séjour

~~~
TouristTaxAssessment : index unique sur ReservationId
Ligne de folio       : SourceReference = "TAXE-SEJOUR:{numéro de séjour}"
~~~

Rejouer — réseau coupé, double clic, reprise après incident — rend la liquidation existante au lieu
d'en créer une seconde. **Faire payer deux fois la taxe à un client est la faute la moins
pardonnable du module**, et c'est celle qui ne se voit pas le jour même.

Lecture et écriture se font dans une transaction **Serializable** ; l'index unique ferme la course
entre deux postes.

## La taxe se pose d'office au départ

Préparer le départ (`PrepareCheckOutAsync`, étape 1 du check-out) **liquide la taxe si personne ne
l'a fait**. La liquidation d'office passe par le même calcul et la même clé `TAXE-SEJOUR:{numéro}`
que le geste manuel (`TouristTaxLiquidation`, partagé par les deux services) : si la réception a
déjà liquidé, le départ ne repose rien, et un geste manuel après le départ rend la liquidation
d'office (`IsAutomatic = true`). Elle est écrite dans la transaction Serializable de la préparation
du départ, au journal du séjour et à l'audit — c'est donc **avant** le contrôle du solde nul que la
taxe arrive sur la note.

Sans barème applicable ou sans folio ouvert, rien n'est posé : le départ n'est jamais bloqué par la
taxe, et le séjour reste « non taxé » à l'écran.

## Le barème légal algérien

Source : Code des impôts directs et taxes assimilées (CIDTA), **articles 266 bis à 266 octies**,
créés par l'**article 69 de la loi de finances pour 2022** (en vigueur au 1er janvier 2022).

| Classement | Tarif par personne et par nuitée (art. 266 quinquies) | Réduction familiale (art. 266 sexies) |
|---|---|---|
| 5 étoiles | 600 DA | aucune |
| 4 étoiles | 500 DA | aucune |
| 3 étoiles | 300 DA | 10 % par enfant à charge |
| 2 étoiles | 200 DA | 10 % par enfant à charge |
| 1 étoile | 100 DA | 10 % par enfant à charge |
| non classé | **aucun tarif légal** — barème saisi à la main | — |

- Assujettis (art. 266 ter) : les personnes non résidentes de la commune. Un résident ou une
  personne exonérée se déclare **sur sa fiche de police**, avec un motif écrit
  (`TaxExemptionReason`) : une exonération sans raison ne se défend pas devant la recette.
- Reversement (art. 266 septies) : au plus tard **le 20 du mois qui suit** celui de la collecte.
- Le projet de loi de finances pour 2027 propose 50 DA pour les non-classés : c'est un projet, le
  barème légal ne le connaît pas.

**Le barème légal est un point de départ, pas une constante du calcul.** « Appliquer le barème
légal » crée pour une unité un barème enregistré (`Classification`, `ChildReductionPercent`,
`LegalReference`) daté du 1er janvier 2022 par défaut ; c'est ce barème — modifiable, daté — que la
liquidation lit. Si la loi change, on enregistre un nouveau barème, on ne recompile pas. Un barème
manuel reste possible (taux communal, non-classé), avec sa propre réduction par enfant.

Calcul : `personnes redevables − exonérées` × nuits × tarif = **brut** ; brut × (100 − réduction) %
= **montant posé sur la note**. La réduction est de `pourcentage × nombre d'enfants`, plafonnée à
100 %. Tout est figé dans la liquidation (`GrossAmount`, `ReductionPercent`, `ExemptPersons`,
`Classification`).

> La circulaire d'application de la DGI n'a pas pu être lue directement ; les chiffres viennent du
> texte des articles tel que repris par les compilations du CIDTA. À faire valider par le
> comptable de l'établissement avant la première déclaration.

## L'état récapitulatif pour la commune

`GET /compliance/tourist-tax/declaration?from&to[&hotelUnitCode]` regroupe les liquidations par
unité et par **mois de départ** — la taxe est collectée au départ, quand la note se solde — avec
séjours, personnes taxées et exonérées, nuitées, brut, réduction familiale, montant à reverser et
**date limite de reversement**. Période d'un an au plus. L'export CSV (`.../declaration/export`,
séparateur `;`, UTF-8 avec BOM, formules neutralisées) est tracé à l'audit.

## Le barème ne parle pas d'âge, et c'est assumé

Les communes exonèrent souvent les mineurs d'un certain âge. Mais le PMS tient des **comptes** —
adultes, enfants, bébés — et **aucune date de naissance d'occupant**. Un champ « exonéré en dessous
de 12 ans » serait donc invérifiable : il se contenterait de faire croire à une règle appliquée.

Le barème dit ce que la donnée permet de dire : **les enfants sont taxés, ou ils ne le sont pas.**
Les bébés ne le sont jamais — un berceau n'est pas un couchage.

| Champ | Rôle |
|---|---|
| `AmountPerPersonPerNight` | montant par personne et par nuit |
| `TaxesChildren` | les enfants entrent-ils dans l'assiette |
| `ChildReductionPercent` | réduction familiale par enfant (0 à 100, entier) |
| `Classification` / `LegalReference` | classement et fondement, pour un barème légal |
| `EffectiveFrom` / `EffectiveTo` | période de validité |

La loi ne fixe pas d'âge (art. 266 sexies parle d'« enfant à charge ») : la réduction s'applique au
compte d'enfants du séjour, sans condition d'âge.

Un barème par unité, plus un barème par défaut du groupe. **Les périodes ne se chevauchent pas**
pour une même unité : deux barèmes applicables le même jour, c'est un montant qui dépend de l'ordre
de lecture, donc du hasard. La garde vit dans le service, en transaction Serializable — une période
qui se recouvre ne s'exprime pas en index, même choix que le chevauchement des contrats d'amarrage.

**Le tarif est figé à la liquidation** : si la commune relève la taxe le mois prochain, un séjour
déjà liquidé ne se réécrit pas. Même principe que le prix d'une ligne de facture.

Le barème retenu est celui applicable **à la date d'arrivée** — celle qui fixe le tarif du séjour,
pas la date de liquidation.

## Le registre des voyageurs

C'est **une obligation légale, pas un confort**. Et c'est l'exemple même que porte le module 23.2 :
une fiche de police se traite au titre d'une **obligation légale**, jamais du consentement. Demander
l'accord du client pour elle serait lui mentir — il ne peut pas la refuser.

### Ce que la fiche exige

| Obligatoire | Facultatif |
|---|---|
| nom, prénom(s), date de naissance, nationalité | profession |
| **lieu de naissance**, **adresse habituelle** | date et lieu (ou autorité) de délivrance de la pièce |
| type et numéro de pièce d'identité | motif d'exonération de la taxe |
| **provenance** (« venant de »), **destination** (« se rendant à ») | |
| date d'arrivée (celle du séjour), date de départ | |

Le domaine refuse une fiche sans l'un des champs obligatoires, et une date de délivrance antérieure
à la naissance ou postérieure à aujourd'hui. Les fiches saisies avant cette règle restent lisibles ;
elles portent `IsComplete = false` jusqu'à leur rectification.

### Impression et export

| Sortie | Route | Contenu |
|---|---|---|
| Fiche individuelle de police | `GET /compliance/records/{id}/form` | PDF A5, à faire signer au voyageur |
| Registre du jour | `GET /compliance/register/{unité}/{jour}/export?format=pdf\|csv` | voyageurs **arrivés** ce jour-là, fiches annulées comprises (barrées, avec leur motif) |

Chaque sortie est **tracée à l'audit** (`compliance.police_record.printed`,
`compliance.register.exported`) **sans recopier d'identité** : l'audit dit qui a sorti quoi, quel
jour, combien de lignes — pas les noms ni les numéros de pièce. Le CSV neutralise les débuts de
cellule `= + - @` (injection de formule dans un tableur).

### On ne déclare pas plus de voyageurs que le séjour n'en loge

Le registre servirait alors à affirmer que des gens ont dormi là, ce qui est exactement ce qu'un
contrôle cherche. Les bébés ne comptent pas : ils n'ont pas de pièce à eux.

Une même pièce d'identité ne s'inscrit pas deux fois sur le même séjour (index unique filtré sur les
fiches vivantes) — ce serait déclarer deux fois la même personne, et gonfler la fréquentation remise
au tourisme.

### Une fiche ne s'efface pas

| Geste | Effet |
|---|---|
| **Rectifier** | corrige la fiche ; la correction est **comptée et datée** |
| **Annuler** | la fiche reste au registre, barrée, **avec son motif** |

Un numéro de passeport mal lu se rectifie ; une personne finalement absente s'annule en le disant.
Supprimer la ligne ferait disparaître du registre quelqu'un qui a dormi là. Un registre dont les
lignes changent sans laisser de trace ne vaut rien devant un contrôle.

Une fiche annulée ne remplit plus l'obligation : le registre redevient incomplet et la place se
libère pour une nouvelle saisie.

### Le registre ne s'ouvre qu'à partir de l'arrivée

Une réservation non honorée ne loge personne. Même règle pour la taxe : un no-show ne paie pas.

## La fréquentation paie la saisie une seconde fois

La **nationalité** exigée par le registre est celle que le tourisme demande. Une seule saisie, deux
usages — c'est ce qui rend le registre supportable pour une réception.

Une fiche sans départ connu compte **une** nuit : le voyageur est là ce soir. Compter zéro
effacerait sa présence du chiffre remis au tourisme. Les fiches annulées ne comptent pas.

## Limites dites

1. **Aucune transmission automatique.** Ni aux services de police, ni au ministère. Il n'existe
   aucun canal de diffusion dans le produit (dépendance module 25.2). Le module tient le registre et
   rend les chiffres ; l'envoi reste manuel, et c'est écrit dans le bandeau de l'écran.
2. **Le formulaire de déclaration au ministère du Tourisme n'est pas produit.** Seule la
   fréquentation par nationalité est rendue. La description du catalogue a perdu le mot
   « tourisme » au sens de la déclaration.
3. **Pas de contre-passation d'une taxe liquidée à tort.** La ligne de folio s'annule côté
   hébergement ; la trace de liquidation, elle, reste.
4. **Le registre s'exporte en PDF et CSV maison**, pas dans un format imposé : aucun format
   d'échange réglementaire n'a été trouvé. La fiche imprimée reprend les rubriques de la fiche
   individuelle de police, sans en être le modèle officiel.
5. **Une exonération déclarée après la liquidation ne la modifie pas** : la taxe est figée. Il
   faut annuler la ligne côté hébergement et relancer la liquidation.
6. **L'état récapitulatif n'est pas le bordereau-avis de versement** : il en donne les chiffres,
   le bordereau se remplit à la recette.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `legal.police_register.read` | consulter le registre, les liquidations, la fréquentation |
| `legal.police_register.manage` | inscrire, rectifier, annuler une fiche |
| `legal.police_register.export` | **imprimer une fiche, exporter le registre d'un jour** |
| `legal.tourist_tax.assess` | **liquider la taxe et la poser sur la note** |
| `legal.tourist_tax.configure` | fixer le barème, appliquer le barème légal |

Cinq clés parce que cinq gestes de nature différente : tenir le registre est un geste de réception
répété ; **faire sortir des identités du poste** (papier, fichier) en est un autre, plus rare, qu'on
veut pouvoir refuser à qui saisit ; liquider touche la note d'un client ; **définir le barème est
une décision de direction** — la donner au comptoir laisserait rerouter le montant que paient tous
les clients. La lecture de l'état récapitulatif suit `read` : il ne contient aucune identité.

La liquidation d'office au départ n'exige pas `legal.tourist_tax.assess` : c'est le serveur qui
l'applique, au titre du départ (`lodging.checkout`), selon le barème que la direction a fixé.

## Écran

Onglet 45. Il ouvre sur les séjours du jour et sur ce qui **manque** au registre : « 1 / 2 » en
rouge est la seule chose qu'un réceptionniste regarde avant de laisser partir un client.

Le bouton de liquidation s'éteint dès que la taxe est posée. Le serveur est idempotent — il rendrait
la liquidation existante sans rien reposer — mais laisser le bouton allumé ferait croire qu'un
second clic ajoute quelque chose sur une facture.

Le formulaire porte tous les champs de la fiche (obligatoires marqués `*`) et le motif
d'exonération ; « Imprimer la fiche » et « Registre du jour (PDF / CSV) » ouvrent l'aperçu de
document (clé `export`). L'onglet du barème propose « Appliquer le barème légal » (unité +
classement) ; l'onglet « Déclaration de la taxe » s'ouvre sur le mois écoulé et exporte l'état en CSV.

## Tests

- `tests/RaqmiSystem.Tests/HotelComplianceTests.cs` — la taxe arrive réellement sur le folio en
  nature `Tax`, elle ne s'y pose jamais deux fois (ni par le geste manuel, ni par le départ, ni par
  les deux), les barèmes qui se chevauchent sont refusés, le registre plafonne au nombre
  d'occupants, une fiche incomplète est refusée, une fiche se rectifie ou s'annule sans jamais
  disparaître ; barème légal 3 étoiles avec réduction familiale et exonération ; fiche PDF et
  registre PDF/CSV refusés (403) sans la clé d'export ; état récapitulatif (montants, échéance au 20)
  et son export CSV.
- `tests/RaqmiSystem.Tests/TouristTaxScaleTests.cs` — le barème légal, le plafond de la réduction,
  l'échéance de reversement.
- `tests/RaqmiSystem.Tests/Postgres/PostgresConstraintTests.cs` — les contraintes
  `ck_tourist_tax_tariffs_*` tiennent en PostgreSQL quand on écrit hors du domaine.

Migration : `20261211000400_PoliceFormTouristTax` (colonnes de la fiche, du barème et de la
liquidation ; sept contraintes CHECK). Pas de nouveau schéma.

## Reste à faire

1. **Transmission** aux services de police et déclaration au ministère (dépend du module 25.2 pour
   le canal, et d'un format réglementaire à confirmer).
2. Format d'échange réglementaire du registre, s'il en existe un.
3. Contre-passation d'une taxe liquidée à tort, en un seul geste ; reliquidation après une
   exonération tardive.
4. Rattachement des fiches à l'occupant d'une rooming list (module 10.6), pour éviter la double
   saisie sur les groupes.
5. Classement de l'établissement tenu dans la fiche de l'unité plutôt que dans son barème.
