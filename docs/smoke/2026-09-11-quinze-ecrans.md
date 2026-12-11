# Vérification d'ouverture — quinze écrans, 11 septembre 2026

**Ce document est une preuve de fumée manuelle**, pas un test automatisé. Il dit ce qui a été
ouvert, avec quelle version, et ce qui a été constaté à l'écran.

## Contexte

| | |
|---|---|
| Client | `src/RaqmiSystem.Desktop/bin/Release/net10.0-windows/RaqmiSystem.Desktop.exe`, compilé le 11/09 à 13 h 10 |
| API | `bin/Release/net10.0/RaqmiSystem.Api.exe`, même compilation, sur `http://localhost:5180` |
| Base | `raqmi_system` sur PostgreSQL 18, toutes migrations appliquées |
| Compte | `admin@raqmi.local`, rôle Administrateur système, périmètre « Tout le groupe » |

Le catalogue d'accueil affichait **50 modules disponibles sur 52**, ce qui confirme que le binaire
testé était bien celui du jour.

## Le défaut trouvé — et c'est le seul qui comptait

**Aucune permission ajoutée depuis le lot « modules autonomes » n'existait en base.** La table
`security.permissions` comptait 188 lignes ; il en manquait 38, dont :

`quality.complaint.*` · `document.file.*` · `notification.inbox.read` · `notification.alert.configure`
· `workspace.self.read` · `legal.police_register.*` · `legal.tourist_tax.*` · `finance.posting.*`

Conséquence : les écrans étaient **livrés, testés, migrés — et invisibles**. La barre latérale les
masquait, les onglets restaient désactivés, et rien ne le signalait.

**Cause.** Le semis de sécurité ne tourne PAS au démarrage de l'API : il est déclenché par
`RaqmiSystem.Api.exe --seed-security`, qui sème puis s'arrête (`Program.cs`). Personne ne l'avait
lancé depuis que ces modules ajoutaient des clés.

**Correction.** Semis exécuté le 11/09 : **188 → 226 permissions**, toutes rattachées aux rôles
système. Les écrans sont apparus immédiatement après reconnexion du client — un jeton émis avant le
semis ne porte pas les nouveaux claims.

> **À retenir pour chaque déploiement qui ajoute une permission : lancer `--seed-security`, puis
> reconnecter les clients.** Sans les deux, le module est invisible.

## Ce qui a été ouvert

Les quinze écrans jamais affichés depuis leur livraison. Chacun a été ouvert depuis la barre
latérale et observé en pleine fenêtre.

| Écran | Onglet | Constaté |
|---|---|---|
| Mon espace | 49 | en-tête nominatif, 4 indicateurs, 3 onglets, état vide correct, rappel « votre mot de passe doit être changé » |
| Mes alertes | 48 | bandeau « aucun courriel, aucun SMS », 3 onglets ; **Réglages affiche les 7 sources et leurs délais par défaut** (3, 1, 30, 21, 7, 2, 90 jours) |
| Gestion documentaire | 47 | recherche, dépôt, grille, 4 indicateurs dont « type incohérent » |
| Qualité & réclamations | 46 | 2 onglets, formulaire, file de travail, **panneau de pièces jointes** |
| Conformité hôtelière | 45 | 3 onglets, fiche de police, bandeau « aucune transmission automatique » |
| Alimentation comptable | 44 | 3 onglets, aperçu d'écriture, encart « brouillon » |
| Pipeline de prospection | 43 | entonnoir, ouverture d'affaire, motif de perte obligatoire |
| Contrats fournisseurs | 42 | portefeuille, préavis, **panneau de pièces jointes** |
| Immobilisations | 41 | registre, plan d'amortissement, bandeau « n'écrit aucune écriture comptable » |
| Journal des anomalies | 40 | file de travail, corriger/clôturer séparés, **panneau de pièces jointes** |
| Protection des données | 39 | registre des traitements, bandeau « n'exécute aucune purge » |
| Pointeuses & badgeuses | 38 | 3 onglets, parc de badgeuses, bandeau « ne constitue pas la matière du bulletin » |
| Décisions & instructions | 37 | rédaction, diffusion, accusés, **panneau de pièces jointes** |
| Veille juridique | 36 | bandeau « ne va chercher aucun texte », **panneau de pièces jointes** |
| PortMaster | 35 | 3 onglets, gabarit d'amarrage, plan du port |

## Ce qui a été confirmé au passage

1. **Le panneau de pièces jointes est bien posé dans les cinq écrans métier** (anomalies,
   réclamations, contrats, instructions, veille) et s'affiche avec ses colonnes et ses trois
   boutons. L'intégration de la GED est visuellement vérifiée.
2. **Les bandeaux de limite sont lisibles à l'écran**, pas seulement dans les fiches : « aucune
   transmission automatique », « n'exécute aucune purge », « ne va chercher aucun texte »,
   « n'écrit aucune écriture comptable ».
3. **Les libellés français des énumérations sont tous résolus** — aucun nom technique anglais n'est
   apparu dans une grille.
4. Le fil d'Ariane, la barre latérale et l'onglet affiché restent synchronisés à chaque navigation.

## Ce que cette vérification NE prouve pas

- **Aucun écran n'a été exercé avec des données.** Tous étaient en état vide : rien n'a été créé,
  modifié ni supprimé. Le rendu des grilles peuplées, des pastilles d'état et des totaux **n'est pas
  vérifié**.
- **Aucun geste d'écriture n'a été déclenché.** Les boutons ont été vus, pas cliqués.
- **Ce n'est pas un test automatisé** : il ne se rejouera pas tout seul à la prochaine régression.
  Les champs `productionReady.e2e` et `productionReady.postgresqlCi` restent vides à dessein.
- **Un seul profil a été utilisé.** C'est ce qui disqualifie cette vérification comme preuve de
  fumée au sens du dépôt.

## Pourquoi le champ `smoke` de screens.json reste vide

La passerelle exige un objet `{ validatedOn, build, profiles }` avec **au moins deux profils —
administrateur ET restreint** (`tools/check-module-readiness.ps1`, ligne 388).

Cette exigence est juste, et l'incident ci-dessus le démontre : un administrateur voit tout, et
c'est précisément pour un profil restreint qu'un écran se casse. Une vérification faite au seul
compte admin aurait manqué le défaut de permissions si celui-ci n'avait touché qu'un rôle.

**Je n'ai pas fait la seconde passe** : elle demande un compte restreint dont je n'ai pas les
identifiants, et créer un compte ou saisir un mot de passe ne m'appartient pas. Le champ `smoke`
reste donc `null` pour les quinze écrans — la vérification a eu lieu, elle ne vaut pas preuve.
