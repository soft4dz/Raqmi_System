# IRG sur salaires : contrôle du calcul (P1-4)

Note destinée à l'expert-comptable. Elle décrit la règle que le module **RH & paie** applique
depuis décembre 2026, la justifie par ses sources, la déroule sur des bulletins chiffrés et liste
les points à valider. Rien ici n'a été validé par un professionnel : c'est l'objet de la note.

## 1. Constat : le calcul d'origine était faux

Le moteur repris de l'ancien système (Hotel Metrics Pro) calculait :

```
base IRG = brut - CNAS 9 % - 40 000 DA - 1 000 DA par enfant à charge
IRG      = barème 23 % jusqu'à 30 000, 27 % jusqu'à 120 000, 33 % au-delà, dès le premier dinar
```

Aucune de ces règles ne figure à l'article 104 du CIDTA. Les écarts sont importants dans les deux
sens : pour un brut de 60 000 DA sans enfant, l'ancien calcul retenait 3 358 DA d'IRG au lieu de
7 042 DA. Le salarié percevait 3 684 DA de trop chaque mois, et l'employeur sous-déclarait
d'autant la retenue à la source.

## 2. La règle appliquée

Source : article 104 du Code des impôts directs et taxes assimilées (CIDTA), dans sa rédaction
issue de la loi n° 21-16 du 30 décembre 2021 portant loi de finances pour 2022, applicable aux
salaires depuis janvier 2022. Les sources consultées n'indiquent aucune modification de la partie
« salaires » par les lois de finances 2023 à 2026.

Pour un mois de paie :

1. **Revenu imposable** R = brut imposable − cotisation salariale CNAS (9 %), **arrondi à la
   dizaine de dinars inférieure**.
2. **Exonération** : si R ≤ 30 000 DA, IRG = 0.
3. **Barème mensuel** (le barème annuel divisé par douze) :

   | Tranche de R (DA/mois) | Taux |
   |---|---|
   | jusqu'à 20 000 | 0 % |
   | 20 001 à 40 000 | 23 % |
   | 40 001 à 80 000 | 27 % |
   | 80 001 à 160 000 | 30 % |
   | 160 001 à 320 000 | 33 % |
   | au-delà de 320 000 | 35 % |

4. **Abattement sur l'impôt** (et non sur la base) : 40 % de l'IRG du barème, au moins
   1 000 DA, au plus 1 500 DA par mois (12 000 / 18 000 DA par an), et jamais plus que l'impôt.
5. **Lissage, régime général** : si 30 000 < R < 35 000,
   IRG = (IRG après abattement) × 137/51 − 27 925/8.
6. **Lissage, régime particulier** — travailleurs handicapés moteurs, mentaux, non-voyants ou
   sourds-muets, et retraités du régime général : si 30 000 < R < 42 500,
   IRG = (IRG après abattement) × 93/61 − 81 213/41. Ce lissage **remplace** celui du régime
   général (les deux ne se cumulent pas). Le salarié concerné est repéré par la case
   « régime particulier IRG » de sa fiche (`employees.irg_special_regime`).
7. Chaque étape publiée est arrondie au centime (arrondi commercial) ; un IRG lissé négatif est
   ramené à zéro.

Toutes ces valeurs sont des **paramètres** du jeu de paie versionné par période
(`hr.payroll_parameter_sets`, migration `20261211000300_PayrollIrg`), pas des constantes du code :
corriger une valeur est une saisie, pas un développement. Le code ne fixe que la forme du calcul
(`AlgerianPayrollEngine.ComputeIncomeTax`, `IncomeTaxRules`). Les fractions de lissage sont
stockées avec 12 décimales (multiplicateurs) et 6 décimales (déductions), ce qui ne change aucun
résultat au centime.

## 3. Exemples chiffrés

Bulletins mensuels ordinaires : base contractuelle, 173,33 h, sans prime ni absence. Chaque ligne
est un test automatisé (`tests/RaqmiSystem.Tests/AlgerianIrgFinanceAct2022Tests.cs`).

| Brut | CNAS 9 % | R | IRG barème | Abattement | Lissage | IRG retenu | Net à payer |
|---:|---:|---:|---:|---:|---|---:|---:|
| 30 000,00 | 2 700,00 | 27 300 | — | — | exonéré | 0,00 | 27 300,00 |
| 33 000,00 | 2 970,00 | 30 030 | 2 306,90 | 1 000,00 (plancher) | général | 20,07 | 30 009,93 |
| 35 000,00 | 3 150,00 | 31 850 | 2 725,50 | 1 090,20 | général | 902,24 | 30 947,76 |
| 40 000,00 | 3 600,00 | 36 400 | 3 772,00 | 1 500,00 (plafond) | — | 2 272,00 | 34 128,00 |
| 41 111,00 | 3 699,99 | 37 410 ¹ | 4 004,30 | 1 500,00 | — | 2 504,30 | 34 906,71 |
| 60 000,00 | 5 400,00 | 54 600 | 8 542,00 | 1 500,00 | — | 7 042,00 | 47 558,00 |
| 100 000,00 | 9 000,00 | 91 000 | 18 700,00 | 1 500,00 | — | 17 200,00 | 73 800,00 |
| 400 000,00 | 36 000,00 | 364 000 | 107 600,00 | 1 500,00 | — | 106 100,00 | 257 900,00 |

¹ 41 111 − 3 699,99 = 37 411,01, ramené à 37 410.

Détail de deux lignes :

- **35 000 DA brut.** R = 35 000 − 3 150 = 31 850. Barème : (31 850 − 20 000) × 23 % = 2 725,50.
  Abattement : 40 % = 1 090,20, compris entre 1 000 et 1 500. IRG après abattement : 1 635,30.
  R est sous 35 000, donc lissage : 1 635,30 × 137/51 − 3 490,625 = 4 392,8647 − 3 490,625
  = **902,24 DA**.
- **33 000 DA brut.** R = 30 030. Barème : 10 030 × 23 % = 2 306,90. 40 % = 922,76, relevé au
  plancher de 1 000. IRG après abattement : 1 306,90. Lissage : 1 306,90 × 137/51 − 3 490,625
  = **20,07 DA**.

Régime particulier (travailleur handicapé ou retraité) :

| Brut | R | IRG après abattement | IRG régime général | IRG régime particulier |
|---:|---:|---:|---:|---:|
| 35 000,00 | 31 850 | 1 635,30 | 902,24 | 512,36 |
| 45 000,00 | 40 950 | 3 356,50 | 3 356,50 (non lissé) | 3 136,48 |
| 50 000,00 | 45 500 | 4 585,00 | 4 585,00 | 4 585,00 (au-delà de 42 500) |

45 000 DA : 3 356,50 × 93/61 − 81 213/41 = 5 117,2869 − 1 980,8049 = **3 136,48 DA**.

Les tests vérifient aussi que l'IRG ne baisse jamais quand R augmente, de 29 000 à 50 000 DA par
pas de 10 DA, dans les deux régimes, et que les lissages rejoignent le barème à leur borne
(34 990 → 35 000 : 2 066,26 → 2 070,00).

## 4. Questions à valider

Chaque point est paramétrable ; la valeur indiquée est celle du jeu livré.

1. **Abattement sur l'impôt.** Confirmez-vous que l'abattement de 40 % (1 000 à 1 500 DA/mois)
   porte sur l'IRG du barème et non sur la base, et qu'aucun abattement pour enfant à charge ne
   s'applique aux salaires ? *(jeu livré : oui ; ancien moteur : abattement de 40 000 DA + 1 000 DA
   par enfant sur la base)*
2. **Seuil d'exonération.** Les 30 000 DA se comparent-ils au revenu imposable R (brut − CNAS),
   comme ici, ou au brut ? Le seuil est-il inclusif (R = 30 000 exonéré) ?
3. **Bornes du lissage.** 35 000 et 42 500 sont-elles exclues (« inférieur à »), comme ici, ou
   incluses ? À R = 35 000 exactement, l'écart est de 0,04 DA (2 069,96 lissé contre 2 070,00).
4. **Arrondis.** (a) R est-il bien arrondi à la dizaine de dinars inférieure, comme dans les
   barèmes mensuels de retenue à la source ? (paramètre `irg_base_rounding_step` = 10 ; 0 le
   désactive). (b) L'IRG retenu doit-il être arrondi au dinar (ou à la dizaine) plutôt qu'au
   centime ? (non paramétré : centime aujourd'hui.)
5. **Ordre abattement → lissage.** Le lissage s'applique-t-il à l'IRG *après* l'abattement de
   40 %, plancher de 1 000 DA compris (cas 30 000 < R < 30 870) ?
6. **Régime particulier.** (a) Pour un retraité du régime général qui reprend un emploi salarié,
   le lissage jusqu'à 42 500 DA s'applique-t-il à son **salaire**, ou seulement à sa pension ?
   (b) Quelles pièces justificatives exiger avant de cocher la case (carte d'handicapé, titre de
   pension) ? (c) Faut-il dater ce régime (début / fin) plutôt qu'une simple case ?
7. **Primes et rappels.** Le moteur impose toutes les primes du mois au barème avec le salaire.
   Les primes versées à une périodicité autre que mensuelle (primes de rendement trimestrielles,
   rappels) relèvent-elles d'une retenue distincte au taux forfaitaire ? Si oui, il faut un type
   de prime « non mensuelle » : **non traité ici**.
8. **Jeux antérieurs.** Une base qui contient déjà un jeu saisi selon l'ancienne règle le garde
   (la migration met les nouvelles règles à 0 pour ne pas changer les bulletins déjà produits).
   Faut-il régulariser des périodes déjà payées, et à partir de quand appliquer le nouveau jeu ?
9. **Hors IRG, mais à vérifier au même moment.** (a) Le jeu livré ajoute aux 26 % de CNAS
   patronale 1,25 % d'accident du travail et 1,5 % d'assurance chômage : ces deux taux ne
   sont-ils pas déjà compris dans les 26 % ? (b) Le SNMG de 20 000 DA est-il toujours le
   montant en vigueur ?

## 5. Ce que la correction ne couvre pas

- Pas de case « régime particulier IRG » dans l'écran RH : le champ est exposé par l'API
  (`IrgSpecialRegime` sur la création et la mise à jour d'un salarié ; absent de la mise à jour,
  il garde sa valeur) mais pas encore dans le client WPF.
- Pas d'écran de saisie des jeux de paramètres : un nouveau jeu se crée par l'API
  `POST /api/v1/hr/payroll/parameters`, qui exige désormais le bloc `IncomeTaxRules` (des zéros
  le désactivent explicitement).
- Le bulletin enregistré garde la base et le montant de l'IRG ; le détail (IRG du barème,
  abattement, lissage) est calculé mais pas encore stocké ni imprimé.

## Sources

- CIDTA, article 104, rédaction de la loi n° 21-16 du 30 décembre 2021 portant loi de finances
  pour 2022 — texte officiel à consulter sur le site de la DGI (mfdgi.gov.dz) ; il n'a pas été lu
  directement pour cette note, d'où la question 1.
- Algérie360, « IRG sur les salaires : jusqu'à 30 000 DA exonérés, les abattements de la DGI
  expliqués » — exonération, abattement 40 % borné, formules de lissage :
  <https://www.algerie360.com/irg-salaires-exoneration-30000-da-abattements/>
- Algérie360, « Salaires : la DGI dévoile le nouveau barème de l'IRG » :
  <https://www.algerie360.com/salaires-la-dgi-devoile-le-nouveau-bareme-de-lirg>
- El Moudjahid, « Impôt sur le revenu global (IRG) : le nouveau barème dévoilé » :
  <https://www.elmoudjahid.dz/fr/economie/impot-sur-le-revenu-global-irg-le-nouveau-bareme-devoile-176886>
- Radio Algérie, « Impôts : la DGI dévoile le nouveau barème de l'IRG applicable dès janvier » :
  <https://news.radioalgerie.dz/fr/node/3142>
- El Watan, « IRG-salariés : qu'est-il proposé dans le PLF pour 2022 » :
  <https://www.elwatan.com/edition/economie/irg-salaries-quest-il-propose-dans-le-plf-pour-2022-21-10-2021>
- Les Afriques, « Le barème de l'IRG 2026 en Algérie » (barème inchangé en 2026) :
  <https://lesafriques.com/2026/11/irg-algerie-2026-bareme-tranches-calcul/>
- Upgrowth, « Calcul du salaire net en Algérie en 2026 » (barème mensuel = barème annuel / 12) :
  <https://www.upgrowth.dz/calcul-salaire-net-algerie-2026>
