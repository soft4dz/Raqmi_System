using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Journal des anomalies.
///
/// TROIS CLES, ET LA TROISIEME EST SEPAREE A DESSEIN. Declarer, affecter et corriger relevent de
/// <c>quality.anomaly.manage</c> ; CLOTURER - constater que la correction tient - releve d'une cle
/// distincte. Le geste qui ferme la boucle n'est pas celui qui la parcourt.
///
/// Le perimetre d'unite n'est pas porte ici : ces routes designent leurs objets par Guid, c'est
/// <c>AnomalyService</c> qui filtre chacune de ses requetes sur le perimetre du jeton.
/// </summary>
internal static class AnomalyEndpoints
{
    public static RouteGroupBuilder MapAnomalyEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/anomalies").WithTags("Anomalies");

        group.MapGet("", async (bool? includeClosed, IAnomalyService service, CancellationToken ct) =>
            (await service.GetAsync(includeClosed ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyRead);

        group.MapPost("", async (CreateAnomalyRequest request, IAnomalyService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyManage);

        group.MapPost("/{id:guid}/assignment", async (Guid id, AssignAnomalyRequest request, IAnomalyService service, HttpContext http, CancellationToken ct) =>
            (await service.AssignAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyManage);

        group.MapPost("/{id:guid}/correction", async (Guid id, CorrectAnomalyRequest request, IAnomalyService service, HttpContext http, CancellationToken ct) =>
            (await service.CorrectAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyManage);

        group.MapPost("/{id:guid}/closure", async (Guid id, CloseAnomalyRequest request, IAnomalyService service, HttpContext http, CancellationToken ct) =>
            (await service.CloseAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyClose);

        group.MapPost("/{id:guid}/dismissal", async (Guid id, DismissAnomalyRequest request, IAnomalyService service, HttpContext http, CancellationToken ct) =>
            (await service.DismissAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AnomalyClose);

        return api;
    }
}
