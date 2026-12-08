using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Mon espace (module 1.5).
///
/// UNE SEULE ROUTE, ET ELLE NE PREND AUCUN PARAMETRE. C'est le point : l'espace est celui de
/// l'appelant, et rien d'autre. Une route qui accepterait un nom d'utilisateur permettrait de lire
/// la charge de travail, les demandes et l'activite de n'importe qui - ce qui n'est pas un ecran
/// personnel mais un outil de surveillance, et personne ne l'a demande.
///
/// ELLE N'ECRIT RIEN. Tout se modifie dans le module d'origine : cet ecran regroupe, il ne
/// remplace pas. Les boutons y menent, ils n'agissent pas a la place.
/// </summary>
internal static class WorkspaceEndpoints
{
    public static RouteGroupBuilder MapWorkspaceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/workspace").WithTags("Mon espace");

        group.MapGet("/me", async (IWorkspaceService service, HttpContext http, CancellationToken ct) =>
            (await service.GetAsync(http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.WorkspaceRead);

        return api;
    }
}
