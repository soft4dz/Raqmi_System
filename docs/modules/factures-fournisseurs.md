# Factures fournisseurs et rapprochement à trois voies — module 12.2

> Onglet 50 · permissions `purchasing.invoice.read` / `.manage` / `.approve`

## Le chaînon qui manquait

Le module 12 tenait la **commande** et la **réception** depuis des mois. La **facture** n'existait
nulle part dans le produit. Cette seule absence bloquait trois sous-modules :

| Sous-module | Pourquoi il était bloqué |
|---|---|
| Rapprochement à trois voies | il manquait la troisième voie |
| Échéances de paiement | rien ne portait de date d'échéance fournisseur |
| Volet achats de l'alimentation comptable | aucune pièce d'achat à déverser |

Ce module apporte la troisième voie. Il ne livre ni les propositions de règlement ni l'écriture
comptable — voir *Ce que le module ne fait pas*.

## Les trois voies, et pourquoi la troisième est cumulative

Commandé et reçu vivent **déjà** sur `PurchaseOrderLine` :

```
Quantity          // commandé
UnitPrice         // prix commandé
QuantityReceived  // reçu
```

Le module n'y touche pas : il lit. Ce qu'il apporte, c'est le **facturé**.

Le rapprochement compare, ligne de commande par ligne de commande :

```
(déjà facturé par les AUTRES factures vivantes)  +  (facturé par celle-ci)     contre     reçu
```

**Sans le cumul, deux factures pourraient chacune « tenir dans le reçu » et ensemble le dépasser.**
Soixante unités reçues, une première facture de quarante, une seconde de trente : prise isolément,
chacune passe. Ensemble elles facturent soixante-dix pour soixante reçues. C'est la façon la plus
discrète de payer deux fois la même marchandise, et rien d'autre que ce cumul ne l'attrape.

Une facture **annulée** sort du cumul ; une facture **rejetée** y reste, parce qu'elle a été émise
et qu'une seconde facture du même fournisseur sur la même ligne doit se lire en tenant compte de
celle qu'on a refusée.

## Calculé, jamais stocké

Le rapprochement est **recalculé à chaque lecture**. Aucun écart n'est écrit en base.

C'est le même principe que les alertes d'échéance (25.2), et pour la même raison : **aucun
`IHostedService` n'existe dans le produit**. Un écart figé en base resterait faux jusqu'à ce que
quelqu'un y repasse. Ici, une réception saisie en retard efface l'écart d'elle-même, sans que
personne n'ait à relancer quoi que ce soit.

Ce qui est figé, c'est ce que quelqu'un a **décidé** : le motif écrit à l'approbation, le nom de
celui qui l'a écrit, et la date.

## Un écart ne bloque pas — il exige d'écrire pourquoi

Dans un hôtel, une facture légèrement supérieure à la commande se paie tous les jours : hausse
convenue au téléphone, frais de port, arrondi du fournisseur. **Ce qui est inacceptable, c'est de la
payer sans que personne ne l'ait dit.**

Le module n'interdit donc pas ; il oblige à écrire :

- rapprochement net → `POST /approval` sans motif suffit ;
- rapprochement avec écart → un motif est **obligatoire**, sinon la route répond 400.

**La garde est réévaluée côté serveur au moment de l'approbation**, jamais d'après le rapprochement
affiché à l'écran : un motif saisi il y a dix minutes ne dit rien de l'état actuel, et une réception
enregistrée entre-temps peut avoir effacé l'écart — comme un autre poste peut avoir enregistré une
seconde facture sur la même commande.

### Aucune tolérance paramétrable

Un seul seuil, non configurable : **un centime**, l'arrondi d'un fournisseur qui ne calcule pas ses
lignes comme nous.

Un seuil réglable serait monté le jour où il gênerait, et autoriserait ensuite en silence exactement
ce qu'il devait signaler. Un écart de 2 % sur une commande de cent mille dinars est un écart ; le
module le dit et laisse quelqu'un écrire pourquoi il est acceptable.

## Le doublon est la faute la plus chère

Payer deux fois la même facture ne se voit pas le jour même. La garde centrale est un **index unique
filtré** :

```sql
UNIQUE (SupplierCode, SupplierNumber) WHERE "Status" <> 'Annulee'
```

- Le numéro est **celui du fournisseur**, pas le nôtre. Une facture d'achat porte le numéro que son
  émetteur lui a donné. La référence interne (`FRN-2026-0001`) sert à en parler.
- Le filtre porte sur les factures **vivantes** : une facture annulée **libère son numéro**, sinon
  une faute de frappe interdirait à jamais de saisir la vraie.
- L'index refuse le doublon **à l'instant de l'écriture**, y compris entre deux postes qui saisissent
  au même moment ; le service traduit la violation en 409 avec un message qui nomme la référence
  déjà au registre.

## Saisir n'est pas approuver

Trois clés, et la séparation qui compte est entre les deux dernières :

| Clé | Ce qu'elle permet |
|---|---|
| `purchasing.invoice.read` | consulter les factures et leur rapprochement |
| `purchasing.invoice.manage` | saisir, corriger, rejeter, annuler, joindre le scan |
| `purchasing.invoice.approve` | dire « bon à payer » |

Sans cette séparation, la même personne enregistrerait la facture, constaterait l'écart et écrirait
elle-même le motif qui le justifie.

**Aucun rôle système ne reçoit ces clés au semis, sauf l'administrateur** (par `PermissionCatalog.All`).
C'est la pratique du dépôt depuis le lot « registres autonomes » : l'exploitant décide qui saisit et
qui approuve, parce que cette répartition-là n'est pas la même d'un établissement à l'autre.

## Le périmètre passe par le dépôt

**Une commande n'a pas d'unité : elle a un magasin, et le magasin porte l'hôtel.** Le module suit ce
chemin plutôt que d'en inventer un second, qui divergerait tôt ou tard.

Conséquences, toutes vérifiées au rattachement :

- une facture ne se rapproche pas d'une commande d'**une autre unité** : ce serait imputer une
  dépense à l'hôtel qui ne l'a pas engagée ;
- ni d'une commande passée chez **un autre fournisseur** : les prix comparés n'auraient aucun rapport
  et le rapprochement signalerait des écarts imaginaires ;
- un dépôt **absent du référentiel des magasins** fait **refuser** le rattachement, avec un message
  qui le nomme. Deviner l'imputation serait pire que refuser.

## Une ligne hors commande n'est pas un écart

Une ligne de facture peut ne se rattacher à aucune ligne de commande : frais de port, remise,
prestation hors bon. Elle est marquée **« hors commande »** et **n'est pas comptée comme un écart**.

Un frais de port n'est pas de la sur-facturation ; le compter comme tel noierait les vrais écarts
sous des signalements que personne ne lirait plus.

## Le total du papier est recopié tel quel, même faux

`DeclaredTotalExclVat` et `DeclaredVatAmount` sont les totaux **du papier**. Le module ne les
recalcule pas.

C'est précisément en les comparant à la somme des lignes qu'on détecte une ligne oubliée à la saisie
ou une facture erronée. Les recalculer effacerait l'écart qu'on cherche. L'écran affiche la somme des
lignes en face du total déclaré **pendant la saisie**, le papier encore en main.

## Interactions avec les autres modules

| Module | Sens | Ce qui passe |
|---|---|---|
| 12 Achats | lecture seule | commande, lignes, quantités reçues, prix commandés — aucune écriture |
| 11 Stocks | lecture seule | le magasin, pour retrouver l'unité de la commande |
| 27 GED | rattachement | septième sujet : le **scan du papier** se joint à la facture |
| 22.2 Journal d'audit | écriture | saisie, correction, approbation, rejet, annulation |

**Le coût du septième sujet GED a été exactement celui annoncé par le module 27** : un membre
d'énumération, un `case` dans le résolveur, une entrée dans la table des permissions. Aucune
migration, aucun changement de domaine côté GED. Joindre le scan demande `purchasing.invoice.manage`
— la clé qui **saisit**, pas celle qui approuve : rattacher le papier fait partie de la saisie, et
l'exiger de l'approbateur l'obligerait à détenir un droit d'écriture dont il n'a pas besoin.

## Ce que le module ne fait pas

- **Il ne règle rien.** Approuver dit « bon à payer ». Le règlement est un geste de trésorerie.
- **Il n'écrit aucune écriture comptable lui-même.** C'est l'affaire de l'alimentation comptable
  (module 5.6) : depuis P1-6, une facture **approuvée** y devient une écriture (charge HT et TVA
  déductible au débit, 401 fournisseur au crédit pour le TTC), voir
  [écritures automatiques](ecritures-automatiques.md).
- **Les avoirs ne sont pas livrés.** Une facture négative demande un signe que le domaine refuse
  aujourd'hui, et le rapprochement cumulatif devrait alors les déduire du facturé. Le libellé du
  sous-module ne les annonce plus.
- **Une facture, une commande.** Les factures multi-commandes existent chez certains fournisseurs ;
  les porter demanderait une table de liaison et rendrait l'écart de quantité ambigu — « trop
  facturé » par rapport à laquelle des trois commandes ?
- **Aucune proposition de règlement.** L'écran calcule les jours restant avant l'échéance et signale
  les retards ; il ne propose aucun échéancier et ne classe rien par priorité de paiement.
- **Aucune alerte poussée.** La boîte du module 25.2 ne reçoit pas de source « facture échue » : le
  compteur est sur l'écran, il ne part nulle part.
- **Aucune lecture automatique de la facture.** L'OCR de la GED extrait le texte du scan pour la
  recherche ; **rien ne préremplit les lignes à partir de ce texte**, et le module ne le prétend pas.

## Preuves

| | |
|---|---|
| Domaine | [`SupplierInvoice.cs`](../../src/RaqmiSystem.Domain/Purchasing/SupplierInvoice.cs) |
| Contrats | [`SupplierInvoiceContracts.cs`](../../src/RaqmiSystem.Application/Purchasing/SupplierInvoiceContracts.cs) |
| Service | [`SupplierInvoiceService.cs`](../../src/RaqmiSystem.Infrastructure/Purchasing/SupplierInvoiceService.cs) |
| API | [`SupplierInvoiceEndpoints.cs`](../../src/RaqmiSystem.Api/Endpoints/SupplierInvoiceEndpoints.cs) |
| Migration | `20261209001100_SupplierInvoices` |
| Écran | [`SupplierInvoiceView.xaml`](../../src/RaqmiSystem.Desktop/Views/SupplierInvoiceView.xaml) |
| Tests | [`SupplierInvoiceTests.cs`](../../tests/RaqmiSystem.Tests/SupplierInvoiceTests.cs) — 7 tests HTTP de bout en bout |

Les sept tests portent, dans l'ordre de ce que coûte l'erreur : le refus du doublon et la libération
du numéro à l'annulation, **le cumul entre deux factures sur la même ligne de commande**, le motif
obligatoire et le gel de la facture approuvée, l'effacement de l'écart par une réception saisie en
retard, le 403 qui sépare la saisie de l'approbation, la ligne hors commande qui n'est pas un écart,
et le total d'en-tête qui ne tombe pas juste.

## Après le déploiement

Ce lot ajoute trois permissions. Sans le semis, **l'écran reste invisible** — barre latérale sans
l'entrée, onglet désactivé, aucun message :

```bash
src/RaqmiSystem.Api/bin/Release/net10.0/RaqmiSystem.Api.exe --seed-security
```

Puis **reconnecter les clients** : un jeton émis avant le semis ne porte pas les nouveaux claims.
