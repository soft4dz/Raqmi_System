# Alimentation comptable (module 5.6)

Ce qui verse l'exploitation dans les livres.

## Le manque qu'il comble

Jusqu'à ce lot, **aucun module n'écrivait en comptabilité**. `IAccountingService` n'était référencé
que par ses propres routes : la comptabilité SCF existait, complète — plan de comptes, journaux,
exercices, écritures en partie double, balance — mais elle vivait **à côté** de l'exploitation, pas
dessous.

Concrètement : un exploitant qui encaissait 200 000 DA au bar devait ressaisir l'écriture à la main
le lendemain. C'était écrit noir sur blanc dans [pos.md](pos.md), et c'était vrai partout.

## Trois décisions portent le module

### 1. Il produit des brouillons, jamais des écritures comptabilisées

Le cycle *brouillon → comptabilisé* existe déjà dans `JournalEntry`. L'alimentation s'arrête au
premier : **rien n'entre au livre sans qu'un humain l'ait regardé**. C'est ce qu'un comptable exige,
et c'est aussi ce qui rend une erreur de schéma rattrapable — un brouillon s'annule, une écriture
comptabilisée se contre-passe.

### 2. Il centralise par journée, il ne poste pas à chaque facture

Une écriture par facture noierait le journal des ventes. C'est aussi ce que fait un night audit, et
la journée métier existe déjà dans le produit.

~~~
Factures émises du 10/03 pour l'unité HTL1
        v
Débit  411000  FAC 2026-0001 - SONATRACH        33 856,29
Débit  411000  FAC 2026-0002 - AIR ALGÉRIE       2 000,00
Crédit 706000  Ventes HT taux 19 %                2 000,00
Crédit 706000  Ventes HT taux 9 %                 5 000,00
Crédit 706000  Ventes HT taux 0 %                 2 000,00
Crédit 445719  TVA collectée 19 %                   380,00
Crédit 445709  TVA collectée 9 %                    450,00
        v
Écriture BROUILLON dans le journal VE, référence CENTRA:VE:HTL1:2026-03-10
~~~

**Une ligne de tiers par facture**, et non un total agrégé : c'est ce qui permet de lettrer un
règlement contre sa facture plus tard.

### 3. Il refuse plutôt que de deviner

Un taux de TVA sans compte configuré **arrête** la centralisation et **nomme** le compte manquant.
Poster le chiffre d'affaires en oubliant sa TVA produirait une écriture fausse **et équilibrée** —
la pire des deux, parce qu'elle passe tous les contrôles automatiques.

L'aperçu montre quand même l'écriture qui serait produite, blocages compris : c'est comme ça qu'on
répare un schéma.

## Le schéma de comptabilisation est une donnée, pas du code

Le plan de comptes d'un exploitant est le sien. Écrire un `706100` en dur serait faux pour le
premier client qui ouvre le produit. Le schéma est donc saisi par un comptable, et vérifié contre le
plan réel au moment de créer l'écriture.

| Champ | Rôle |
|---|---|
| `JournalCode` | journal des ventes qui reçoit l'écriture |
| `CustomerAccountCode` | compte de tiers débité du TTC (classe 41 en SCF) |
| `RevenueAccountVat0/9/19` | comptes de produit, un par taux |
| `VatAccountVat9/19` | comptes de TVA collectée |

Le taux 0 % n'a **pas** de compte de TVA, et c'est normal : une vente exonérée ne porte pas de TVA.

Un schéma par unité, plus un **schéma par défaut du groupe** (unité vide) : un exploitant
mono-unité ne saisit rien deux fois. Le schéma du groupe engage toutes les unités et ne se modifie
qu'avec un périmètre global.

**Trois champs de taux plutôt qu'une table clé-valeur** : le domaine de facturation n'admet que 0,
9 et 19 % (`InvoiceLine.AllowedVatRates`). Trois champs nommés se relisent ; une table générique se
remplit de travers. Le jour où un taux s'ajoute, le compilateur pose la question.

## Idempotence

Le couple **(unité, journée)** est unique en base. Rejouer une centralisation — réseau coupé, double
clic, reprise après incident — rend celle qui existe au lieu d'en créer une seconde. Sans cela, un
double clic compterait le chiffre d'affaires deux fois : **c'est l'erreur qui ne se voit pas le jour
même.**

Lecture et écriture se font dans une transaction **Serializable** ; l'index unique ferme la course
entre deux postes.

## Il passe par `IAccountingService`, il n'écrit pas `JournalEntry` directement

C'est ce service qui sait refuser une période close, vérifier que chaque compte existe au plan et
que le journal est actif, et écrire la trace d'audit. Contourner ces contrôles pour aller plus vite
serait créer une **seconde porte d'entrée en comptabilité** — la seule chose qu'un module
d'alimentation ne doit surtout pas faire.

Ses refus sont rendus tels quels : « période close », « compte inconnu au plan ». Les reformuler
ferait perdre la seule information utile.

## Périmètre livré

**Les factures de vente**, statuts *Émise* et *Payée*. « Payée » en fait partie : une facture émise
puis réglée le jour même reste une vente à comptabiliser, et ne retenir que « Émise » la ferait
disparaître silencieusement du journal des ventes.

**Ne sont pas centralisés** : les encaissements de trésorerie, les tickets de point de vente, les
achats, la paie. Ils suivront sur le même mécanisme.

**Mise à jour P1-6.** Les encaissements, les avoirs et les factures fournisseurs sont désormais portés
par les [écritures automatiques](ecritures-automatiques.md), pièce par pièce, à partir d'une date de
départ par unité. Une unité est soit centralisée par journée, soit en écritures automatiques : les
deux mécanismes s'excluent sur une même journée.

## Limites dites

1. **Pas de rattachement auxiliaire.** Le domaine comptable expose un `PartyId` sur les lignes, mais
   aucune entité « tiers » ne le relie au client de facturation. Inventer ce lien serait affirmer
   une correspondance qui n'existe pas : le lettrage se fait sur le libellé (numéro de facture +
   client).
2. **Une facture annulée après centralisation reste dans le brouillon.** Le brouillon est relu avant
   comptabilisation, mais aucun avoir n'est généré automatiquement.
3. **Aucune contre-passation automatique.** Corriger une journée mal centralisée se fait en annulant
   le brouillon dans Comptabilité SCF, puis — la trace de centralisation existant toujours — en
   sollicitant une correction manuelle. La suppression d'une centralisation n'est pas exposée.
4. **L'écart d'arrondi bloque au lieu de passer.** Le total TTC des factures et la ventilation HT +
   TVA par taux sont deux chemins de calcul ; un écart d'un centime produirait un brouillon
   impossible à comptabiliser, et personne ne comprendrait pourquoi trois semaines plus tard.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `finance.posting.read` | consulter les schémas, les aperçus et les journées portées |
| `finance.posting.configure` | choisir les comptes qui reçoivent le chiffre d'affaires |
| `finance.posting.run` | porter une journée en comptabilité |

Configurer et exécuter sont séparés : le schéma est une décision de comptable prise une fois,
centraliser est un geste d'exploitation répété. Les donner à la même clé laisserait un opérateur de
nuit rerouter les ventes vers un autre compte.

## Écran

Onglet 44, sous le module *Comptabilité* de la barre latérale — à côté de Comptabilité SCF, pas
dedans : tenir le plan de comptes et verser l'exploitation dans les livres sont deux gestes.

Trois volets : *Centraliser une journée* (aperçu ligne par ligne, avec l'équilibre affiché et les
blocages en clair), *Journées portées*, *Schémas de comptabilisation*.

**Le bouton de centralisation reste éteint tant qu'un aperçu n'a pas été demandé**, et ne s'allume
que si l'aperçu ne porte aucun blocage. On ne comptabilise pas ce qu'on n'a pas vu.

## Tests

`tests/RaqmiSystem.Tests/AccountingFeedTests.cs` — une journée de factures devient un brouillon
équilibré, rejouer ne compte pas deux fois, un taux sans compte arrête tout en nommant le compte
manquant et n'écrit rien.

## Reste à faire

1. **Encaissements de trésorerie** : caisse/banque contre tiers, avec lettrage.
2. **Tickets de point de vente** : le POS crée déjà un encaissement en trésorerie, donc il suivra la
   centralisation des encaissements plutôt que d'avoir la sienne.
3. **Achats et paie**, les deux autres flux qui pèsent.
4. **Contre-passation assistée** d'une journée mal centralisée.
5. Rattachement auxiliaire réel, le jour où une entité « tiers » reliera client et compte.
