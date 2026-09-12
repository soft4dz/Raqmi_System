using RaqmiSystem.Application.Crm;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Pipeline de prospection.
///
/// GAGNER ET PERDRE ONT LEURS PROPRES ROUTES, distinctes du simple changement d'etape : ce sont
/// des fermetures definitives, et perdre exige un motif. Les faire passer par
/// <c>/stage</c> aurait permis de clore une affaire sans dire pourquoi, ce qui vide le pipeline de
/// son seul interet retrospectif.
/// </summary>
internal static class OpportunityEndpoints
{
    public static RouteGroupBuilder MapOpportunityEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/opportunities").WithTags("Prospection");

        group.MapGet("", async (bool? includeClosed, IOpportunityService service, CancellationToken ct) =>
            (await service.GetAsync(includeClosed ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityRead);

        group.MapPost("", async (CreateOpportunityRequest request, IOpportunityService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityManage);

        group.MapPost("/{id:guid}/stage", async (Guid id, MoveOpportunityRequest request, IOpportunityService service, HttpContext http, CancellationToken ct) =>
            (await service.MoveAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityManage);

        group.MapPost("/{id:guid}/next-action", async (Guid id, PlanNextActionRequest request, IOpportunityService service, HttpContext http, CancellationToken ct) =>
            (await service.PlanNextActionAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityManage);

        group.MapPost("/{id:guid}/win", async (Guid id, IOpportunityService service, HttpContext http, CancellationToken ct) =>
            (await service.WinAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityManage);

        group.MapPost("/{id:guid}/loss", async (Guid id, LoseOpportunityRequest request, IOpportunityService service, HttpContext http, CancellationToken ct) =>
            (await service.LoseAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.OpportunityManage);

        return api;
    }
}
