using RaqmiSystem.Api.Endpoints;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Api.Security;

/// <summary>
/// Les permissions du jeton, lues comme la politique d'autorisation les lit.
///
/// S'APPUIE SUR LE MEME <c>HasPermission</c> que les leviers optionnels des autres modules : la cle
/// cible accepte la cle historique qui la couvre, et jamais l'inverse pour une cle composite. Une
/// alerte ne doit etre ni plus facile ni plus difficile a obtenir que l'ecran dont elle parle.
///
/// Un appelant non authentifie ne detient rien - et non « tout », qui serait le defaut d'un test
/// ecrit a l'envers.
/// </summary>
public sealed class HttpCurrentPermissions(IHttpContextAccessor accessor) : ICurrentPermissions
{
    public bool Has(string permissionKey) =>
        accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user && user.HasPermission(permissionKey);
}
