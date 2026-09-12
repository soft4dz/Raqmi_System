using RaqmiSystem.Application.Marina;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// PortMaster : emplacements, bateaux et contrats d'amarrage.
///
/// Trois cles, et la troisieme est separee des deux autres a dessein : tenir le referentiel du
/// port (creer un emplacement, enregistrer un bateau) n'est pas le meme geste que SIGNER un
/// contrat d'amarrage, qui engage une place et un tarif.
///
/// Le perimetre d'unite n'est pas porte ici - ces routes designent leurs objets par Guid : c'est
/// <c>MarinaService</c> qui filtre chacune de ses requetes sur le perimetre du jeton.
/// </summary>
internal static class MarinaEndpoints
{
    public static RouteGroupBuilder MapMarinaEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/marina").WithTags("PortMaster");

        group.MapGet("/berths", async (bool? includeInactive, IMarinaService service, CancellationToken ct) =>
            (await service.GetBerthsAsync(includeInactive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaRead);

        group.MapPost("/berths", async (CreateBerthRequest request, IMarinaService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateBerthAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaManage);

        group.MapGet("/vessels", async (IMarinaService service, CancellationToken ct) =>
            (await service.GetVesselsAsync(ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaRead);

        group.MapPost("/vessels", async (CreateVesselRequest request, IMarinaService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateVesselAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaManage);

        group.MapGet("/assignments", async (bool? onlyActive, IMarinaService service, CancellationToken ct) =>
            (await service.GetAssignmentsAsync(onlyActive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaRead);

        group.MapPost("/assignments", async (CreateBerthAssignmentRequest request, IMarinaService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAssignmentAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaContract);

        group.MapPost("/assignments/{id:guid}/end", async (Guid id, EndBerthAssignmentRequest request, IMarinaService service, HttpContext http, CancellationToken ct) =>
            (await service.EndAssignmentAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaContract);

        group.MapPost("/assignments/{id:guid}/cancel", async (Guid id, CancelBerthAssignmentRequest request, IMarinaService service, HttpContext http, CancellationToken ct) =>
            (await service.CancelAssignmentAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.MarinaContract);

        return api;
    }
}
