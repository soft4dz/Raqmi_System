using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Infrastructure.Identity;

/// <summary>
/// Les écrans qu'un compte peut ouvrir : chemins primaires de l'arbre fonctionnel qui ont un
/// onglet, et dont le compte a la permission de lecture - exactement ce que la barre latérale lui
/// laisse ouvrir. Source commune de l'écran d'accueil (« Mes préférences ») et des favoris : un
/// écran ne doit jamais être permis dans l'un et refusé dans l'autre.
/// </summary>
internal static class AccountScreens
{
    public static IReadOnlyList<HomeScreenChoice> Openable(ICurrentPermissions permissions) =>
        FunctionalArchitectureCatalog.PrimaryPaths
            .Where(path => path.Screen.LegacyTabIndex is not null && permissions.Has(path.Screen.ReadPermissionKey))
            .Select(path => new HomeScreenChoice(
                path.Screen.Id,
                path.Screen.LegacyTabIndex!.Value,
                path.Screen.Label,
                $"{path.Domain.Label} › {path.Module.Label}"))
            .ToList();
}
