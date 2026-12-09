# Versionnage du produit

Point P1-11 du bilan de décembre 2026 : la version `1.0.0-alpha` était écrite en dur dans
`src/RaqmiSystem.Api/Program.cs`, et l'installeur annonçait `1.0.0` de son côté. Il n'y a
désormais qu'**une seule source**.

## Où est la version

`Directory.Build.props`, à la racine :

```xml
<VersionPrefix>1.0.0</VersionPrefix>
<VersionSuffix>alpha</VersionSuffix>
```

- `VersionPrefix` : `MAJEUR.MINEUR.CORRECTIF`.
- `VersionSuffix` : étiquette de pré-version (`alpha`, `beta.1`, `rc.1`). **Laisser l'élément vide**
  (`<VersionSuffix></VersionSuffix>`) pour une version finale.

Le SDK .NET en tire, pour **chaque** assembly de la solution (API, client WPF, couches, tests) :

| Attribut | Exemple |
|---|---|
| `Version` | `1.0.0-alpha` |
| `AssemblyVersion` / `FileVersion` | `1.0.0.0` |
| `InformationalVersion` | `1.0.0-alpha+8a04c531b59e…` (version + SHA du commit) |

Le SHA du commit est ajouté automatiquement (Source Link lit le dépôt git) : une compilation faite
hors dépôt git n'en a pas, et c'est normal.

## Où elle est lue

Aucune chaîne de version n'est écrite dans le code : tout passe par
`RaqmiSystem.Application.Common.ProductVersion`, qui relit `InformationalVersion` à l'exécution.

| Endroit | Ce qui est affiché |
|---|---|
| API, `GET /health` | `version` (`1.0.0-alpha`) et `commit` (SHA court, ou `null`) |
| Client WPF, barre de titre | `Raqmi System — 1.0.0-alpha (8a04c531b59e)` |
| Client WPF, Paramètres › Santé du système | version du serveur, version du poste, **avertissement si elles diffèrent** |
| Client WPF, connexion et battement de cœur | version du poste envoyée au serveur (registre des postes, écran Synchronisation, qui compte les versions distinctes en service) |
| Image Docker | `org.opencontainers.image.version` / `.revision` ; le SHA est passé en `SOURCE_REVISION` (le contexte de build exclut `.git`) |
| Installeur Inno Setup | `AppVersion` lu dans `RaqmiSystem.Desktop.exe` publié (`GetStringFileInfo … ProductVersion`) |
| Mise à jour sur site (`update-server.ps1`) | `update-history.log` note le libellé git **et** la version renvoyée par `/health` |

### Incompatibilité poste / serveur

Le client compare la version de `/health` à la sienne (sans le SHA, casse ignorée). Un écart
n'empêche pas de travailler : il est **signalé** dans Paramètres › Santé du système, et le
registre des postes (Synchronisation) montre combien de versions différentes sont en service.
Il n'existe pas encore de refus de connexion d'un client trop ancien : ce serait une évolution
à part (version minimale exigée par l'API).

## Monter la version (procédure)

1. Sur la branche à livrer, modifier `Directory.Build.props` : `VersionPrefix` (et `VersionSuffix`,
   vide pour une version finale). Rien d'autre à toucher : ni code, ni `.iss`, ni `Dockerfile`.
2. Compiler : `dotnet build -c Release` (0 avertissement), puis vérifier la valeur :

   ```powershell
   dotnet msbuild src/RaqmiSystem.Api/RaqmiSystem.Api.csproj -getProperty:Version
   ```

3. Committer : `chore(version): 1.2.0`.
4. Après fusion dans `main`, poser le tag **identique** à la version, préfixé par `v` :

   ```powershell
   git tag v1.2.0
   git push origin v1.2.0
   ```

   Le job `publish-api` de `.github/workflows/dotnet.yml` **refuse** de publier l'image si le tag
   ne correspond pas à `Directory.Build.props` (`v1.2.0-beta.1` ↔ `1.2.0` + `beta.1`).
5. Poste client : `dotnet publish` puis `iscc deploy/installer/RaqmiSystemDesktop.iss`
   (voir `docs/deployment.md`) — l'installeur reprend seul la version de l'exécutable.
6. Après déploiement, contrôler `GET /health` sur le serveur et la barre de titre d'un poste.

### Quel numéro choisir

- **CORRECTIF** (`1.2.0` → `1.2.1`) : correction sans migration de base ni changement de contrat.
- **MINEUR** (`1.2.1` → `1.3.0`) : nouvelle fonction, nouvelle migration, nouveau champ d'API
  rétrocompatible.
- **MAJEUR** : contrat d'API cassé pour les postes déjà installés (le client doit être mis à jour
  en même temps que le serveur).
