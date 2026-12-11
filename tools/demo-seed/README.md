# Jeu de demonstration Raqmi System

`seed-demo.ps1` remplit une base **vierge et dediee** avec les donnees d'un groupe hotelier
algerien fictif (quatre unites, clients, factures, sejours, stocks, paie, CRM, pilotage), afin
que les captures du guide utilisateur ne montrent aucun ecran vide.

Le script passe **uniquement par l'API HTTP** : les regles metier s'appliquent, le journal
d'audit se remplit avec de vrais acteurs, et le jeu ne peut contenir aucun etat que
l'application refuserait de produire. Il ne faut **jamais** le lancer sur une base de production.

## Prerequis

- Une base fraichement migree, avec le seed de securite (roles et compte administrateur).
- L'API demarree et joignable (par defaut `http://localhost:5180`, controle : `GET /health`).
- Windows PowerShell 5.1 ou PowerShell 7.

## Lancement

```powershell
.\tools\demo-seed\seed-demo.ps1 -AdminUser admin@demo.local -AdminPassword '...'
```

Parametres :

| Parametre | Role | Defaut |
|---|---|---|
| `-ApiBaseUrl` | Racine de l'API, sans `/api/v1` | `http://localhost:5180` |
| `-AdminUser` | Compte administrateur existant | obligatoire |
| `-AdminPassword` | Son mot de passe | obligatoire |
| `-DemoPassword` | Mot de passe donne aux comptes de demonstration crees (12 caracteres minimum) | `Demo-Raqmi-2026!` |

Les etapes sont dans `parts/` et s'executent dans l'ordre de leur numero (socle, finance,
hebergement, logistique, RH, relation client, pilotage). Les tirages aleatoires sont a graine
fixe : deux executions le meme jour sur deux bases vierges donnent les memes montants. Les dates
sont relatives au jour de l'execution.

## Lire le resultat

La derniere ligne resume la campagne : `Termine : N appels API, M en erreur`. Chaque refus de
l'API est affiche en avertissement, sous la forme `METHODE /chemin -> erreur {corps de la
reponse}`.

Sur une base vierge, un seul refus est attendu sur un poste de developpement :
`POST /maintenance/backups/trigger`, tant que `RAQMI_BACKUP_DIR` n'est pas configure (voir
`docs/deployment-onpremise.md`). Tout autre refus signale un ecart entre le jeu et les regles
metier du moment : c'est le jeu qu'il faut corriger, pas la regle.

### Option `RAQMI_SEED_SHOW_QUIET`

Beaucoup d'appels sont passes en `-Quiet` : leurs refus sont comptes dans le total mais pas
affiches, pour garder une sortie lisible. Pour diagnostiquer le jeu, affichez-les aussi :

```powershell
$env:RAQMI_SEED_SHOW_QUIET = '1'
.\tools\demo-seed\seed-demo.ps1 -AdminUser admin@demo.local -AdminPassword '...' *>&1 |
    Out-File -Encoding utf8 seed-full.log
Remove-Item Env:RAQMI_SEED_SHOW_QUIET
```

Les refus sont alors les lignes du journal qui contiennent ` -> `.

## Limites voulues par les regles metier

- **Sejours termines** : une arrivee ne s'enregistre plus une fois la date de depart passee. Les
  sejours "termines" du jeu sont donc des departs du jour (arrivee dans les jours precedents,
  depart a la date d'execution), soldes puis enregistres au depart.
- **Comptabilite** : une ecriture ne se comptabilise que dans une periode ouverte ; le jeu ouvre
  l'exercice civil courant (et le precedent en debut d'annee) avec ses periodes mensuelles.
- **Paie** : le jeu de parametres porte le bareme IRG de l'article 104 du CIDTA et ses regles
  (abattement, exoneration, lissages), exigees par l'API (voir `docs/modules/paie-irg-controle.md`).
- **Sejours passes du carnet** : pour le mix segments / canaux du cockpit du PDG, chaque chambre
  recoit des sejours sur les 40 derniers jours et un carnet sur les 45 prochains, autour de son
  scenario et sans chevauchement. Les sejours passes restent **confirmes** (l'arrivee ne
  s'enregistre plus apres coup) : ils comptent comme nuits vendues.

## Ce que le jeu prepare pour le cockpit du PDG

Le haut du tableau de bord PDG (cockpit) lit des donnees que les autres ecrans n'exigent pas :

| Bloc du cockpit | Donnees du jeu |
|---|---|
| Traits gris (N-1) du CA et du RevPAR | recettes validees des deux mois civils correspondants de l'an dernier (environ 8 % sous l'annee) |
| GOPPAR | rattachement des comptes de la bibliotheque KPI (70 produits ; 601, 607, 63 departementales ; 61, 62 non reparties ; 68 dotations), objectif GOPPAR du groupe 8 000 DA, et, sur quatre mois, ventes, achats, paie et reglements comptabilises (marge voisine de 45 %) |
| Tresorerie en jours | une remontee (ou avance) de tresorerie au siege (compte 455000) cale la banque sur environ 42 jours de charges : sous le seuil de 60 jours, la carte est ambre |
| Mix segments et canaux, deja reserve | segments (LOISIRS, AFFAIRES, GROUPES, INSTITUTIONNEL) et canaux (DIRECT, TELEPHONE, BOOKING, EXPEDIA, AGENCE) sur toutes les reservations ; options dans le carnet a venir |
| Decisions | deux ordres de paiement en brouillon au-dessus de 1 M DA, demandes de validation en cours, budget BEJ-CAP en brouillon, journees non cloturees |

Le *rythme de reservation* reste « — » : toutes les reservations sont creees le jour du jeu, il
n'existe donc pas de livres d'il y a un an a comparer.
