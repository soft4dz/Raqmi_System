# Immobilisations & amortissements (module 23.4)

Les biens durables inscrits à l'actif et leur plan d'amortissement.

## Périmètre : un tiers de ce que l'ordre 23.4 annonçait

Le tableau source range sous 23.4 « **immobilisations, CASNOS, inventaire légal** ». Seules les
**immobilisations** sont livrées. CASNOS et inventaire légal ne le sont pas, et la description du
catalogue a été réduite en conséquence — annoncer les trois ferait chercher deux écrans qui
n'existent pas.

**Aucune écriture comptable n'est produite.** Le module tient le registre et rend la dotation ; la
saisie en comptabilité reste manuelle dans le module 5.2, comme pour tous les modules du produit
aujourd'hui.

## Le plan se calcule, il ne se stocke pas

Aucune colonne d'amortissement n'existe en base — ni annuité, ni cumul, ni valeur nette. Le plan
est dérivé de quatre champs : valeur d'acquisition, durée d'usage, date de mise en service, date de
sortie.

Écrire une ligne par annuité créerait une **seconde vérité**. Le jour où quelqu'un corrige la durée
d'usage ou la date de mise en service — ce qui arrive, une immobilisation se saisit souvent avant
que la facture soit définitive — les lignes écrites resteraient sur l'ancien plan et personne ne le
verrait.

C'est le même principe que « en retard » ailleurs dans le produit : ce qui se déduit ne se stocke
pas.

## L'amortissement court de la mise en service

Pas de l'acquisition. Un climatiseur acheté en mars et posé en juin s'amortit à partir de **juin** :
c'est l'usage qui consomme le bien. Le formulaire porte les deux dates et le rappelle.

### Convention de prorata : 30/360

Jours réels sur une année de 360 jours, mois de 30 — la pratique courante du linéaire. Elle est
écrite dans le domaine (`FixedAsset.ElapsedDays`) plutôt que devinée.

> **À faire valider par un comptable avant tout usage fiscal.** Ce lot a implémenté une convention
> répandue ; il n'a pas vérifié qu'elle correspond à celle qu'exige l'administration algérienne
> pour chaque famille de biens.

**Un seul mode est livré : le linéaire.** Le dégressif dépend de coefficients par durée que ce lot
n'a pas vérifiés, et l'énumération ne déclare donc pas de valeur qu'elle ne sait pas calculer — une
valeur déclarée serait comprise comme disponible.

### La dernière annuité absorbe l'arrondi

Un plan qui laisse 0,01 DA non amorti ne se solde jamais. Le cumul de la dernière ligne tombe
**exactement** sur la valeur d'acquisition.

Exemple — 120 000 sur 3 ans, mis en service le 1ᵉʳ juillet 2026 :

| Exercice | Dotation | Cumul | V.N.C. |
|---|---:|---:|---:|
| 2026 | 20 000,00 | 20 000,00 | 100 000,00 |
| 2027 | 40 000,00 | 60 000,00 | 60 000,00 |
| 2028 | 40 000,00 | 100 000,00 | 20 000,00 |
| 2029 | 20 000,00 | 120 000,00 | 0,00 |

## La sortie arrête le plan

`Dispose(date, prix, motif, rebut)` — datée, parce que c'est cette date qui arrête le plan et fixe
la valeur nette comptable à comparer au prix de cession.

**Cession et mise au rebut ne se saisissent pas pareil** : un rebut ne rapporte rien, et le prix
doit alors être absent plutôt que zéro. Une cession à zéro dinar existe (don, reprise) et reste
acceptée ; seul le négatif est refusé.

## Valeur nette comptable « au jour d'aujourd'hui »

La liste affiche la V.N.C. du jour. **Elle change tous les jours sans qu'aucune écriture n'ait
lieu** — c'est la définition même du prorata temporis, et l'info-bulle le dit plutôt que de laisser
croire à une anomalie.

Les totaux du bandeau ne portent que sur les biens **en service** : additionner la valeur d'un bien
déjà cédé gonflerait l'actif d'un montant qui n'y est plus.

## Permissions

| Clé | Ce qu'elle ouvre |
|---|---|
| `maintenance.asset.read` | consulter le registre et les plans |
| `maintenance.asset.manage` | inscrire un bien, le céder, le mettre au rebut |

Le code identifie le bien **dans son unité** : deux hôtels du groupe peuvent numéroter leur premier
véhicule `VEH-001` sans se marcher dessus.

## Écran

Onglet 41. Registre à gauche, **plan d'amortissement à droite** : choisir un bien affiche son plan,
exercice par exercice. Le plan est redemandé au serveur à chaque sélection — jamais recalculé côté
client, une seconde implémentation du prorata finirait par diverger de celle du domaine.

## Tests

`tests/RaqmiSystem.Tests/FixedAssetTests.cs` — le prorata de la première année, le cumul qui tombe
exactement, la cession qui arrête le plan et fixe la V.N.C., le rebut qui refuse un prix, la durée
bornée et le code unique par unité.

## Reste à faire

1. **CASNOS** et **inventaire légal**, les deux autres tiers de l'ordre 23.4.
2. Amortissement dégressif, après vérification des coefficients réglementaires.
3. Génération de l'écriture de dotation — le jour où un module alimentera la comptabilité.
4. Rattachement à l'équipement du module 13 (Maintenance) : le même bien y existe souvent en double.
