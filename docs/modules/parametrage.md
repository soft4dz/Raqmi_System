# Paramétrage global (module 2)

## Objectif

Tenir la configuration commune à toute l'installation : l'**identité de l'établissement émetteur**
(raison sociale, NIF, RC, AI, NIS, coordonnées), figée sur chaque facture au moment de son
émission, et trois paramètres d'exploitation (taux de TVA par défaut, libellé de devise, rétention
du journal d'audit). Le même écran regroupe aussi les réglages propres au poste, la santé du serveur
et la session courante. Il ne porte ni mentions légales ni mode de règlement.

Écran : onglet `SettingsTabItem` (« Paramétrage global »), vue `Views/SettingsView.xaml`, domaine
cible 02 Administration & Socle ERP.

## Ce qui est livré

| Fonction | Route (`/api/v1/...`) | Permission |
|---|---|---|
| Lire le paramétrage (valeurs par défaut tant que rien n'est enregistré) | `GET settings` | `settings.read` |
| Enregistrer le paramétrage (remplacement complet) | `PUT settings` | `settings.write` |
| Afficher la session courante (rôles, permissions) | `GET me` | authentification seule |
| Lister les unités pour choisir l'unité du poste | `GET organization/hotel-units` | `units.read` |
| Purger le journal d'audit (bloc « Entretien ») | `POST audit/purge?olderThanDays=` | `security.seed` |
| Sonder le serveur et la base (hors `/api/v1`) | `GET /health`, `GET /health/database` | aucune (publiques) |

Les politiques acceptent aussi les clés cibles (`admin.settings.read`, `admin.settings.update`,
`admin.security.seed`). Rôles du jeu de sécurité (`SecuritySeeder`) : `settings.read` est donné aux
huit rôles système ; `settings.write` et `security.seed` ne vont qu'à `system.administrator`, par
l'octroi de tout `PermissionCatalog.All`. La purge est décrite dans `journal-audit.md`.

**Réglages du poste** (portée : ce poste seulement, rien n'est envoyé au serveur) : URL de l'API
(la variable `RAQMI_DESKTOP_API_URL` l'emporte et l'écran le signale), oubli des identifiants
mémorisés (chiffrés par DPAPI), unité du poste, apparence et densité des tableaux. Ils vivent dans
le profil Windows (`DesktopSettings`).

## Données et cycle de vie

Entité `ApplicationSettings` (`Domain/Settings/ApplicationSettings.cs`), table
`settings.application_settings`, **une seule ligne** (`SingletonKey = 'GLOBAL'`, identifiant fixe).

- Tant qu'aucun administrateur n'a enregistré, la table est vide : `GET` rend les valeurs par
  défaut (`Etablissement non configure`, TVA 19 %, `DZD`, 365 jours) avec `IsConfigured = false`,
  sans rien écrire.
- Le premier `PUT` crée la ligne ; les suivants la mettent à jour. Aucun retour à l'état « non
  configuré ».
- La migration `GlobalSettings` ajoute aussi six colonnes `issuer_*_snapshot` à `finance.invoices` :
  l'identité y est recopiée à l'émission (`BillingService`, `Invoice.CaptureIssuerSnapshot`).

## Règles

| Règle | Où |
|---|---|
| Raison sociale obligatoire, 200 caractères au plus | `ApplicationSettings.ApplyCompanyIdentity` |
| NIF vide ou exactement 15 chiffres (même règle que le client) | `Customer.NormalizeNif`, contrainte `ck_application_settings_company_nif_length` |
| RC, AI, NIS ≤ 20 ; adresse ≤ 200 ; ville ≤ 80 ; téléphone ≤ 40 | `ApplicationSettings.ApplyCompanyIdentity` |
| Courriel ≤ 160, avec un `@` ni en tête ni en fin | `ApplicationSettings.NormalizeEmail` |
| Taux de TVA par défaut ∈ {0, 9, 19} | `InvoiceLine.RequireAllowedVatRate`, contrainte `ck_application_settings_default_vat_rate` |
| Devise ≤ 10 caractères ; vide = `DZD` | `ApplicationSettings.ApplyOperations` |
| Rétention d'audit entre 30 et 3 650 jours | `ApplicationSettings.RequireRetentionDays`, contrainte `ck_application_settings_audit_retention_days` |
| Une seule ligne : contrainte de valeur et index unique ; course à la création → 409 | `ApplicationSettingsConfiguration`, `ApplicationSettingsService.UpdateAsync` |
| Valeur refusée → 400, rien n'est enregistré | `ApplicationSettingsService.UpdateAsync` |
| `GET` sans effet de bord, jamais 404 | `ApplicationSettingsService.GetAsync` |
| Chaque enregistrement trace `settings.application.updated` avec l'avant/après par champ | `ApplicationSettingsService.DescribeChanges` |
| Émission de facture refusée si non configuré ou si NIF, RC, AI ou adresse manquent | `BillingService.DescribeMissingIssuerIdentity` |
| Sans `settings.write`, champs en lecture seule et bouton « Enregistrer » inactif | `SettingsView.xaml.cs` → `ApplyPermissions` |

## Limites connues

1. **Le taux de TVA par défaut n'est pas utilisé** : il est enregistré mais la saisie de facture
   démarre chaque ligne à 19 % en dur (`InvoicesView.xaml.cs`, `InvoiceLineEditorRow`).
2. **La rétention d'audit ne purge rien d'elle-même** : aucune tâche planifiée ; elle pré-remplit
   seulement la purge manuelle de l'écran.
3. **Pas de contrôle de concurrence** : deux administrateurs qui enregistrent en même temps, le
   dernier gagne. La trace d'audit garde les deux versions.
4. **Remplacement complet** : un champ facultatif omis dans la requête `PUT` est effacé.
5. **Trace initiale partielle** : au premier enregistrement, le détail d'audit ne liste que cinq
   champs (raison sociale, NIF, TVA, devise, rétention) ; RC, AI, NIS et coordonnées n'y figurent
   pas.
6. **Mentions légales absentes** : la facture imprime des mentions constantes
   (`InvoiceDocumentDefaults`), faute de champ de paramétrage.
7. **Version du serveur écrite en dur** : la sonde `/health` rend toujours `1.0.0-alpha`
   (`Program.cs`, P1-11).
8. **L'unité du poste est un confort**, pas un périmètre : le serveur reste seul juge des droits.

## Preuves

| Preuve | Chemin |
|---|---|
| Domain | `src/RaqmiSystem.Domain/Settings` |
| Application | `src/RaqmiSystem.Application/Settings`, `src/RaqmiSystem.Infrastructure/Settings` |
| API | `src/RaqmiSystem.Api/Endpoints/SettingsEndpoints.cs` |
| PostgreSQL | `src/RaqmiSystem.Infrastructure/Persistence/Migrations/20260829214749_GlobalSettings.cs` |
| Desktop | `src/RaqmiSystem.Desktop/Views/SettingsView.xaml` |
| Tests | `tests/RaqmiSystem.Tests/ApplicationSettingsTests.cs`, `tests/RaqmiSystem.Tests/SettingsEndpointTests.cs`, `tests/RaqmiSystem.Tests/SettingsDefaultsEndpointTests.cs` |

Les tests de domaine couvrent les valeurs par défaut, le NIF, la liste des taux, les bornes de
rétention et la devise de repli. Les tests d'endpoint (SQLite) couvrent le 403 en écriture pour un
lecteur, le refus d'un NIF, d'un taux ou d'une rétention invalides sans toucher la configuration,
l'identité figée sur une facture émise, la trace d'audit par champ, l'unicité de la ligne, et les
valeurs par défaut servies au rôle `reader` sans créer de ligne. Ils ne couvrent ni les
contraintes sur PostgreSQL réel, ni la course à la création (409), ni l'écran.

Reste à faire pour **Production Ready** : brancher le taux par défaut sur la saisie de facture,
ajouter la preuve PostgreSQL en CI et le scénario E2E, jouer le protocole d'ouverture d'écran
(`docs/stabilization/module-readiness.md`).
