using RaqmiSystem.Application.Assets;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Registre des immobilisations et plans d'amortissement.
///
/// Le plan est une ROUTE DE LECTURE et non une donnee stockee : chaque appel le recalcule depuis
/// le bien. C'est ce qui garantit qu'il suit une correction de duree d'usage sans rattrapage.
/// </summary>
internal static class FixedAssetEndpoints
{
    public static RouteGroupBuilder MapFixedAssetEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/fixed-assets").WithTags("Immobilisations");

        group.MapGet("", async (bool? includeDisposed, IFixedAssetService service, CancellationToken ct) =>
            (await service.GetAsync(includeDisposed ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.FixedAssetRead);

        group.MapGet("/{id:guid}/schedule", async (Guid id, IFixedAssetService service, CancellationToken ct) =>
            (await service.GetScheduleAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.FixedAssetRead);

        group.MapPost("", async (CreateFixedAssetRequest request, IFixedAssetService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.FixedAssetManage);

        group.MapPost("/{id:guid}/disposal", async (Guid id, DisposeFixedAssetRequest request, IFixedAssetService service, HttpContext http, CancellationToken ct) =>
            (await service.DisposeAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.FixedAssetManage);

        return api;
    }
}
