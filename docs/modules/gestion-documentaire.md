# Gestion documentaire (module 27)

Les pièces déposées : versions, scellement, recherche dans le contenu.

## Le seul endroit du produit où un fichier étranger entre

Jusqu'à ce module, **tous les octets stockés étaient produits par le serveur** : la facture rendue
en PDF (`documents.rendered_documents`). Aucun `IFormFile`, aucun `multipart` nulle part. Ici, c'est
un humain qui dépose — et c'est de là que vient tout le travail du module, pas du classement.

### Deux chaînes documentaires, deux règles opposées

| | Pièce **émise** (`rendered_documents`) | Pièce **reçue** (`stored_documents`) |
|---|---|---|
| Origine | le serveur la fabrique | un humain la dépose |
| Contenu | déductible des données | **irremplaçable** |
| Évolution | **jamais** — se re-sert octet pour octet | versions successives |
| Effacement | impossible | retrait avec motif, la pièce reste |

Même schéma `documents`, deux tables. Les fusionner ferait qu'une facture légale et une photo de
chambre obéiraient à la même règle, et l'une des deux y perdrait.

## Le module porte le rattachement, les modules métier ne bougent pas

Le lien vit dans la table de la GED : `(type de sujet, identifiant, référence lisible)`.

**Les six modules consommateurs n'ont reçu ni colonne, ni migration, ni changement de domaine.** Une
colonne `DocumentId` dans chacun aurait coûté six migrations sur du code déjà livré et testé — et
n'aurait autorisé qu'**une seule** pièce par objet.

| Valeur | Entité | Module |
|---|---|---|
| `Anomaly` | `AnomalyReport` | 22.6 |
| `Complaint` | `CustomerComplaint` | 18 |
| `SupplierContract` | `SupplierContract` | 20 |
| `Instruction` | `DirectionInstruction` | 22.8 |
| `RegulatoryText` | `RegulatoryText` | 23.6 |
| `Employee` | `Employee` | 21 |

L'énumération est calquée sur `ApprovalSubjectType`, qui existait déjà et dont le commentaire dit la
règle : *brancher un nouveau sujet, c'est un membre de plus et un appel de plus*. En inventer une
seconde aurait donné deux façons de désigner la même chose.

### Un lien polymorphe ne porte aucune clé étrangère

`DocumentSubjectResolver` répond donc à la seule question qui compte : *cet objet existe-t-il, et le
jeton courant y a-t-il accès ?* Il projette deux colonnes, ne modifie rien, et rend :

- **l'unité**, dont la pièce **hérite** — une pièce jointe à une anomalie d'ALGER ne peut pas se
  ranger dans ORAN, et l'unité du formulaire est ignorée ;
- **la référence lisible** (`ANO-2026-0014`), recopiée pour que la liste documentaire se lise sans
  interroger six modules.

Unité nulle = portée groupe, comme les contrats fournisseurs et les instructions : un texte
réglementaire n'appartient à aucun hôtel.

Un lien orphelin est pratiquement impossible, et ce n'est pas de la chance : **rien ne se supprime
dans ce produit**.

## Les droits se cumulent

> Joindre une pièce à une anomalie exige `document.file.manage` **et** `quality.anomaly.manage`.
> La lire exige `document.file.read` **et** `quality.anomaly.read`.

Sans cette règle, la GED serait une porte dérobée : quelqu'un sans aucun droit sur les réclamations
pourrait y accrocher des pièces, ou lire la photo d'une anomalie qu'il n'a pas le droit de consulter.
Le cumul ne s'exprime pas dans `RequireAuthorization` — le type de l'objet arrive dans le corps de la
requête — il est donc vérifié explicitement, et la même règle éteint les boutons côté écran.

Un sujet ajouté à l'énumération sans être câblé dans la table des permissions tombe sur une clé que
**personne** n'a : le geste est refusé jusqu'à ce que quelqu'un décide quelle clé le porte.
L'inverse — autoriser par défaut — ouvrirait un accès en oubliant une ligne.

## Tous les formats, et ce que ça implique

L'exploitant a choisi d'accepter **tout format, jusqu'à 50 Mo**. C'est tenu : rien n'est refusé au
dépôt. Mais l'extension est choisie par celui qui dépose, donc :

1. **Le type réel est lu dans les premiers octets** et conservé **à côté** du type déclaré. Quand
   les deux divergent, l'écran l'affiche en rouge — un `contrat.pdf` qui n'est pas un PDF est
   exactement la forme que prend une pièce jointe hostile.
2. **Le fichier est servi pour ce qu'il est**, jamais pour ce qu'il prétend : propager le mensonge du
   nom reviendrait à le rendre crédible.
3. **Le poste n'ouvre que PDF et images.** Ouvrir revient à confier le fichier aux verbes `open` /
   `print` du shell Windows, qui **exécute** un programme. Le serveur, lui, a lu les octets : c'est
   son verdict (`X-Document-Safe-To-Open`) qui décide. Tout le reste est « Enregistrer sous »
   uniquement — le fichier est stocké, rendu, téléchargeable, simplement pas lancé depuis l'ERP.
   Les fichiers bureautiques n'y sont pas : une macro s'exécute à l'ouverture.

**Aucun antivirus.** Le produit n'a aucun moyen d'analyser un fichier. C'est une limite dite, pas un
oubli.

## Versions, réservation, scellement

**La pièce évolue, la version jamais.** `DocumentVersion` n'a ni `UpdatedAt` ni `UpdatedBy` :
corriger, c'est verser une version de plus.

- **Les mêmes octets ne font pas une version de plus** (comparaison SHA-256) : c'est un double clic,
  et l'inscrire ferait croire dans l'historique à un travail qui n'a pas eu lieu.
- **La réservation est opposable à tout le monde sauf à son détenteur.** Ne pas la tenir en ferait
  un affichage, ce qui est pire que pas de réservation. Verser **libère** la réservation.
- **Reprendre la pièce de quelqu'un d'autre** a sa propre clé (`document.file.force_checkin`) :
  indispensable quand un collaborateur part en congé avec un contrat bloqué.

### Sceller n'est pas signer

Le scellement gèle la pièce : **plus aucune version, plus de retrait**, avec l'empreinte de la
version scellée recopiée au moment du geste.

> **Ce n'est pas une signature électronique.** Une signature au sens légal suppose un certificat
> qualifié, une autorité de certification et un horodatage qualifié — rien de tout cela n'existe
> ici. Sceller atteste que **ces octets étaient là à cette date sous le nom de cette personne**, et
> rien de plus.

Le mot « signature » n'apparaît nulle part dans le module, et il a été **retiré** de la description
du catalogue, qui le promettait.

## Rien ne s'efface

| Geste | Effet |
|---|---|
| **Retirer** | motif obligatoire ; la pièce et ses versions restent |
| **Rétablir** | remet en service ; **le motif du retrait reste lisible** |

Une pièce retirée par erreur puis rétablie **a bien été** retirée, et l'effacer rendrait l'historique
faux.

## La recherche voit dans le contenu

C'est ce qui distingue ce module d'un dossier partagé : un mot écrit **dans** un PDF le retrouve,
avec l'extrait qui a déclenché la trouvaille. Sans cet extrait, une recherche plein texte rend une
liste de titres dont on ne sait pas pourquoi ils sont là.

### Quatre issues, pas un booléen

`NotAttempted` · `Extracted` · `NoTextFound` · `Unsupported` · `Failed`. Un unique drapeau
« indexé » mélangerait « pas encore analysé » et « analysé, rien dedans », et l'utilisateur
conclurait à tort que le document ne contient pas ce qu'il cherche.

### Trois moteurs derrière un port

| Moteur | Ce qu'il lit | Dépendance |
|---|---|---|
| `PlainTextExtractor` | texte brut, RTF | aucune |
| `PdfTextLayerExtractor` | **couche texte d'un PDF** | PdfPig — Apache-2.0, **entièrement managé, aucun binaire natif** |
| `TesseractImageExtractor` | **OCR des images**, `fra+ara` | Tesseract — binaires natifs **et** fichiers `.traineddata` |

Un PDF produit par un traitement de texte porte son texte et se lit **exactement, gratuitement**. Un
PDF fait de pages **scannées** n'en porte aucun : le moteur rend `NoTextFound` en disant pourquoi —
et non un échec, qui laisserait croire à un fichier abîmé.

### L'OCR dégrade proprement, et c'est délibéré

Trois choses peuvent manquer : les bibliothèques natives (absentes de l'image Docker tant qu'on n'a
pas fait l'`apt-get`), les fichiers de langue (qui ne voyagent pas dans le paquet NuGet), la mémoire.
Dans les trois cas le moteur **dit** ce qui manque et ne lève jamais — **une GED dont le dépôt échoue
parce que l'OCR n'est pas installé serait inutilisable pour la seule chose qui compte : garder le
fichier.**

La confiance de l'OCR est **dite, pas filtrée** : un seuil qui jetterait silencieusement un résultat
médiocre ferait disparaître de la recherche une pièce que l'opérateur sait avoir déposée. L'arabe
manuscrit descend souvent très bas — c'est à l'humain de juger.

**Pour activer l'OCR** : déposer `fra.traineddata` et `ara.traineddata` dans un dossier `tessdata/`
à côté du binaire de l'API ([tessdata_fast](https://github.com/tesseract-ocr/tessdata_fast)). Sans
eux, le module fonctionne, sauf l'OCR.

### À la demande, pas au dépôt

Deux raisons : un dépôt de 50 Mo bloquerait la réception pendant l'analyse, et **le produit n'a aucun
`IHostedService`** où mettre le travail en file. L'extraction est **rejouable** — un PDF image reste
sans texte jusqu'au jour où un moteur arrive, et il doit pouvoir être relu sans reverser le fichier.

## Deux décisions techniques à connaître

**Les octets vivent dans une table à part** (`document_contents`). Entity Framework matérialise
toutes les colonnes scalaires d'une entité : si les octets vivaient sur `document_versions`,
afficher l'historique d'un contrat de dix versions tirerait jusqu'à 500 Mo pour n'afficher que des
dates.

**La recherche plein texte passe par une colonne ordinaire et un `LIKE`**, pas par `tsvector` + index
GIN. Le dépôt n'a **aucune** configuration spécifique à PostgreSQL, et ce serait la première : elle
casserait la construction du schéma sous SQLite, sur laquelle repose toute la suite de tests. À
quelques milliers de pièces c'est sans effet ; au-delà de ~50 000, l'index devient nécessaire et
justifiera la première dérogation.

## Limites dites

1. **Aucun antivirus.**
2. **Pas d'OCR de PDF scanné** : la rastérisation des pages demanderait un second moteur natif.
3. **Aucune purge.** La date de conservation s'affiche, elle ne déclenche rien : effacer
   automatiquement serait la seule opération destructrice du produit, et elle partirait sans que
   personne l'ait demandée.
4. **Pas de notification** de dépôt (dépendance 25.2).
5. **Pas de signature électronique** — scellement seulement, voir plus haut.
6. **Pas de workflow de validation documentaire** : le module Approbations existe, `ApprovalSubjectType`
   n'a pas de membre `Document` dans ce lot. Sceller n'est pas approuver, et personne ne l'a demandé.
7. **Stockage en base** (`bytea`) : mille pièces au plafond pèsent jusqu'à 50 Go, dans la base **et
   dans chaque sauvegarde**. Le jour où ça gêne, la bascule vers un stockage externe se fait derrière
   `DocumentContent`.
8. **Pas de partage externe**, pas de lien public, pas d'aperçu intégré (le fichier est remis au
   lecteur du poste).

## Données personnelles : une inscription au registre vous revient

Une carte d'identité scannée, un dossier collaborateur, la photo d'un client dans une réclamation
sont des **données personnelles**. Le traitement doit figurer au registre du module 23.2.

**Je ne l'ai pas inscrit à votre place** : le registre est un document qui vous engage, et y écrire
une ligne sans que vous l'ayez décidée serait une fausse conformité — vous croiriez le registre à
jour. À inscrire, avec la base légale **obligation légale** pour le dossier collaborateur (un salarié
ne peut pas refuser son dossier) et **intérêt légitime** pour les pièces d'exploitation.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `document.file.read` | consulter, chercher, télécharger |
| `document.file.manage` | déposer, verser une version, reclasser, réserver, retirer |
| `document.file.seal` | **poser le gel légal** |
| `document.file.force_checkin` | reprendre une pièce réservée par quelqu'un d'autre |

Plus, toujours, la clé du module où la pièce se rattache.

## Écrans

**Onglet 47** — la bibliothèque : recherche d'abord, pas un arbre de dossiers. Une GED d'hôtel compte
quelques centaines de pièces : on les cherche, on ne les parcourt pas.

**Le panneau de pièces jointes** est un contrôle WPF **unique**, posé dans les cinq écrans métier.
Cinq panneaux copiés auraient divergé au premier correctif — et le correctif qui compte ici est le
verrou d'ouverture.

## Tests

`tests/RaqmiSystem.Tests/GedTests.cs` — un exécutable déposé sous le nom `contrat.pdf` est reconnu,
servi pour ce qu'il est et refusé à l'ouverture ; une pièce hérite de l'unité de son anomalie et un
objet inexistant est refusé ; les mêmes octets ne font pas deux versions, une pièce scellée n'en
reçoit plus et rien ne s'efface ; **une pièce se retrouve par un mot écrit dans le fichier et nulle
part ailleurs** ; sans données de langue, l'OCR le dit et le fichier reste déposé.

Le PDF de test est fabriqué à la main (`MinimalPdf`) : trente lignes déterministes valent mieux qu'un
moteur de rendu dont les octets changent de version en version.

## Reste à faire

1. **Notification de dépôt** et rappel d'échéance de conservation (dépend du module 25.2).
2. **OCR des PDF scannés** : rastériser les pages avant de les passer à Tesseract.
3. Index plein texte PostgreSQL (`tsvector` + GIN) quand le volume le justifiera.
4. Antivirus à l'entrée, si un moteur devient disponible sur le poste serveur.
5. Aperçu intégré des images et des PDF, sans passer par le lecteur du poste.
6. Brancher `ApprovalSubjectType.Document` le jour où une pièce devra être approuvée.
