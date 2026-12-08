# Conformité hôtelière (module 23)

Le registre des voyageurs, la taxe de séjour et la fréquentation.

## C'est le premier module qui écrit sur la note d'un client

Les neuf modules des lots précédents étaient des registres autonomes. Celui-ci **pose une ligne sur
le folio** — de l'argent que le client paiera — et c'est ce qui gouverne toutes ses gardes.

Le passage se fait par `ILodgingService.PostModuleFolioChargeAsync`, **jamais** en écrivant
`FolioCharge` directement. Ce chemin porte la clé d'idempotence décidée par le serveur, refuse un
folio fermé, et tient l'index unique qui empêche la double pose. Le court-circuiter pour aller plus
vite serait ouvrir une seconde porte sur la note d'un client.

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
| `EffectiveFrom` / `EffectiveTo` | période de validité |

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
4. **Pas d'export du registre** au format attendu par l'administration : les données sont là, la
   mise en forme réglementaire ne l'est pas.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `legal.police_register.read` | consulter le registre, les liquidations, la fréquentation |
| `legal.police_register.manage` | inscrire, rectifier, annuler une fiche |
| `legal.tourist_tax.assess` | **liquider la taxe et la poser sur la note** |
| `legal.tourist_tax.configure` | fixer le barème |

Quatre clés parce que quatre gestes de nature différente : tenir le registre est un geste de
réception répété ; liquider touche la note d'un client ; **définir le barème est une décision de
direction** — la donner au comptoir laisserait rerouter le montant que paient tous les clients.

## Écran

Onglet 45. Il ouvre sur les séjours du jour et sur ce qui **manque** au registre : « 1 / 2 » en
rouge est la seule chose qu'un réceptionniste regarde avant de laisser partir un client.

Le bouton de liquidation s'éteint dès que la taxe est posée. Le serveur est idempotent — il rendrait
la liquidation existante sans rien reposer — mais laisser le bouton allumé ferait croire qu'un
second clic ajoute quelque chose sur une facture.

## Tests

`tests/RaqmiSystem.Tests/HotelComplianceTests.cs` — la taxe arrive réellement sur le folio en nature
`Tax`, elle ne s'y pose jamais deux fois, les barèmes qui se chevauchent sont refusés, le registre
plafonne au nombre d'occupants, et une fiche se rectifie ou s'annule sans jamais disparaître.

## Reste à faire

1. **Transmission** aux services de police et déclaration au ministère (dépend du module 25.2 pour
   le canal, et d'un format réglementaire à confirmer).
2. Export du registre au format attendu par l'administration.
3. Liquidation automatique de la taxe au check-out, plutôt qu'à la main.
4. Contre-passation d'une taxe liquidée à tort, en un seul geste.
5. Rattachement des fiches à l'occupant d'une rooming list (module 10.6), pour éviter la double
   saisie sur les groupes.
