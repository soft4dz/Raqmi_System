# Hotel Metrics : inventaire des tableaux de bord (web PHP et desktop Electron) et comparaison avec Raqmi System

> Document d'aide à la décision : qu'est-ce qu'on porte de l'ancien produit dans Raqmi ?
> Rédigé le 11/12/2026 à partir d'une lecture **complète** des sources (lecture seule) :
>
> - **Web** : `scratchpad/hm/web` (PHP 8 + PDO MySQL, Tailwind en CDN, Chart.js en CDN). Chemins
>   ci-dessous relatifs à ce dossier, sous la forme `fichier:ligne`.
> - **Desktop** : `scratchpad/hm/desktop` (Electron + React + Vite + Tailwind + Recharts), HEAD
>   `c3a5795` du 24/08/2026. Chemins relatifs à ce dossier.
> - **Raqmi** : ce dépôt (`docs/modules/pilotage.md`, `docs/modules/bibliotheque-kpi.md`,
>   `src/RaqmiSystem.Desktop/...`).
>
> Aucune ligne de données du dump SQL n'est reprise ici ; seul le schéma a servi.
>
> **Remarque d'identité.** Le dépôt « desktop » est en réalité l'**ancêtre Electron de Raqmi** : son
> pied de PDF dit « Document de synthese interne — Raqmi System » (`electron/services/export.service.ts:284-346`),
> il contient `docs/DESIGN_SYSTEM_RAQMI.md` et la même palette navy/turquoise que Raqmi WPF. Le produit
> « Hotel Metrics Pro » au sens strict est la **plateforme web PHP**. Les deux sont inventoriés.

---

## Sommaire

1. [Socle commun web : modèle de données, rôles, design](#1-socle-commun-web)
2. [Web : Tableau de bord PDG (`pdg/dashboard.php`)](#2-web--tableau-de-bord-pdg)
3. [Web : Dashboard admin / DEC « Vue consolidée des performances » (`admin/dashboard.php`)](#3-web--dashboard-admin--dec)
4. [Web : Dashboard unité hôtelière (`hotel/dashboard.php`)](#4-web--dashboard-unité)
5. [Web : Dashboard Port de plaisance (`port/dashboard.php`)](#5-web--dashboard-port-de-plaisance)
6. [Web : Accueil, Objectifs, Rapports, Exports](#6-web--accueil-objectifs-rapports-exports)
7. [Web : défauts de calcul relevés](#7-web--défauts-de-calcul-relevés)
8. [Desktop : socle, design system, animations](#8-desktop--socle-commun)
9. [Desktop : écrans de tableau de bord](#9-desktop--écrans)
10. [Desktop : maquettes vs implémentation, défauts](#10-desktop--maquettes-et-défauts)
11. [Comparaison avec Raqmi System](#11-comparaison-avec-raqmi-system)

---

## 1. Socle commun web

### 1.1 Modèle de données utile aux tableaux de bord (schéma de `hotel_metrics_pro (21).sql`)

| Table | Colonnes utiles | Sens |
|---|---|---|
| `hotels` (l.2496) | `nom`, `capacite_chambres`, `capacite_nuitees`, `capacite_couverts`, `actif` | Unités et capacités (dénominateurs des taux) |
| `revenues` (l.3171) | `hotel_id`, `date`, `total`, `encaissement_ht`, `chambres`, `nuitees`, `couverts` | **Déclaration journalière du CA** (en-tête) : une ligne par unité et par jour, avec l'encaissement HT et les volumes |
| `revenue_details` (l.4817) | `revenue_id`, `rubrique_id`, `montant` | Ventilation du CA déclaré par rubrique |
| `rubriques` (l.9869) / `rubrique_types` (l.9897) / `hotel_rubriques` (l.2525) | `nom`, `type_id` | Rubriques de CA ; les tableaux de bord les reconnaissent **par le nom** (`LIKE '%hébergement%'`, `'%restauration%'`, `'%denrées%'`, `'%boissons%'`, `'%amarrage%'`, `'%cabine%'`) |
| `objectifs` (l.2746) | `hotel_id`, `mois` (int), `annee`, `objectif_hebergement/_restauration/_boissons/_autres`, `capacite_chambres`, `chambres_vendues`, `taux_occupation_chambres`, `capacite_nuitees`, `nuitees_vendues`, `taux_frequentation_nuitees`, `capacite_restaurant`, `couverts_vendus`, `taux_frequentation_restaurant`, `prix_moyen_chambre`, `revenu_par_chambre_construite`, `prix_moyen_couvert`, `conso_hebergement/_restauration/_boissons/_autres` | Objectifs **mensuels par unité** : CA par 4 familles + volumes + prix moyens + objectifs de consommation |
| `ca_mensuel_reference` (l.2357) | `hotel_id`, `annee`, `mois`, `ca_ht` | Historique mensuel de référence (N-1 importé, utilisé seulement si l'année courante est 2025) |
| `logs_connexions` (l.2643), `logs_actions` (l.2629) | `date_connexion`, `action_type`, `action_description`, `date_action` | Journaux affichés dans les dashboards |
| `alertes` (l.44) | `niveau` enum('info','avertissement','critique'), `est_resolue` | Table présente, **lue par aucun tableau de bord** |
| `port_emplacements` (l.2986) | `etat` enum('libre','occupe','reserve','maintenance'), `actif` | Port |
| `port_contrats` (l.2964) | `statut` enum('brouillon','actif','expire','resilie'), `date_debut`, `date_fin` | Port |
| `port_factures` (l.3007) | `statut` enum('brouillon','validee','annulee'), `montant_ttc` | Port |
| `port_ordres_versement` (l.3070) | `statut` enum('emis','verse','annule'), `date_echeance`, `montant` | Port (ODV) |
| `port_liste_attente` (l.3047) | `statut` enum('en_attente','propose','accepte','refuse','expire') | Port |
| `users` (l.9931) | `role` enum('admin','pdg','utilisateur_hotel'), `hotel_id` | Rôles |

**Point capital : `revenues` n'a aucun statut.** Il n'existe pas de circuit brouillon / soumis /
validé dans le web : **tout CA déclaré compte immédiatement** dans tous les tableaux de bord
(pas de filtre de statut dans aucune requête). Saisie : `ajax/save_revenue.php:18-29` (insère
`revenues` puis une ligne `revenue_details` par rubrique > 0).

### 1.2 Rôles et navigation

| Rôle (`users.role`) | Libellé accueil (`home.php:17-21`) | Tableau de bord (menu `includes/header.php:41-78`) |
|---|---|---|
| `admin` | « Administrateur » | « Dashboard » → `admin/dashboard.php` |
| `pdg` | « Président Directeur Général » | « Dashboard - PDG » → `pdg/dashboard.php` |
| `utilisateur_hotel` | « Utilisateur Hôtel » | « Dashboard » → `hotel/dashboard.php` |
| `directeur_port` (menu seulement, absent de l'enum) | — | « Port de plaisance » → `port/index.php` |

`port/dashboard.php:8` est ouvert à `admin`, `pdg`, `utilisateur_hotel`.

### 1.3 Design system web (commun à toutes les pages)

| Élément | Valeur exacte | Source |
|---|---|---|
| Framework CSS | Tailwind **CDN** (`https://cdn.tailwindcss.com`, version non épinglée = v3), `darkMode: 'class'`, `theme: { extend: {} }` (aucune couleur de marque) | `includes/header.php:88-94` |
| Icônes | Font Awesome **6.5.0** (cdnjs) dans les dashboards ; Lucide (`unpkg.com/lucide@latest`) dans `home.php` et `port/dashboard.php` ; beaucoup d'**emojis** dans les titres (📊 📍 🎯 💳 🚀 🛏️ 🌙 🍽️ ⚓) | `header.php:97-98`, `home.php:419`, `port/dashboard.php:406` |
| Graphiques | Chart.js **non versionné** (`https://cdn.jsdelivr.net/npm/chart.js` → v4 à ce jour) ; options d'animation **jamais surchargées** → défauts Chart.js v4 : **1000 ms, easing `easeOutQuart`** | `pdg/dashboard.php:921`, `admin/dashboard.php:1667`, `hotel/dashboard.php:278` |
| Police | Aucune déclarée → pile système Tailwind (`ui-sans-serif, system-ui, …`) ; corps `text-sm` | `header.php:101` |
| Fond d'application | `bg-slate-100` (#F1F5F9) ; sombre `dark:bg-slate-900` (#0F172A) / `dark:bg-slate-950` (#020617) | `header.php:101, 212, 270` |
| Couleur de marque | **cyan-600 #0891B2** (titre « Hôtel Metrics Pro », item de menu actif `bg-cyan-600 text-white shadow-md`, survol `hover:text-cyan-700`), + **indigo** (accueil, admin) | `header.php:132, 166, 187` |
| Avatar | `bg-gradient-to-br from-cyan-500 to-indigo-500` (#06B6D4 → #6366F1) | `header.php:254` |
| Sidebar | `w-72`, `shadow-2xl`, `transition-transform duration-300` (ouverture mobile), logos HTT/EGT, « EGT Sidi Fredj – Groupe HTT » | `header.php:113-153` |
| Pastille rôle | point `h-2 w-2 rounded-full bg-emerald-400 animate-pulse` | `header.php:144` |
| Mode sombre | Bouton lune, bascule la classe `dark` sur `<html>`, mémorisé dans `localStorage.theme` | `header.php:237-243, 283-294` |
| Pied | `bg-gray-200` « © {année} - Hôtel Metrics Pro » | `includes/footer.php:2-4` |
| Format monétaire | `number_format(x, 2, ',', ' ') . ' DA'` (ex. `1 234 567,89 DA`) ; axes Chart.js `value.toLocaleString('fr-FR') + ' DA'` | partout |

Rappel des hex Tailwind v3 utilisés par les tableaux de bord : blue-500 #3B82F6, blue-600 #2563EB,
blue-700 #1D4ED8, gray-400 #9CA3AF, gray-200 #E5E7EB, amber-500 #F59E0B, amber-600 #D97706,
yellow-500 #EAB308, yellow-600 #CA8A04, emerald-500 #10B981, emerald-600 #059669, emerald-700 #047857,
green-500 #22C55E, green-600 #16A34A, red-500 #EF4444, red-600 #DC2626, indigo-500 #6366F1,
indigo-600 #4F46E5, indigo-700 #4338CA, violet-500 #8B5CF6, pink-400 #F472B6, pink-600 #DB2777,
sky-700 #0369A1, teal-700 #0F766E, rose-700 #BE123C, purple-700 #7E22CE.

---

## 2. Web : Tableau de bord PDG

Fichier `pdg/dashboard.php` (1020 lignes). Accès : rôle `pdg` uniquement (l.7). Titre
« 📊 Tableau de Bord du PDG » (`text-3xl md:text-4xl font-bold text-gray-800`, l.614-616).
Public : PDG, lecture consolidée multi-hôtels.

### 2.1 Filtres (l.633-679, JS l.994-1018)

| Filtre | Valeurs | Défaut |
|---|---|---|
| « Type de filtre » | `-- Choisir --`, « Date précise », « Mois », « Période » | vide → **année civile en cours** (`YEAR(r.date) = YEAR(CURDATE())`, période 01/01 → 31/12) (l.72-76) |
| « Hôtel » | « Tous les hôtels » + liste | tous |
| Champs dynamiques (JS `toggleFilterFields`) | `input type=date name=date_precise` / `type=month name=mois` / deux dates `date_debut`, `date_fin` | — |
| Boutons | « Appliquer » (bleu `bg-blue-600 hover:bg-blue-700`), « Réinitialiser » (`bg-gray-300`) | — |

Carte de filtres : `bg-white dark:bg-slate-800 shadow-lg rounded-xl p-6 grid md:grid-cols-4 gap-6`.
Icônes de libellé : `fa-filter text-blue-600`, `fa-hotel text-purple-600`.

### 2.2 Cartes résumé (l.682-730)

Style commun : `bg-white dark:bg-slate-800 rounded-xl shadow-md p-5 border-t-4 border-{couleur}
hover:scale-[1.02] transition-transform duration-300` ; grille `sm:grid-cols-2 lg:grid-cols-4 gap-6`.

| Libellé exact | Formule implémentée | Format / couleur | Seuil |
|---|---|---|---|
| « Chiffre d'affaires » | `SUM(revenue_details.montant)` joint `revenues`, filtres hôtel + période (l.93-95) ; **aucun filtre de statut** | `2 décimales DA`, `text-2xl font-bold text-green-600`, bordure `border-green-500`, icône `fa-chart-line text-green-500` | — |
| « Objectif Global » | `SUM(objectif_hebergement + objectif_restauration + objectif_boissons + objectif_autres)` sur `annee = YEAR(CURDATE())` (+ hôtel) = **objectif annuel** quel que soit le filtre (l.137-149) | `text-yellow-600`, bordure `border-yellow-500`, icône `fa-bullseye` | — |
| sous-ligne « Taux de réalisation : » | `round(CA période / objectif annuel × 100, 2)` (l.151) | % | **≥ 70 → `text-green-600`, sinon `text-red-600`** (l.701) |
| « Encaissements cumulés » | `SUM(revenues.encaissement_ht)` mêmes filtres (l.98-100) | `text-emerald-600`, bordure `border-emerald-500`, icône `fa-hand-holding-usd` | — |
| sous-ligne « Taux d'encaissement : » | `round(encaissements / CA × 100, 2)` (l.101) | `text-emerald-700` | aucun |
| « Port de Plaisance » | somme sur toutes les unités de (rubriques `%amarrage%` + `%cabine%`) sur la période (l.502-521, 547, 727) | `text-indigo-600`, bordure `border-indigo-500`, icône `fa-anchor` | — |

Calculés mais **non affichés** : `revpar` (CA hébergement / (capacité chambres × jours)), `revpash`
(CA restauration / (capacité couverts × 4 h × jours)) (l.103-134), `objectif_selectionne`
(objectif proratisé à la période, l.156-256), `ecart_objectif`, `variation_n1` (sauf via alerte).

### 2.3 « 📍 Analyse par unité » (l.732-770)

Une carte par hôtel : `bg-white rounded-xl shadow-md p-6 border-t-4 border-blue-500
hover:scale-[1.02] transition-transform duration-300`, titre `text-xl font-bold text-blue-700`,
grille `sm:grid-cols-2 xl:grid-cols-3 gap-6`.

| Ligne (libellé exact) | Formule | Couleur |
|---|---|---|
| « 🎯 Objectif Annuel » | somme objectifs de l'année de l'hôtel (l.398-404) | `text-yellow-600` |
| « 🎯 Objectif à J-1 » | Σ jour par jour du 01/01 à la veille de `objectif_mensuel / nb_jours_du_mois` (l.431-451) = **objectif proratisé au jour** | `text-yellow-500` |
| « 📊 Chiffre d'affaires » | CA de l'année civile (l.411-418) | `text-blue-600` |
| « ✅ Taux Réalisation Annuel » | `CA / objectif annuel × 100` (1 déc.) | **≥ 70 vert `text-green-600` / sinon `text-red-600`** |
| « ✅ Taux Réalisation J-1 » | `CA / objectif à J-1 × 100` | idem |
| « 💰 Encaissements » | `SUM(encaissement_ht)` année | `text-emerald-600` |
| « 💳 Taux Encaissement » | `encaissement / CA × 100` | `text-emerald-700` |
| Détail : « 🛏️ Hébergement », « 🍽️ Denrées », « 🥤 Boissons », « 🎯 Autres » | Hébergement et Denrées : 01/01 → J-1 ; Boissons et Autres : année entière (l.455-499) | `text-xs` |
| « 📅 Dernière saisie : » | `MAX(revenues.date)` au format `d/m/Y`, sinon « Aucune » | `text-gray-500` |

### 2.4 Graphiques (Chart.js, l.921-992)

| Titre exact | Type | Séries / données | Couleurs | Options |
|---|---|---|---|---|
| « 📈 Évolution du CA (N / N-1 / Objectif) » (canvas `chartEvolution`, `height=250`) | **barres groupées** | « Année N » = CA mensuel de l'année courante, « Année N-1 », « Objectif » = objectifs mensuels (12 mois, `Jan…Déc`) — **tous hôtels**, le filtre hôtel n'est pas appliqué (l.329-357) | `#3B82F6`, `#9CA3AF`, `#F59E0B` | légende `bottom`, axe Y `toLocaleString('fr-FR') + ' DA'` |
| « 🍩 Répartition du CA par Rubrique » (`chartRubriques`) | **donut** `cutout: '70%'` | `SUM(montant)` par rubrique, **toutes périodes, tous hôtels** (l.360-365) | `['#3B82F6','#EF4444','#F59E0B','#10B981','#8B5CF6','#6366F1','#F472B6']` | légende `right` |
| « 💳 Taux d'Encaissement » (`chartEncaissement`, `height=200`, `max-w-[250px]`) | **donut-jauge** pleine (360°) `cutout '70%'` | [taux, 100 − taux], libellés « Encaissement », « Restant » | `#10B981`, `#E5E7EB` | légende masquée |
| « 🎯 Objectif vs Réalisé » (`chartObjectifRealise`) | **donut-jauge** `cutout '75%'` | [taux réalisation, 100 − taux], « Réalisé », « Reste » | `#2563EB`, `#E5E7EB` | légende masquée |
| « 🚀 Projection Annuelle » (`chartProjection`, `max-w-[400px]`) | barres 2 catégories | « Réalisé » = CA période, « Projection » | `#3B82F6`, `#F59E0B` | légende masquée, axe Y en DA |

Conteneurs : `bg-white dark:bg-slate-800 p-6 rounded-xl shadow-lg` (grands) et `p-4 rounded-xl shadow` (circulaires).

### 2.5 Cartes et listes sous les graphiques (l.837-916)

| Bloc | Contenu / formule |
|---|---|
| « Projection annuelle (linéaire) » | `CA période / (Σ CA N-1 des mois 1..mois courant / CA N-1 total)` → **projection saisonnalisée N-1** malgré le libellé « linéaire » (l.555-563) ; `text-xl font-bold text-blue-700` |
| « Délai moyen de saisie » | `AVG(DATEDIFF(NOW(), date))` sur **toutes** les déclarations (l.566) → en réalité âge moyen des saisies ; « {x} jours » |
| Alertes (`bg-red-100 border-l-4 border-red-600`, titre « ⚠️ Alertes détectées : ») | « CA en baisse ≥ 20% vs N-1 » si `variation_n1 < -20` (N-1 = même période décalée d'un an, l.260-289) ; « {n} hôtel(s) sans encaissement depuis 7 jours » = hôtels **sans aucune déclaration** depuis 7 jours (l.290-298) ; « Objectif non atteint (< 70%) » si taux de réalisation < 70 (l.300) |
| « Hôtels sans saisie hier » (`text-red-600`) | hôtels sans ligne `revenues` à la date d'hier (l.302-314) ; sinon « Tous les hôtels ont saisi leurs données. » |
| « Dernière saisie par unité » | tableau Unité / Dernière saisie (`MAX(date)`, sinon « Aucune saisie »), en-tête `bg-gray-200` |
| « Dernières connexions » | 5 dernières `logs_connexions` « 👤 nom – date » |
| « Dernières actions enregistrées » | 10 dernières `logs_actions` « **nom** – type : description (date) » |

### 2.6 Exports

Boutons en tête (l.619-630) : « Export Excel » (`bg-green-600 hover:bg-green-700`, `fa-file-excel`)
et « Export PDF » (`bg-red-600 hover:bg-red-700`, `fa-file-pdf`, `target=_blank`), qui transmettent la
query string. **Liens cassés** : ils pointent vers `pdg/export_excel.php` et `pdg/export_pdf.php`,
qui n'existent pas (le dossier `pdg/` ne contient que `dashboard.php`). Les exports réels sont dans
`admin/` (§6.4).

### 2.7 Animations et interactions

- `hover:scale-[1.02] transition-transform duration-300` sur les 4 cartes résumé et les cartes unité
  (easing Tailwind par défaut `cubic-bezier(0.4, 0, 0.2, 1)`).
- Graphiques : animation d'entrée par défaut Chart.js (1000 ms, `easeOutQuart`), info-bulles par
  défaut (pas de callback).
- Aucun count-up, aucun squelette, aucune modale, aucun drill-down, **aucun rafraîchissement
  automatique** (rechargement complet de page à chaque filtre, méthode GET).

---

## 3. Web : Dashboard admin / DEC

Fichier `admin/dashboard.php` (2115 lignes). Accès : rôles `admin` ou `hotel` (l.15) ; un profil
`hotel` est forcé sur son unité (l.25-29) — mais l'enum `users.role` ne contient pas `hotel`
(c'est `utilisateur_hotel`), donc en pratique **seul l'admin** y accède. Badge d'en-tête : « Hotel
Metrics Pro • Dashboard PDG » pour l'admin, « Dashboard Unité » sinon (l.989-996). Titre « Vue
consolidée des performances ». C'est le tableau de bord **le plus riche** du web.

### 3.1 Mise en page et style

- Fond page : `bg-gradient-to-br from-gray-50 via-white to-indigo-50` (#F9FAFB → #FFFFFF → #EEF2FF) (l.980).
- Conteneur `max-w-7xl 2xl:max-w-[1400px]`, `space-y-6 lg:space-y-8`.
- **Grille 2 colonnes** `lg:grid-cols-[280px,1fr]` : colonne latérale (contexte, filtres, alertes, activité) + contenu (l.1028).
- Sections : `bg-white/90 backdrop-blur rounded-2xl shadow-sm border border-gray-200 p-4` ; en-têtes
  de section avec pastille ronde `h-7 w-7 rounded-full bg-{c}-50 text-{c}-600` + icône FA.
- Pastille « live » : `h-2 w-2 rounded-full bg-green-500 animate-pulse` dans un badge
  `rounded-full bg-indigo-50 border-indigo-100 text-indigo-700` (l.993-996).
- Ligne de période : « Profil : **Admin** • 📅 Période : {début} → {fin} » + note `text-[11px]
  text-gray-400` « Les indicateurs "du jour" utilisent les données de la veille (J-1 : {date}), saisies en J. » (l.1001-1011).

### 3.2 Filtres (colonne latérale, l.1057-1133, JS l.2012-2082)

| Filtre | Valeurs | Défaut |
|---|---|---|
| « Hôtel » | admin : « Tous les hôtels » + liste ; profil unité : champ figé « Votre unité » | tous |
| « Type de période » | « Année en cours » (vide), « Date précise », « Mois », « Période », « Trimestre » (T1 (Jan - Mars) … T4 (Oct - Déc) + Année), « Semestre » (S1 (Jan - Juin), S2 (Juil - Déc) + Année) | « Année en cours » : période affichée 01/01 → aujourd'hui (l.136-139) |
| Boutons | « Appliquer » (`bg-blue-600 rounded-xl text-xs`), « Réinitialiser » (`bg-gray-100 border-gray-300`) | — |

Libellés de champs : `text-[11px] font-semibold text-gray-500 uppercase tracking-wide`.

### 3.3 Colonne latérale : contexte, alertes, activité

| Bloc | Contenu |
|---|---|
| « Contexte général » (icône `fa-info`, indigo) | « Nombre d'hôtels », « Utilisateurs actifs » (`COUNT(*) users`, sans filtre `actif`), « Rubriques paramétrées » ; mention « Filtre appliqué sur une seule unité. » ou « Vue consolidée sur l'ensemble des unités. » (l.1033-1055) |
| « Alertes critiques » (`bg-red-50 rounded-2xl border-red-200`, icône `fa-exclamation-triangle`) | « CA en baisse ≥ 20 % vs N-1 » ; « {n} hôtel(s) sans encaissement depuis 7 jours » ; « Objectif non atteint (< 70 % de réalisation) » (mêmes règles que PDG, l.556-567) ; bloc masqué si aucune alerte |
| « Activité récente » (`fa-history`) | « Dernières connexions » (5), « Dernières actions » (10, liste `max-h-32 overflow-y-auto`) |

### 3.4 « Indicateurs clés » (l.1194-1321)

Note de section : « Vue période + indicateurs "du jour" (J-1). »

**Ligne 1 : 4 cartes « période »**, style `bg-gradient-to-br from-white to-{c}-50 rounded-2xl border border-{c}-100 p-4`,
libellé `text-[11px] font-semibold text-gray-500 uppercase tracking-wide`, valeur `text-xl font-bold text-{c}-700`.

| Libellé exact | Formule | Couleur / seuil |
|---|---|---|
| « CA période sélectionnée » — « Cumul sur la période filtrée. » | `SUM(rd.montant)` filtres hôtel + période (l.160-167). **En « Année en cours » aucune clause de date n'est ajoutée** (l.136-139) → CA de **toutes les années** | emerald (dégradé `to-emerald-50`) |
| « Objectif période / année » | `objectif_selectionne` : date précise = objectif du mois / nb jours ; mois = objectif du mois ; période = Σ quotidien (objectif mensuel / jours du mois) ; trimestre = Σ 3 mois ; semestre = Σ 6 mois ; défaut = objectif annuel (l.234-377) | amber `text-amber-600` |
| sous-ligne « Taux de réalisation : » | `CA période / objectif **annuel**` (`$total_objectifs`, l.231) — **pas** l'objectif période affiché au-dessus | **≥ 70 `text-green-600` sinon `text-red-600`** |
| « Encaissements période » + « Taux d'encaissement : » | `SUM(encaissement_ht)` ; `enc / CA × 100` (2 déc.) | sky `text-sky-700` |
| « RevPAR (hébergement) » — « Revenu moyen par chambre disponible. » | `CA rubriques %hébergement% / (capacité chambres × jours de la période)` ; consolidé : Σ capacités de tous les hôtels (l.175-193) | indigo |

**Ligne 2 : 4 cartes « du jour (J-1) »** (J-1 = veille de la fin de période) :

| Libellé exact | Formule | Couleur |
|---|---|---|
| « CA du jour* » — « *Données de la veille (J-1 : {date}), saisie en J. » | CA à la date J-1 (l.432-445) | blue |
| « Encaissement du jour* » — « *Encaissements de J-1, correspondant au CA du jour. » | `SUM(encaissement_ht)` à J-1 | teal |
| « Occupation & fréquentation du jour* » → « {x}% occ. » + « Nuitées : {y}% • Restaurant : {z}% (objectifs J-1). » | **calculé depuis la table `objectifs`** : (chambres_vendues du mois / jours du mois) / capacité chambres ; idem nuitées / capacité chambres ; couverts / capacité couverts (l.468-504). Ce sont des **valeurs d'objectif**, pas du réalisé | rose |
| « Port de plaisance du jour* » — « Amarrage & cabines de J-1, assimilés au CA du jour. » | rubriques `%amarrage%` ou `%cabine%` à J-1 (l.506-521) | purple |

### 3.5 Taux annuels (l.1323-1348)

Trois cartes `bg-white rounded-2xl shadow-sm border-gray-200 p-4`, valeur `text-2xl font-bold` :

| Libellé exact | Formule | Couleur |
|---|---|---|
| « 🛏️ Taux d'occupation (global) » — « Chambres vendues vs capacité disponible (année). » | `SUM(objectifs.chambres_vendues de l'année) / (capacité chambres × jours de la période)` (l.379-390) — numérateur = **objectif annuel**, dénominateur = jours de la **période** | `text-indigo-600` |
| « 🌙 Fréquentation (nuitées) » — « Nuitées vendues (année). » | `SUM(objectifs.nuitees_vendues) / (capacité chambres × jours)` | `text-blue-600` |
| « 🍽️ Fréquentation (restaurant) » — « Couverts servis vs capacité restaurant (année). » | `SUM(objectifs.couverts_vendus) / (capacité couverts × jours)` | `text-pink-600` |

### 3.6 Graphiques (Chart.js, l.1667-1953)

Tous : `responsive: true`, `maintainAspectRatio: false`, conteneurs à hauteur fixe `h-64 sm:h-72 lg:h-80`
(256/288/320 px). Cadres `bg-white rounded-2xl shadow-sm border border-gray-200 p-5`.

| Titre exact (sous-titre) | Type | Données | Couleurs / options |
|---|---|---|---|
| « 📈 Évolution du CA (N / N-1 / Objectif) » (« Bars = N & N-1 • Ligne = objectif mensuel. »), `xl:col-span-2` | **mixte barres + ligne** | « Année N » (barres) : CA mensuel N filtré hôtel ; « Année N-1 » (barres) : si l'année courante = 2025, lu dans `ca_mensuel_reference`, sinon `revenues` ; « Objectif » (ligne) : objectifs mensuels **non filtrés par hôtel** (l.591-702) | N `#3B82F6`, N-1 `#9CA3AF`, `borderRadius: 6`, `maxBarThickness: 32` ; ligne `borderColor '#F59E0B'`, `borderWidth 2`, `tension 0.35`, `pointRadius 3`, `pointBackgroundColor '#F59E0B'`, `fill: false`. Légende `bottom` + légende HTML manuelle (pastilles `h-2 w-2 rounded-full bg-[#3B82F6]` « N », `bg-[#9CA3AF]` « N-1 », `bg-[#F59E0B]` « Obj »). Infobulle « {série}: {valeur fr-FR} DA ». Axe X `grid.display:false` ; Y `beginAtZero`, ticks « … DA » |
| « 🧩 Structure du CA par rubrique » (« Classement décroissant des rubriques (top down). ») | **barres horizontales triées** (`indexAxis: 'y'`) | CA par rubrique **toutes périodes, tous hôtels** (l.705-710), trié décroissant en JS (l.1758-1763) | `#6366F1`, `borderRadius 6`, `maxBarThickness 20`, légende masquée, Y sans grille |
| « 🏨 CA par unité (vue comparée) » (« Classement des établissements par CA (année en cours). ») | **classement en barres horizontales** | CA de l'année par hôtel (l.713-720), trié décroissant | `#10B981`, `borderRadius 6`, `maxBarThickness 26` |
| « 💳 Taux d'encaissement global » (« Encaissements / CA facturé sur la période. ») | **demi-donut / jauge 180°** : `rotation: -90°`, `circumference: 180°`, `cutout '70%'`, `borderWidth 0` | [taux, max(0,100 − taux)] | `#10B981` / `#E5E7EB` ; **valeur centrale en HTML superposé** (`absolute inset-0`) « Encaissement » + `text-lg font-bold text-emerald-600` ; conteneur `h-40 sm:h-44 lg:h-48 max-w-[260px]` |
| « 🎯 Réalisation de l'objectif » (« CA réalisé vs objectif sur la période. ») | **demi-donut / jauge 180°** identique | [taux réalisation, reste] | `#2563EB` / `#E5E7EB` ; centre « Réalisation » coloré **≥ 70 vert / sinon rouge** |
| « 🚀 Projection annuelle vs CA actuel » (« Estimation de fin d'année selon le rythme actuel. ») | barres 2 catégories | « CA réalisé » vs « Projection » | `#3B82F6`, `#F59E0B`, `borderRadius 6`, `maxBarThickness 40` ; légende texte « Réalisé : … • Projection : … » (`text-blue-600` / `text-amber-600`) |

**Mode sombre des graphiques** (l.1958-2007) : `applyThemeToCharts()` recolore légende, infobulles et
axes — texte `#E5E7EB` (sombre) / `#4B5563` (clair), grille `rgba(156,163,175,0.2)` / `rgba(156,163,175,0.3)` —
puis `chart.update('none')` (sans animation). Déclenché au chargement, par un `MutationObserver` sur
l'attribut `class` de `<html>` et par `matchMedia('(prefers-color-scheme: dark)')` (l.2087-2113).

### 3.7 Cartes « Projection annuelle (linéaire) » et « Délai moyen de saisie » (l.1475-1491)

Mêmes formules que le PDG (projection saisonnalisée sur la structure mensuelle N-1, l.937-945 ;
âge moyen des saisies, l.948-951). Style `text-xs uppercase tracking-wide` + `text-xl font-bold text-blue-700`.

### 3.8 « 📍 Analyse par unité » (l.1493-1615)

Cartes `bg-white rounded-2xl shadow-sm border-gray-200 p-5 hover:shadow-md hover:-translate-y-1 transition`
(lift de 4 px, 150 ms), grille `sm:grid-cols-2 2xl:grid-cols-3`. Lignes :

« 🎯 Objectif annuel » (« Non défini » si 0, `text-yellow-600`), « 🎯 Objectif à J-1 » (`text-yellow-500`),
« 📊 CA réalisé » (`text-blue-600`), « ✅ Réalisation annuelle » et « ✅ Réalisation à J-1 » (**≥ 70 %
vert, sinon rouge**), « 💰 Encaissements », « 💳 Taux d'encaissement » (emerald), « 🛏️ Taux d'occupation »
(`text-indigo-600`), « 🌙 Fréquentation nuitées » (`text-blue-600`), « 🍽️ Fréquentation restaurant »
(`text-pink-600`) — ces trois derniers depuis `objectifs` (volumes objectifs annuels / (capacité × jours
du 01/01 à J-1), l.748-775) —, puis détail « 🛏️ Hébergement », « 🍽️ Denrées », « 🥤 Boissons »,
« 🎯 Autres », « ⚓ Port de plaisance », et « 📅 Dernière saisie : ».

RevPAR et RevPASH par unité sont calculés (l.901-909) mais **non affichés**.

### 3.9 Listes de bas de page (l.1617-1657)

« Hôtels sans saisie hier » (`text-red-600`) et « Dernière saisie par unité » (tableau
`text-xs sm:text-sm`, en-tête `bg-gray-100`).

### 3.10 Exports

« Export Excel » (`rounded-xl bg-green-600`) → `admin/export_excel.php` ; « Export PDF »
(`rounded-xl bg-red-600`, nouvel onglet) → `admin/export_pdf.php` (§6.4).

### 3.11 Animations et interactions

| Effet | Code exact |
|---|---|
| Pastille « live » | `animate-pulse` Tailwind = `@keyframes pulse { 50% { opacity: .5 } }`, `2s cubic-bezier(0.4, 0, 0.6, 1) infinite` |
| Cartes unité | `hover:shadow-md hover:-translate-y-1 transition` (150 ms `cubic-bezier(0.4,0,0.2,1)`) |
| Panneaux latéraux | `bg-white/90 backdrop-blur` (verre dépoli) |
| Graphiques | animation d'entrée Chart.js par défaut (1000 ms `easeOutQuart`) ; recoloration thème sans animation (`update('none')`) |
| Filtres | champs injectés en JS selon le type de période (`toggleFilterFields`) |
| Absents | count-up, squelettes, modales, drill-down (aucun clic sur graphe/carte), rafraîchissement automatique |

---

## 4. Web : Dashboard unité

Fichier `hotel/dashboard.php` (306 lignes). Accès : `utilisateur_hotel` (l.6), unité de session.
Titre « 📊 Tableau de bord – Votre Unité » (`text-3xl font-bold text-blue-800`). Style sobre :
cartes `bg-white p-4 rounded shadow`.

### 4.1 Filtres (l.148-167)

Select « Année » (défaut) / « Mois » / « Jour » / « Période personnalisée » + champs `date`, `month`,
`du`, `au` (désactivés selon le choix). Défaut : 01/01 → 31/12 de l'année courante (l.15-17).

### 4.2 KPI

| Libellé exact | Formule | Couleur |
|---|---|---|
| « Chiffre d'affaires » | `SUM(rd.montant)` de l'unité sur la période (l.32-39) | `text-blue-700` |
| « Objectif » | `SUM(4 objectifs)` `WHERE mois BETWEEN 'AAAA-MM' AND 'AAAA-MM'` sur une colonne **entière** (l.42-48) → comparaison incohérente, résultat faux | `text-green-600` |
| « Taux de réalisation » | `CA / objectif × 100` | **≥ 70 vert, sinon rouge** (l.185) |
| « Encaissements » | `SUM(encaissement_ht)` | `text-amber-600` |
| « Taux d'encaissement » | `enc / CA × 100` | `text-emerald-600` |
| « Écart vs objectif » | `CA − objectif`, préfixe « + » | **≥ 0 vert / < 0 rouge** (l.208) |
| « Taux d'occupation chambres » : « Votre unité » / « Groupe (tous hôtels) » | `SUM(revenues.nuitees) / (capacité chambres × jours)` — unité vs groupe (l.77-112) : **seul endroit où le réalisé déclaré (`revenues.nuitees`) sert à l'occupation** | `text-blue-700` / `text-indigo-700` |
| « Taux de fréquentation restaurant » : unité / groupe | `SUM(revenues.couverts) / (capacité couverts × jours)` | idem |

Note « Période du {jj/mm/aaaa} au {jj/mm/aaaa} » sous les deux cartes.

### 4.3 Graphique et alerte

- « 📈 Évolution mensuelle du CA » : barres Chart.js `#3B82F6`, série « CA {année} », 12 mois, légende
  masquée, axe « … DA », `canvas height=100` (l.280-305).
- Alerte de saisie : si `MAX(date) ≠ aujourd'hui` → `bg-red-100 text-red-700` « ⚠️ Aucune saisie
  enregistrée aujourd'hui ({date}) », sinon `bg-green-100 text-green-700` « ✅ Saisie enregistrée
  aujourd'hui » ; puis « Dernière saisie : … » (l.259-273). (Contradictoire avec la règle « saisie en J des données J-1 ».)
- Pas d'export, pas d'animation hors défaut Chart.js.

---

## 5. Web : Dashboard Port de plaisance

Fichier `port/dashboard.php` (409 lignes). Accès : `admin`, `pdg`, `utilisateur_hotel` (l.8), sinon
403 « Accès interdit. ». Titre « Port de plaisance », sous-titre « Synthèse exploitation, contrats,
facturation, ordres de versement et liste d'attente. ». **Aucun filtre** : date du jour et mois en
cours (MTD). Seul écran web soigné en sombre (`dark:bg-slate-900/950` partout). Icônes **Lucide**.

Barre de liens : « Emplacements », « Clients », « Bateaux », « Contrats », « Facturation & ODV »
(primaire `bg-indigo-600`), « Liste d'attente » (l.198-217).

### 5.1 KPI (cartes `bg-white border-gray-200 rounded-xl p-4`, libellé `text-xs uppercase tracking-wider`, valeur `text-2xl font-extrabold`)

| Libellé exact | Formule | Sous-texte | Icône |
|---|---|---|---|
| « Occupation » | `occupes / total_actifs × 100` sur `port_emplacements` (`actif=1`, `etat='occupe'`) (l.38-51) ; format `x,x%` | « {n} occupés / {m} actifs » | `anchor` |
| « Emplacements libres » | `etat='libre'` actifs | « Disponibles immédiatement » | `map` |
| « Contrats actifs » | `port_contrats.statut='actif' AND date_debut ≤ aujourd'hui ≤ date_fin` | « Période couvrant aujourd'hui » | `file-signature` |
| « ODV émis (impayés) » | `COUNT`, `SUM(montant)` des ODV `statut='emis'` ; retard = échéance < aujourd'hui (l.79-100) | « Total: … · Retard: n (montant) » en **`text-red-600`** si retard > 0 | `alert-triangle` |

### 5.2 « Synthèse du mois (MTD) » et « Liste d'attente »

- « Encaissements » = `SUM(port_paiements.montant)` du mois (« Basé sur paiements enregistrés ») ;
  « Facturation » = `SUM(port_factures.montant_ttc)` validées du mois (« Factures validées ») (l.105-122).
- « Liste d'attente » : `COUNT` `statut='en_attente'` en `text-3xl`, bouton « Gérer la liste d'attente ».

### 5.3 Tableaux

- « Emplacements occupés (Top 10) » — « Contrats actifs couvrant aujourd'hui » : Empl. (code + bassin · quai), Client, Bateau, Fin ; tri par `date_fin ASC` (fins de contrat les plus proches en premier).
- « ODV en retard (Top 10) » — « ODV "émis" avec échéance dépassée » : ODV (+ « Facture: … »), Client, Échéance (**`text-red-600 font-semibold`**), Montant.
- Lignes `hover:bg-gray-50`, `divide-y divide-gray-100`. Pas de graphique, pas d'export.

---

## 6. Web : accueil, objectifs, rapports, exports

### 6.1 Accueil `home.php` (porte d'entrée des tableaux de bord)

- Bandeau : `bg-gradient-to-r from-indigo-600 via-indigo-500 to-indigo-600 text-white`
  (#4F46E5 → #6366F1 → #4F46E5), sombre `from-slate-900 via-slate-950`. « HOTEL METRICS PRO »
  `tracking-[0.25em]`, « Bienvenue, {nom} 👋 », sous-titre par rôle, pastilles « Profil : … »,
  « Accès sécurisé & journalisé », « Session du {date} » (l.70-105).
- « Actions rapides » par rôle (l.35-65) : admin « Dashboard global », « Saisie des revenus du jour »,
  « Historique par unité », « Rapports & exports », « Port de plaisance » ; PDG « Tableau de bord PDG »,
  « Rapports consolidés », « Objectifs & réalisations », « Synthèse Port » ; unité « Saisie du jour »,
  « Dashboard de l'unité », « Historique de l'unité », « Port de plaisance ».
- Composants : `moduleCard` = `rounded-xl p-5 shadow-sm hover:shadow-md hover:-translate-y-1 transition
  transform duration-200` + calque `bg-gradient-to-r from-indigo-50 via-transparent opacity-0
  group-hover:opacity-100 transition` (l.375-399) ; `quickAction` = `hover:-translate-y-0.5` + chevron (l.402-416).
  Une carte « Fréquentation & taux d'occupation » pointe vers `#` (non livrée, l.208-213).

### 6.2 Objectifs `hotel/objectifs.php` (consultation, admin/PDG/unité)

Filtres Hôtel (admin/PDG), Mois (« Tous » + Janvier…Décembre), Année (défaut année courante). Quatre tableaux :

| Tableau (couleur d'en-tête / pied) | Colonnes |
|---|---|
| « 📘 Objectifs Financiers » (`bg-indigo-100` / `bg-indigo-200`) | Hôtel, Mois, Année, Hébergement, Restauration, Boissons, Autres, **Total** (`text-indigo-700`), ligne « Totaux » |
| « 🏨 Capacités & Fréquentation » (`bg-green-100` / `bg-green-200`) | Cap. Chambres, Vendues, **Taux Occup. %** = `chambres_vendues / (capacité × jours du mois)` ; Cap. Nuitées, Vendues, **Taux Fréq. Nuitées %** ; Cap. Couverts, Vendus, **Taux Fréq. Couverts %** (l.102-107) |
| « 🧾 Objectifs de Consommation » (`bg-red-100`) | Conso Héb., Conso Rest., Conso Boissons, Conso Autres (`text-red-600`) |
| « 📐 Ratios et Indicateurs » (`bg-yellow-100`, pied « Moyennes ») | Prix Moyen Chambre, Rev/Ch. Construite, Prix Moyen Couvert (moyennes simples) |

Saisie (`modules/objectifs/objectifs.php`) : formulaire en 4 blocs « Objectifs Financiers (en DA) »,
« Objectifs Quantitatifs », « Prix Moyens », « Objectifs de Consommation » ; taux calculés en direct en
JS `calculerTaux()` = `(val / cap × 100).toFixed(2)` sur `input` (l.241-258).

### 6.3 Rapports `admin/rapports.php`

Dix rapports tabulaires (l.6-17) : « Chiffre d'affaires par hôtel », « Objectif vs Réalisé », « Taux
d'encaissement », « RevPAR (Hébergement) » (`CA héb. / (capacité × jours distincts saisis)`),
« RevPASH (Restauration) » (`CA rest. / (couverts × 4 × jours distincts)`), « Répartition CA par
Rubrique », « Comparatif Année N / N-1 », « Alertes Réalisation < 70% » (`HAVING realise < objectif * 0.7`),
« Alertes Baisse CA > 20% » (`HAVING ca_n < ca_n1 * 0.8`), « Journalisation des actions ». Périodes :
Mois / Trimestre (`AAAA-T1…T4`) / Semestre (`AAAA-S1/S2`) / Année (6 dernières). Rendu : tableau générique
(en-têtes = noms de colonnes SQL), bouton « Générer » `bg-indigo-600`. Pas d'export.

### 6.4 Exports

**PDF `admin/export_pdf.php`** (FPDF/FPDI, A4 **paysage**, marges 10 mm) — « design PDG » :

- Palette (RVB, l.497-503) : primaire `[22,63,126]` (#163F7E), secondaire indigo `[79,70,229]` (#4F46E5),
  gris clair `[243,244,246]` (#F3F4F6), accent vert `[16,185,129]` (#10B981), orange `[245,158,11]`
  (#F59E0B), rouge `[239,68,68]` (#EF4444). Police Arial.
- **Page 1** : logo EGT, filet primaire 0,6 mm, titre « Rapport quotidien des performances consolidées »
  (16 gras), « Situation arrêtée au {J-1} (J-1) », « Périmètre : … », note italique 8 pt ; puis :
  1. « 1. Indicateurs clés – Cumul du 01/01 au J-1 » : 4 cartes 68×22 mm — « CA cumulé 01/01 → J-1 »
     (fond #ECFDF5), « Objectif annuel & réalisation » (fond #FFFBEB, réalisation verte si ≥ 70 %,
     rouge sinon), « Encaissements cumulés » + taux (fond #EFF6FF), « RevPAR global (hébergement) » (fond #EEF2FF).
  2. « 2. Indicateurs du jour (données J-1 : …) » : CA du jour, Encaissement du jour, « Occupation &
     fréquentation (J-1) » (TO / Nuitées / Restaurant, depuis les objectifs), « Port de plaisance (J-1) ».
  3. « 3. Fréquentation annuelle ({année}) » : 3 mini-cartes 60×18 mm (occupation, nuitées, restaurant).
  4. « 4. Objectifs, projection & qualité de la saisie » : tableau Réalisation annuelle / Projection CA
     annuel (**linéaire** : `CA cumulé / jour de l'année × 365|366`, l.374-378 — différente de l'écran) /
     Délai moyen de saisie, + phrase « La réalisation globale est jugée satisfaisante par rapport à la
     trajectoire cible. » (≥ 70 %) ou « … est en retard par rapport à la trajectoire cible. ».
  5. « 5. Alertes synthétiques » (ou « Aucune alerte critique détectée sur la période analysée. »).
  6. « 6. Synthèse par unité – jour J-1 » : Unité / CA J-1 (DA) / Enc. J-1 (DA) / Taux enc.
  Pied « Rapport généré par Hotel Metrics Pro - {date heure} - Page 1/2 ».
- **Page 2** : « Suivi quotidien du mois en cours par unité » : **matrice jour × unité** (colonne Date
  16 mm + pour chaque hôtel deux colonnes « CA » / « Enc. »), en-tête sur deux lignes, nom d'hôtel
  tronqué à 10 caractères, lignes zébrées (#FCFCFC / #F5F5F5), police 7, reprise d'en-tête en cas de saut de page.
- Fichier `rapport_performances_AAAAMMJJ_HHMMSS.pdf`, affiché en ligne.

**Excel `admin/export_excel.php`** : faux XLS (tableau HTML, `application/vnd.ms-excel`), année entière :
« Journée du » puis, pour chaque hôtel, « Chiffre d'affaires » / « Encaissement », et « TOTAL » en gras ;
fichier `rapport_journalier_AAAAMMJJ_HHMMSS.xls`.

---

## 7. Web : défauts de calcul relevés

À ne **pas** reproduire lors d'un portage :

1. **Pas de statut de validation** des déclarations : tout CA saisi est compté (§1.1).
2. **Occupation / fréquentation calculées depuis les objectifs** (`objectifs.chambres_vendues`, etc.) dans
   l'admin et le PDF, pas depuis le réalisé (`revenues.chambres/nuitees/couverts`) (§3.4, §3.5).
3. **Taux de réalisation = CA période / objectif annuel** (PDG l.151, admin l.231) alors que l'objectif
   proratisé (`objectif_selectionne`) est calculé — et affiché dans l'admin. Le seuil 70 % est donc
   appliqué à un ratio incohérent sur toute période autre que l'année.
4. Admin, période par défaut : **aucun filtre de date** → « CA période » = CA de toutes les années.
5. Séries « Objectif » mensuelles et « CA par rubrique » **non filtrées par hôtel** / sans période.
6. Fenêtres hétérogènes dans les cartes unité (hébergement/denrées à J-1, boissons/autres année entière,
   port sur la période).
7. « Délai moyen de saisie » = âge moyen de toutes les saisies, pas un délai de saisie.
8. « Hôtels sans encaissement depuis 7 jours » = hôtels sans **déclaration** depuis 7 jours.
9. `hotel/dashboard.php` : objectif filtré par `mois BETWEEN 'AAAA-MM'` sur une colonne entière ;
   alerte « aucune saisie aujourd'hui » alors que la règle est « saisie en J des données de J-1 ».
10. `export_pdf.php` : `LEFT JOIN revenue_details` puis `SUM(r.encaissement_ht)` → encaissements
    **multipliés par le nombre de rubriques** ; emojis passés à `utf8_decode` → « ? » dans le PDF.
11. Liens d'export du PDG vers des fichiers inexistants ; `ca_mensuel_reference` codé en dur pour 2025.
12. `rapports.php` « Objectif vs Réalisé » : `DATE_FORMAT(o.mois, …)` sur un entier → objectif nul.
13. `ajax/save_revenue.php:26` insère une colonne `montant_ht` qui n'existe pas dans `revenue_details` (colonne `montant`).

---

## 8. Desktop : socle commun

Sources : `package.json`, `package-lock.json`, `tailwind.config.ts`, `src/styles/globals.css`,
`src/lib/chartTheme.ts`, `src/lib/formatters.ts`, `src/App.tsx`.

### 8.1 Bibliothèques

| Bibliothèque | Version (lock) | Usage |
|---|---|---|
| `recharts` | ^2.15.1 (**2.15.4**) | seule librairie de graphiques |
| `lucide-react` | ^0.475.0 | icônes |
| `tailwindcss` | ^3.4.17 | styles (+ `tailwindcss-animate` ^1.0.7 chargé, inutilisé dans les dashboards) |
| `@tanstack/react-query` | ^5.101.0 | données : `staleTime: 30_000`, `retry: 1`, `refetchOnWindowFocus: false`, **aucun `refetchInterval`** (`src/App.tsx:13-21`) |
| `exceljs` ^4.4.0 / `pdf-lib` ^1.17.1 | — | exports |
| `sonner` ^2.0.7 | — | toasts |
| framer-motion, count-up, chart.js | **absents** | (Chart.js 4.4.2 seulement dans la maquette `design/erp-preview.html`) |

### 8.2 Palette (variables HSL de `src/styles/globals.css:5-49` ; hex calculés)

| Variable | HSL | ≈ Hex | Rôle |
|---|---|---|---|
| `--background` | 210 29% 97% | #F5F7FA | fond |
| `--foreground` | 211 57% 11% | #0C1C2C | texte |
| `--card` | 0 0% 100% | #FFFFFF | surfaces |
| `--primary` | 212 89% 25% | #073B78 (= `brand.navy`) | primaire |
| `--secondary` | 210 25% 94% | #ECF0F3 | secondaire |
| `--muted` / `--muted-foreground` | 210 24% 95% / 214 15% 43% | #EFF2F5 / #5D6B7E | atténué |
| `--accent` (= `--ring`, = `--gold` !) | 184 89% 36% | #0AA3AD | accent turquoise |
| `--destructive` | 0 72% 51% | #DC2626 | danger |
| `--border` | 214 18% 87% | #D8DDE4 | bordures |
| `--radius` | 0.5rem | — | rayon (compact .375rem, spacieux .625rem) |

Variables graphiques (l.39-48) : `--chart-primary` = primary ; `--chart-secondary` hsl(211 79% 37%) ≈ #145CA9 ;
`--chart-accent` = accent ; `--chart-gold` = turquoise ; `--chart-success` #16A34A ; `--chart-danger` = destructive ;
`--chart-warning` #F97316 ; `--chart-muted`, `--chart-axis` = muted-foreground ; `--chart-grid` = border.
Repli (`chartTheme.ts:3-15`) : grid #E2E8F0, axis #64748B, primary #1E3A8A, secondary #3B82F6, accent #0891B2,
gold #CA8A04, success #16A34A, danger #DC2626, warning #F97316, muted #94A3B8 ; `CHART.series` (l.55-65) =
[primary, secondary, accent, success, gold, muted, '#8B5CF6'].

Palette `brand` (tailwind.config.ts:54-65) : night #071525, navy #073B78, blue #145CAB, gold/turquoise #0AA3AD,
success #16A34A, danger #DC2626, warning #F97316, muted #F4F7FA, text #283746.

Polices : `"Manrope", "Noto Kufi Arabic", "Segoe UI", system-ui` (sans et titres), `"Fira Code"` (mono, chiffres).
Ombres : `shadow-card` = `0 1px 2px 0 rgb(15 23 42 / 0.04), 0 4px 14px -2px rgb(30 58 138 / 0.06)` ;
`shadow-elevated` = `0 12px 40px -8px rgb(30 58 138 / .15), 0 4px 12px -4px rgb(15 23 42 / .08)`.
Graphiques : grille `strokeDasharray '3 3'`, `vertical:false` ; ticks `fontSize 11` ; infobulle `borderRadius 10px`,
`border 1px solid grid`, `boxShadow 0 4px 12px rgb(15 23 42 / 0.08)`, `fontSize 12px` (`chartTheme.ts:68-92`).

Composants : `.metric-card` = `rounded-[var(--radius)] border bg-card p-3 shadow-card transition-colors
duration-150 hover:border-primary/20 sm:p-3.5` ; `.section-label` = `text-[11px] font-semibold uppercase
tracking-[0.18em] text-muted-foreground` ; badges `rounded-full px-2.5 py-0.5 text-xs` (success
`bg-brand-success/15`, warning `bg-brand-warning/15`, danger `bg-destructive/15`, accent `bg-brand-turquoise/15`).

**Mode sombre : non implémenté** (`darkMode: ['class']` déclaré, aucune variable `.dark`).
`prefers-reduced-motion` : durées à 0.01ms (`globals.css:468-476`). Impression : `@media print` masque la
barre latérale, `.dashboard-print { break-inside: avoid }` (l.478-525).

Formats : `formatMoney` = `Intl.NumberFormat('fr-DZ', {style:'currency', currency:'DZD', maximumFractionDigits:2})` ;
`formatPercent` = `toLocaleString('fr-FR', {maximumFractionDigits:1}) + ' %'`.

### 8.3 Animations (desktop, toutes écrans)

| Effet | Valeur |
|---|---|
| Recharts | animations **par défaut non surchargées** (défauts de la librairie 2.x : `animationEasing 'ease'`, ~1500 ms lignes/aires/secteurs, 400 ms barres ; non vérifiable localement, `node_modules` absent) ; `isAnimationActive={false}` sur l'aire de `CaEvolutionChart.tsx:68` et l'aire « wash » du port |
| Squelettes | `animate-pulse` (Tailwind 2 s) : `DashboardChartSkeleton` `min-h-[280px] rounded-xl bg-secondary/30 motion-reduce:animate-none` ; PDG 4 blocs `h-24` ; hébergement 4 blocs `h-32` |
| Barres de progression | `transition-all duration-500` (cartes unité, répartition rubriques), `duration-700` (légende fréquentation) |
| Cartes | `transition-colors duration-150` ; cartes unité `transition-all duration-200 hover:shadow-md` ; plan d'amarrage `hover:scale-105` |
| Donut | survol `onMouseEnter` → secteur actif agrandi de +8 px + anneau +12/+15 à opacité 0.4, autres secteurs à 0.75, libellé et montant au centre |
| Chargement | `Loader2 animate-spin` + « Génération des statistiques en cours... » en `animate-pulse` |
| Absents | count-up, framer-motion, keyframes maison, drill-down, rafraîchissement automatique |

---

## 9. Desktop : écrans

| # | Écran | Route | Fichier |
|---|---|---|---|
| 1 | Dashboard global « Pilotage Global » (direction ; se restreint aux hôtels de l'utilisateur) | `/dashboard` | `src/pages/dashboard/DashboardGlobalPage.tsx` |
| 2 | « Tableau de bord PDG » | `/dashboard/pdg` | `src/pages/dashboard/DashboardPdgPage.tsx` |
| 3 | « Cockpit DEC » | `/dec/cockpit` | `src/pages/dec/DecCockpitPage.tsx` |
| 4 | « Tableau de bord Capitainerie » | `/portmaster/dashboard` | `src/pages/portmaster/PortDashboardPage.tsx` |
| 5 | Hébergement « Tableau de bord » | `/hebergement` | `src/pages/hebergement/OccupationDashboard.tsx` |
| 6 | Trésorerie (index) | `/encaissements` | `src/pages/tresorerie/TresorerieBoard.tsx` |
| 7 | Facturation (index) | `/facturation` | `src/pages/facturation/FacturationBoard.tsx` |
| 8 | RH Tableau de bord / Pilotage | `/rh/pilotage/...` | `src/pages/rh/RhDashboardTab.tsx`, `PilotageTab.tsx` |
| 9 | Rapports, onglet KPI | `/rapports` | `src/pages/rapports/components/KpiReportsTab.tsx` |

### 9.1 Dashboard global `/dashboard`

**Filtres** (`DashboardFiltersBar.tsx`) : « Période » ; Mois (« Tous les mois », Janvier…Décembre) ; Année
(N, N-1, N-2) ; dates début → fin ; « Toutes les unités » (masqué pour un utilisateur mono-unité) ;
« Toutes rubriques » ; « Appliquer » / « Réinitialiser ». Défaut `{ annee: année courante, mois: mois courant }`
(`useDashboard.ts:9-11`). Priorité serveur : plage de dates > mois > année.
CA = `recettes_journalieres.montant` avec `statut IN ('valide','validated')` (le desktop **filtre le statut**).

**Bandeau « Synthèse de direction »** (`DashboardHero.tsx`) : `border-l-4 border-l-primary shadow-card` ;
montant `font-mono text-3xl sm:text-4xl lg:text-[2.75rem] tabular-nums`, légende « Chiffre d'affaires
consolidé du mois » ; pastille « {±x} % VS M-1 » (vert `border-emerald-200 bg-emerald-50 text-emerald-700`
+ TrendingUp / rouge `bg-red-50 text-red-700` + TrendingDown). Quatre mini-statistiques :

| Libellé | Formule | Couleur |
|---|---|---|
| « Objectif » | `round(realise / objectif × 1000) / 10` | **≥ 100 emerald-700 ; ≥ 75 amber-700 ; sinon red-700** |
| « Occ. Globale » | `nuitées / chambres × 100` | ≥ 70 emerald-700, sinon amber-700 |
| « Encaissement » | `enc / realise × 100` | ≥ 80 emerald-700, sinon amber-700 |
| « Manquantes » | `max(0, jours × hôtels actifs − couples (hôtel, jour) validés)` | > 0 red-700 |

**Cartes KPI** (`KpiCard`, `metric-card min-h-[8.25rem]`, valeur `font-mono text-2xl`) : « Performance
métier » : « CA du jour », « Taux d'occupation », « RevPAR » (CA héb. / chambres), « Prix Moyen Chambre »
(CA héb. / nuitées) ; « Cadre financier et qualité des données » : « CA annuel », « Objectif mensuel »,
« Encaissements », « Écart obj. / réalisé » (warning si < 0, success sinon), « Prix moyen couvert »
(CA restauration / couverts), « Saisies manquantes ».

**Graphiques** (Recharts, chargés en différé avec squelettes) :

| Titre | Type | Détails exacts |
|---|---|---|
| « Évolution mensuelle du CA » — « Année {a} » | ComposedChart h 240 | barres « CA mensuel » `radius [5,5,0,0]`, `maxBarSize 48`, couleur par barre **≥ moyenne × 1.1 success, ≥ × 0.8 secondary, sinon danger** ; ligne de référence moyenne (muted, dash `4 3`) ; « Tendance (moy. 3 mois) » turquoise, largeur 2, dash `6 3` |
| « Comparaison année N / N-1 » | ComposedChart h 300 | barres N-1 dégradé `gradNm1` (muted 0.5 → 0.2), `radius [4,4,0,0]` ; ligne N primary largeur 3, points r4/r6 ; **étiquettes delta « +x.x% » vert/rouge** (9 px, 600) |
| « CA par hôtel » et « Objectif vs réalisé (unités) » (doublon) | BarChart h 280 | barre « Objectif » dégradé gold 0.3 → 0.08 ; « Réalisé » coloré **≥ 100 success, ≥ 80 secondary, sinon danger** ; étiquette « x% » ; X incliné −25°, noms tronqués à 12 car. |
| « Répartition CA par rubrique » | donut 220×220, `innerRadius 62`, `outerRadius 88`, `paddingAngle 3` | secteur actif agrandi, total au centre, légende droite avec % |
| « Taux d'encaissement par hôtel » | BarChart h 270, Y 0-100 % | **≥ 90 success, ≥ 70 secondary, ≥ 50 warning, sinon danger** ; dégradé vertical 1 → 0.6 ; ligne « Moy. x% » |
| « Réalisation mensuelle vs objectif » | barres horizontales h 260 | objectif gold 0.25 ; réalisé ≥ 100 success / ≥ 75 secondary / sinon danger |
| « Fréquentation » — « Chambres, nuitées, couverts (données saisies) » | RadialBarChart 200×200, `cornerRadius 8`, fond #F1F5F9 | couverts accent, nuitées secondary, chambres primary ; valeurs normalisées au max, plancher 10 % |
| « Évolution journalière » — « CA validé par jour » | ComposedChart h 300 | aire `gradCaEvo` (primary 0.18 → 0), ligne 2.5, ligne « Moy. » gold dash `5 3`, **`<Brush>` de zoom** si > 14 points (h 20, fond #F8FAFC) |

**Blocs latéraux** : « Performance par unité » (cartes avec badge **« Bon » ≥ 90, « Moyen » ≥ 70,
« Critique »** ; barre « Réalisation » emerald/amber/red-500 `duration-500` ; barre empilée par rubrique
HEBERGEMENT #2563EB, RESTAURATION #F97316, BOISSONS #16A34A, LOCATIONS #7C3AED, PORT #0891B2, AUTRES #94A3B8) ;
« Alertes intelligentes » (Baisse du CA ≤ −20 % critique ; Objectif non atteint < 80 % — critique < 50 % ;
Hôtel sans saisie ; **Écart CA / encaissement > 25 %** ; Taux d'encaissement < 60 % ; Saisies manquantes ;
liseré gauche bleu/ambre/rouge-400) ; « Répartition des revenus » (barres `h-2.5` + « Obj. x% »).

**Tableaux** : « Synthèse CA par hôtel », « Synthèse CA par rubrique », « Saisies manquantes »,
« Dernières déclarations » (15, tous statuts), « Dernières actions utilisateur » (audit, 10).

**Exports** : « Excel » (feuilles « KPIs », « Par hôtel », « Par rubrique »), « PDF » (texte seul :
« TABLEAU DE BORD », « INDICATEURS CLES », « HOSPITALITE », « SYNTHESE PAR HOTEL », « REPARTITION PAR
RUBRIQUE », « ALERTES » (8 max)), « Imprimer » (`window.print()`).

### 9.2 Dashboard PDG `/dashboard/pdg`

Sans filtre (mois et jour courants). Cartes `rounded-xl p-4` à bordure **`border-green-200` (normal),
`border-yellow-200` (warning), `border-red-200` (critical)**, grille `grid-cols-2 md:grid-cols-4` :
« CA du jour », « CA du mois », « Objectif vs réalisé » (< 70 critical, < 90 warning), « Créances
ouvertes » (> 1 000 000 critical, > 300 000 warning), « Encaissements jour », « Anomalies » (> 10 critical,
> 0 warning), « Réclamations » (> 5 warning). Tableau « Performance par hôtel » (Hôtel, CA mois,
Occupation (toujours 0), Créances). Exports « Rapport mensuel CA » (xlsx : « Synthèse CA », « Par unité »,
« CA journalier ») et « Export CSV » (rien n'est enregistré). Aucun graphique. Défauts : rôle `PDG` refusé
par le service, montants non formatés (`'DA'` vs `'DZD'`), CA sans filtre de statut.

### 9.3 Cockpit DEC `/dec/cockpit`

Widgets `border-green-200 bg-green-50` / `border-yellow-200 bg-yellow-50` / `border-red-200 bg-red-50` :
« CA du jour », « Encaissements », « Retards clôture (post 09h30) » (après 09:30, clôtures non
`valide_dec`/`cloture`), « Anomalies ouvertes » (> 5 critical), « Réclamations » (> 3 warning), « Créances
critiques » (> 100 000 critical). Section « Alertes ouvertes » triée critical > warning > info, bouton
« Clôturer ». Pas de graphique ni d'export.

### 9.4 Dashboard port « Tableau de bord Capitainerie »

KPI : « CA Facturé » (contrats + factures, risque de double compte), « Encaissements », « Créances »,
« Occupation » (« Taux d'occupation : x.x% »). Graphiques : « Évolution des Revenus » (barres
Encaissements success 0.75 + ligne CA Facturé primary + aire « wash » + « Moy. » gold, hauteur 240/280/300/340
selon l'écran) et donut « Types de Navires » (`innerRadius 55`, `outerRadius 85`, total au centre).
**« Plan d'amarrage »** : cases `h-12 w-9 rounded` colorées libre/disponible `bg-emerald-500`, occupé
`bg-blue-500`, réservé `bg-amber-500`, bloqué `bg-red-500`, maintenance `bg-gray-500`, `hover:scale-105`,
info-bulle « code — statut — Lm ». « Alertes & Événements » (5). Bouton « Exporter PDF » inopérant.

### 9.5 Autres tableaux (résumé)

- **Hébergement** : « Taux d'occupation », « ADR moyen », « RevPAR », « Revenu total » ; tableau par unité
  avec pastille TO **≥ 80 emerald, ≥ 50 amber, sinon red** ; mini-cartes pour une seule unité.
- **Trésorerie** : « Encaissé aujourd'hui », « Encaissé ce mois », « En attente », « Taux de couverture »
  (≥ 75 success) ; AreaChart 30 jours (#2563EB, dégradé 0.15 → 0) ; camembert par mode de paiement
  (espèces #2563EB, chèque #16A34A, virement #0891B2, carte #7C3AED, effet #F97316, autre #94A3B8).
- **Facturation** : « Facturé (TTC) », « Encaissé ce mois », « En attente de paiement », « Taux de
  recouvrement » (≥ 80 success, ≥ 50 warning) ; bandeau de retard ambre ; BarChart facturé (#E2E8F0) vs encaissé (#2563EB) sur 6 mois.
- **RH** : 14 KPI (effectif, recrutements, manque d'effectif, CDD ≤ 60 j, turnover, absentéisme, masse
  salariale × 1.45 « Brut + CNAS/IRG »…), comparatif unités, prévisions 3 mois.
- **Rapports KPI** : 13 rapports (finance, exploitation, commercial, contrôle, RH) avec aperçu et export Excel.

---

## 10. Desktop : maquettes et défauts

- `GUIDE_MAQUETTES_INTERFACES.html` + `GUIDE_MAQUETTES_DATA.js` : palette de maquette primary #2563EB,
  sidebar #0F172A, fond #F8FAFC, success #16A34A, warning #D97706, danger #DC2626, police Segoe UI.
  Dashboard spécifié : filtres 2026 / Toutes unités / Mois en cours, KPI « CA période », « Occupation »,
  « RevPAR », « Variation », graphiques « Évolution CA » (ligne) et « Répartition par unité » (barres),
  tableau « Performance par unité » avec badges ±%, alertes « Baisse CA … vs N-1 ». PDG et DEC absents des maquettes.
- `design/erp-preview.html` (Chart.js 4.4.2, Fira Sans/Fira Code) : **hero en dégradé**
  `linear-gradient(135deg, navy 0%, #1e40af 60%, navy-mid 100%)`, pastille « +12,4 % vs mai 2025 » (N-1),
  KPI avec barre d'accent verticale 4 px et pastilles de tendance (`trend-up` #F0FDF4/#16A34A,
  `trend-down` #FEF2F2/#DC2626), barres de progression `transition: width 0.6s cubic-bezier(0.4,0,0.2,1)`,
  indicateur de synchro `@keyframes pulse` (opacité 1↔0.6, scale 1↔1.25, 2 s infinite), courbes 2026
  (#1E3A8A, remplie, `tension 0.4`) vs 2025 (#94A3B8 pointillé), donut `cutout 70%`, tableau des recettes triable.
- `VISUEL_INTERACTIONS_MODULES.html` : diagrammes mermaid@10 des flux (Recettes/Port/Qualité → DASH →
  Rapports), sans spécification visuelle.
- `docs/DESIGN_SYSTEM_RAQMI.md` : « pas de dégradé décoratif », chiffres tabulaires, ne pas répéter les
  mêmes indicateurs — le code enfreint ces règles par endroits (dégradés de graphiques, `hover:scale-105`).
- Défauts : PDG (rôle PDG refusé, occupation à 0, CSV non écrit) ; objectif faux en vue année (objectif
  du mois courant seulement) et multi-hôtels ; graphiques en double ; port (export inopérant, filtre de
  dates ignoré, double compte du CA) ; hébergement (nuitées = nombre de réservations).

---

## 11. Comparaison avec Raqmi System

### 11.1 Ce que Raqmi a déjà (rappel)

- **Tableau directionnel** (onglet 24, `Views/DirectionalDashboardView.xaml`) : Jour / Mois à date /
  Année à date, date par défaut la veille (Alger), filtre unité ; 6 tuiles (CA validé, Occupation, ADR,
  RevPAR, Encaissements, DSO) avec écart J-7 / M-1 / période précédente et N-1 gris ; bannière d'alertes ;
  grille des unités (pastille de saisie, budget du mois en barre + %, sparkline 30 j) ; TrendChart 30 j
  CA / J-7 / N-1 ; détail unité au double-clic ; export xlsx/PDF.
- **Dashboard PDG** (onglet 24.2, `Views/GroupDashboardView.xaml`, `GroupSectionsPanel`) : cockpit
  « L'essentiel » (CA validé vs budget à date, GOPPAR, RevPAR, Trésorerie disponible en jours, barres de
  cible avec repère N-1), **Atterrissage** (Réalisé / Déjà réservé / À capter / Budget), **carte des unités**
  (heatmap vert/ambre/rouge : CA et RevPAR ≥ 0 / 0 à −10 % / < −10 %), faits marquants, décisions en
  attente, mix segments/canaux, note du comité (PDF A4 paysage) ; dessous : alertes de direction,
  indicateurs par domaine (6 sections), classement des unités, graphes de l'année (ColumnChart CA vs N-1 +
  repère budget, barre empilée par catégorie, TrendChart occupation, unités en tête/en retrait).
- **Cockpit DEC** (24.4), **Bibliothèque KPI** (29, `docs/modules/bibliotheque-kpi.md`).
- Circuit de **déclaration validée** (Brouillon → Soumise → Validée / Rejetée), budget mensuel par unité
  × catégorie (CA seulement), seuils KPI favorable/critique.
- Graphiques en primitives WPF (`Controls/TrendChart.cs`, `Controls/ColumnChart.cs`) : multi-séries,
  pointillés, info-bulles, repères ; **ni animation, ni aire, ni dégradé, ni donut/jauge**.
- Thème `Themes/RaqmiTheme.xaml` : navy #073B78, action #07767D, accent #0AA3AD, statuts vert/ambre/rouge,
  Manrope, cartes rayon 10, **mode sombre** (`ThemePalette.cs`). Animations : fondu 150 ms
  `QuadraticEase` au changement d'onglet (`MainWindow.Navigation.cs` ~l.303), carte d'accueil −2 px en
  0,13 s ; **aucune animation dans les tableaux de bord**, pas de squelette, pas de rafraîchissement automatique.

### 11.2 Tableau de correspondance

Légende : ✅ déjà dans Raqmi · ◐ partiel · ✗ absent. Recommandation : **Porter** tel quel, **Adapter**,
**Ignorer**. Priorité P1 (à faire), P2 (utile), P3 (confort / plus tard).

#### Indicateurs et règles de calcul

| Élément Hotel Metrics (source) | Raqmi | Où | Recommandation | Prio |
|---|---|---|---|---|
| CA de la période (déclarations) — web §2.2, §3.4 | ✅ | Tuile « CA validé » (directionnel), carte CA (PDG) | Rien : Raqmi est plus juste (seules les recettes **Validées**) | — |
| CA du jour J-1 « saisi en J » — web §3.4 | ✅ | Directionnel, date par défaut = la veille | Rien | — |
| Objectif annuel / mois / proratisé « à J-1 » (Σ objectif mensuel / jours du mois) — web §2.3, §3.4 | ◐ | « Budget du mois » (directionnel, jours écoulés), « CA vs budget à date » (PDG) | Adapter : afficher aussi l'**objectif annuel** et le **taux de réalisation annuel** à côté du « à date » sur la carte CA et dans le classement | P2 |
| Taux de réalisation coloré ≥ 70 % vert / < 70 % rouge (web) ; ≥ 100 / ≥ 75 / < 75 (desktop) | ◐ | Heatmap PDG : écart au budget ≥ 0 / 0 à −10 % / < −10 % | Garder la logique Raqmi (écart au budget à date), rendre les bornes **paramétrables** (`kpi_thresholds`) | P3 |
| **Taux d'encaissement** = encaissements / CA — web §2.2, §3.4, PDF ; desktop hero ≥ 80 % | ✅ porté le 2026-12-11 | KPI `COLLECTION_RATE` (encaissements confirmés / CA validé) ; sous-ligne des tuiles CA et Encaissements, colonne « Taux enc. » (directionnel et classement PDG), indicateur Trésorerie, jauge | Porté (`docs/modules/pilotage.md`) | ~~P1~~ |
| Alerte « Écart CA / encaissement > 25 % » et « taux d'encaissement < 60 % » — desktop §9.1 | ◐ porté le 2026-12-11 | « Écart CA validé / encaissements > 25 % » par unité et pour le périmètre, directionnel et PDG (`CollectionRateRules`) | Reste : seuil paramétrable, alerte « < 60 % » non reprise (couverte par l'écart) | P3 |
| Variation vs N-1 (même période décalée d'un an) | ✅ | Toutes les tuiles / cartes | Rien | — |
| Variation vs M-1 (pastille du hero desktop) | ✅ | Directionnel « Mois à date » vs M-1 | Rien | — |
| RevPAR (CA héb. / (capacité × jours)) | ✅ | Tuile RevPAR, carte cockpit | Rien (Raqmi déduit les indisponibilités) | — |
| Prix moyen chambre (ADR) | ✅ | Tuile ADR | Rien | — |
| **RevPASH** (CA restauration / (couverts × 4 h × jours)), **prix moyen couvert**, **fréquentation restaurant** (couverts / capacité couverts) — web §3.4-3.5, §4.2, rapports | ✗ | `FB_REVPASH` déclaré « AwaitingSource » ; la recette journalière Raqmi ne porte pas de couverts | Adapter : ajouter **couverts** (et capacité de places par point de vente) à la déclaration ou au POS, puis activer `FB_AVERAGE_CHECK`, `FB_REVPASH`, « fréquentation restaurant » | P2 |
| Fréquentation nuitées (nuitées / capacité) | ◐ | Nuitées vendues, ALOS dans « Hébergement » (GroupSectionsPanel) | Ignorer le « taux » web (dénominateur faux = chambres) | P3 |
| Occupation calculée depuis les **objectifs** (web admin/PDF) | — | Raqmi calcule sur le réalisé | **Ignorer** (défaut §7.2) | — |
| Projection annuelle saisonnalisée N-1 (écran) / linéaire (PDF) | ✅ | « Atterrissage » (réalisé + déjà réservé + à capter) | Rien ; option : afficher la projection « au rythme N-1 » comme 2e scénario dans le texte d'atterrissage | P3 |
| Port de plaisance (rubriques amarrage + cabines) en carte de CA — web §2.2, §3.4 | ◐ | Catégories de recettes (barre empilée « CA par catégorie ») | Adapter : si l'unité « port » existe, elle apparaît comme unité ; pas de carte dédiée | P3 |
| Détail de CA par rubrique dans chaque carte unité | ◐ | Fenêtre de détail unité (CA par catégorie) | Rien de plus | — |
| « Délai moyen de saisie » | ◐ | Jours non clôturés, recettes soumises > 48 h | Adapter : vrai indicateur **« délai moyen date de recette → validation »** (KPI qualité des données) | P3 |
| « Hôtels sans saisie hier » / « Dernière saisie par unité » | ◐ | Pastille « Saisie » (directionnel), « Recette d'hier » (DEC), colonne « Non clôturés » | Adapter : ajouter la colonne « **Dernière recette validée** » (date) dans la grille des unités | P3 |
| « Saisies manquantes » (jours × unités − couples validés) — desktop | ✅ | Alerte « pas de saisie », jours non clôturés | Rien | — |
| Alertes : baisse ≥ 20 % vs N-1 ; réalisation < 70 % ; unité sans déclaration 7 jours | ✅ | Alertes de direction (baisse > 15 % vs N-1, retard budget > 10 points, non clôturés) | Rien (seuils Raqmi plus fins) | — |
| Occupation / fréquentation « Votre unité » vs « Groupe (tous hôtels) » — web §4.2 | ✗ | Le périmètre d'unité masque le groupe | Adapter : **référence groupe anonymisée** (moyenne du groupe, sans détail des autres unités) sur le directionnel pour un compte mono-unité | P2 |
| Objectifs **quantitatifs** mensuels (chambres vendues, nuitées, couverts, prix moyens chambre/couvert, revenu/chambre construite) — web §6.2 | ✗ | Budget = CA par catégorie seulement ; seuils KPI non mensuels | Adapter : lignes de budget « volumes » (TO, ADR, couverts, prix moyen couvert) par mois, pour comparer réalisé vs objectif en volume | P2 |
| Objectifs de consommation (conso hébergement/restauration/boissons/autres) | ✗ | Pas de budget de charges | Ignorer pour l'instant (à traiter avec un budget de charges / GOP) | P3 |
| Contexte général (nb hôtels, utilisateurs, rubriques), journaux connexions/actions sur le tableau de bord | ◐ | Module Journal & audit | **Ignorer** sur le tableau de bord | — |
| Port : Occupation emplacements, Emplacements libres, Contrats actifs, ODV émis/en retard, encaissements & facturation MTD, liste d'attente, Top 10 occupés / ODV en retard — web §5 ; plan d'amarrage — desktop §9.4 | ✗ | PortMaster sans facturation ni liste d'attente ni tableau de bord | Adapter : **petit tableau de bord PortMaster** avec ce qui existe (occupation, libres, contrats actifs, contrats arrivant à échéance) ; facturation/ODV/liste d'attente quand les modules existeront | P2 (occupation/contrats), P3 (reste) |
| Filtres Date précise / Période libre / Trimestre / **Semestre** — web §3.2 | ◐ | Jour/MTD/YTD (directionnel) ; Mois/Trimestre/Année (PDG) | Adapter : ajouter **Semestre** et une **période libre** au dashboard PDG (comparaison N-1 et budget proratisés) | P3 |
| Rapports tabulaires (10 rapports web, 13 desktop) | ◐ | Rapports automatiques (5, CSV), bibliothèque KPI (comparatif, classements) | Rien en priorité | P3 |

#### Graphiques

| Élément | Raqmi | Où | Recommandation | Prio |
|---|---|---|---|---|
| Barres N / N-1 + **ligne d'objectif** (web admin) | ✅ | ColumnChart « CA validé par mois » + repère budget pointillé | Rien | — |
| Barres horizontales triées « CA par unité » / « Structure du CA par rubrique » | ◐ | « Unités en tête et en retrait » (barres), barre empilée par catégorie | Rien | — |
| **Demi-donut / jauge 180°** avec valeur au centre (taux d'encaissement, réalisation) — web §3.6 | ✅ porté le 2026-12-11 | Contrôle `Controls/HalfGauge` : « Réalisation du budget à date » et « Taux d'encaissement » sur le directionnel et en tête des indicateurs par domaine du PDG | Porté | ~~P2~~ |
| Donut de répartition (rubriques, types de navires) | ◐ | Barre empilée 100 % | **Ignorer** (la barre empilée est plus lisible) | — |
| Étiquettes de delta « +x.x% » au-dessus des barres (desktop N/N-1) | ✗ | Info-bulle seulement | Adapter : option `ShowDeltaLabels` dans `ColumnChart` | P3 |
| Couleur de barre selon la moyenne (≥ 110 % / ≥ 80 %), moyenne mobile 3 mois | ✗ | — | Ignorer (bruit visuel) ; éventuellement la moyenne mobile en série pointillée | P3 |
| Aire dégradée sous la courbe (desktop, maquette) | ✗ | TrendChart sans remplissage | Adapter : option `FillArea` (dégradé vertical opacité 0.18 → 0) | P3 |
| Zoom `Brush` sur la série journalière | ✗ | 30 jours fixes | Ignorer | — |
| Graphe radial « Fréquentation » | ✗ | — | Ignorer | — |
| Projection « Réalisé vs Projection » en barres | ✅ | Atterrissage (4 barres) | Rien | — |
| Couleurs des graphes suivant le thème clair/sombre (web `applyThemeToCharts`) | ✅ | `SetResourceReference` dans les contrôles | Rien | — |

#### Tableaux, cartes, exports

| Élément | Raqmi | Où | Recommandation | Prio |
|---|---|---|---|---|
| Cartes « Analyse par unité » (objectifs, réalisations, encaissements, détail rubriques) | ◐ | Heatmap + classement + fenêtre de détail | Rien de plus | — |
| **PDF « Rapport quotidien des performances consolidées »** (J-1, cumul 01/01 → J-1, cartes, alertes, synthèse par unité) — web §6.4 | ✅ porté le 2026-12-11 | `GET pilotage/daily-report` : une page A4, jour vs J-7 et N-1, cumuls mois et année vs budget à date et N-1, unités, alertes ; bouton « Rapport J-1 » du directionnel | Porté (données validées, budget à date de la période) | ~~P1~~ |
| **Matrice journalière jour × unité (CA / Enc.) + TOTAL**, mois en cours (PDF p.2) ou année (Excel) | ✅ porté le 2026-12-11 | `GET pilotage/daily-matrix/export` (xlsx « Suivi quotidien » et PDF), jusqu'à 366 jours ; menus Exports du directionnel et du PDG | Porté (CA validé, encaissements confirmés, « — » pour un jour vide) | ~~P1~~ |
| Bouton « Imprimer » | ✗ | Pas d'impression des tableaux de bord | Ignorer (le PDF suffit) | P3 |

#### Visuel et animations

| Élément | Raqmi | Comment le faire en WPF | Prio |
|---|---|---|---|
| **Count-up** des chiffres-clés (absent des deux sources mais attendu ; maquette « ressenti premium ») | ✅ porté le 2026-12-11 (`Controls/CountUp`, 0,7 s) | Propriété attachée `AnimatedNumber.Value` animée par `DoubleAnimation` (0,6–0,8 s, `CubicEase EaseOut`) ; le `TextBlock` affiche `Value` formatée par le même convertisseur que la tuile ; déclenchée à chaque changement de données ; désactivée si `SystemParameters.ClientAreaAnimation == false` ou préférence « réduire les animations » | P2 |
| **Animation d'entrée des graphiques** (Chart.js 1000 ms `easeOutQuart` ; Recharts `ease`) | ✅ porté le 2026-12-11 (barres 0,5 s décalées de 25 ms, courbe principale 0,6 s) | ColumnChart : `ScaleTransform.ScaleY` 0 → 1 par barre, `RenderTransformOrigin="0.5,1"`, 450 ms `CubicEase EaseOut`, `BeginTime` décalé de 25 ms par barre ; TrendChart : `RectangleGeometry` de découpe dont la largeur passe de 0 à `ActualWidth` en 600 ms ; pas d'animation au changement de thème (équivalent `update('none')`) | P2 |
| **Squelettes de chargement** par bloc (`animate-pulse` 2 s) | ✗ | Style `SkeletonBlock` : `Border` `SurfaceSubtleBrush`, rayon 8, `DoubleAnimation` d'opacité 1 → 0,5, `AutoReverse`, 1 s, `RepeatBehavior=Forever`, `SineEase` ; affiché tant que la requête du bloc n'est pas revenue (au lieu de la seule barre globale) | P2 |
| Jauge demi-cercle (Chart.js `rotation -90°, circumference 180°, cutout 70%`) | ✅ porté le 2026-12-11 (`Controls/HalfGauge`, arc animé 0,6 s) | `Path` avec `ArcSegment` (épaisseur = 30 % du rayon), piste `BorderStrongBrush`, arc `AccentActionBrush` ou statut ; propriété `Angle` animée 0 → valeur en 600 ms ; texte au centre | P2 |
| Barres de progression animées (`transition-all duration-500`, maquette `width 0.6s cubic-bezier(0.4,0,0.2,1)`) | ◐ porté le 2026-12-11 pour les barres de cible du cockpit (0,6 s) ; barres « Budget du mois » des grilles non animées | `DoubleAnimation` sur `ScaleTransform.ScaleX` (origine 0,0.5) 500 ms `CubicEase EaseOut` sur les barres de cible et de budget | P3 |
| Survol des cartes : élévation (`hover:-translate-y-1`, ombre `shadow-md`) ou `scale-[1.02]` 300 ms | ◐ | Déjà fait sur l'accueil (−2 px, 0,13 s, ombre 0.07 → 0.20) : réutiliser le style sur les cartes cliquables du cockpit et de la heatmap ; **pas** de `scale` (règle « pas de zoom au survol ») | P3 |
| Pastille « live » qui pulse (`animate-pulse` 2 s) | ✗ | `Ellipse` 8 px `StatusValidatedForegroundBrush`, opacité 1 → 0,5 `AutoReverse` 1 s `Forever` ; à n'utiliser que si un rafraîchissement automatique existe | P3 |
| Rafraîchissement automatique | ✗ (aucune source non plus) | `DispatcherTimer` 5 min sur le directionnel/DEC, suspendu si l'onglet n'est pas visible | P3 |
| Valeur au centre d'un donut, légende HTML à pastilles | ◐ | Légendes manuelles déjà faites en XAML | — |
| Fonds en dégradé (admin `from-gray-50 via-white to-indigo-50`, cartes `to-emerald-50`, hero dégradé de la maquette) | — | **Ignorer** : contraire au design system Raqmi (« pas de dégradé décoratif ») | — |
| Emojis dans les titres (📈 🎯 💳) | — | **Ignorer** | — |
| Palette web (bleu Tailwind #3B82F6, ambre #F59E0B, émeraude #10B981) | — | **Ignorer** : garder la palette Raqmi (navy #073B78, action #07767D, statuts) | — |
| Mode sombre | ✅ | Clair / Sombre / Système | — |

### 11.3 Dix éléments manquants à porter en priorité

| # | Élément | Priorité | Où dans Raqmi |
|---|---|---|---|
| 1 | **Taux d'encaissement** (encaissements / CA validé) : KPI de bibliothèque, sous-ligne de la tuile Encaissements, colonne du classement, alerte « écart CA / encaissement » | ✅ porté le 2026-12-11 (KPI `COLLECTION_RATE`) | `KpiCatalog`, `DirectionalDashboardCalculator`, `GroupOverviewCalculator` |
| 2 | **Matrice journalière jour × unité (CA validé / encaissements / total)** en Excel et PDF | ✅ porté le 2026-12-11 | Exports du directionnel et du PDG |
| 3 | **Rapport quotidien J-1** d'une page (cumul 01/01 → J-1, réalisation annuelle, encaissements, alertes, synthèse par unité) | ✅ porté le 2026-12-11 | Bouton « Rapport J-1 » du directionnel |
| 4 | **Count-up** des chiffres-clés + **animation d'entrée** des TrendChart / ColumnChart | ✅ porté le 2026-12-11 | `Controls/CountUp.cs`, `ColumnChart`, `TrendChart` |
| 5 | **Jauges demi-cercle** (réalisation de l'objectif, taux d'encaissement) | ✅ porté le 2026-12-11 | `Controls/HalfGauge.cs` |
| 6 | **Couverts, prix moyen couvert, fréquentation restaurant, RevPASH** (saisie des couverts nécessaire) | P2 | Recettes journalières / POS, `FB_*` |
| 7 | **Objectifs quantitatifs mensuels** (TO, ADR, nuitées, couverts) dans le budget | P2 | `docs/modules/budget.md` |
| 8 | **Tableau de bord PortMaster** (occupation, libres, contrats actifs, échéances ; plus tard facturation, ODV, liste d'attente) | P2 | Module 26 |
| 9 | **Référence groupe anonymisée** pour les comptes mono-unité (« Votre unité » vs « Groupe ») | P2 | Directionnel |
| 10 | **Squelettes de chargement** par bloc ; puis filtres **Semestre / période libre** et colonne « Dernière recette validée » | P2 / P3 | Vues de pilotage |

### 11.4 À ne pas reprendre

Les défauts du §7 et du §10 (statut ignoré, occupation tirée des objectifs, taux de réalisation contre
l'objectif annuel, fenêtres hétérogènes, encaissements multipliés dans le PDF, exports cassés), les fonds
en dégradé, les emojis, les doublons de graphiques, le donut de répartition, les journaux de connexion
sur le tableau de bord.
