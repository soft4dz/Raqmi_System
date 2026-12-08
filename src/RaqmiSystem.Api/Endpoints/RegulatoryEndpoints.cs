using RaqmiSystem.Application.Regulatory;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Veille juridique et reglementaire : registre des textes suivis et de leurs echeances.
/// </summary>
internal static class RegulatoryEndpoints
{
    public static RouteGroupBuilder MapRegulatoryEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/regulatory").WithTags("Veille juridique");

        group.MapGet("/texts", async (bool? includeArchived, IRegulatoryWatchService service, CancellationToken ct) =>
            (await service.GetTextsAsync(includeArchived ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryRead);

        group.MapPost("/texts", async (CreateRegulatoryTextRequest request, IRegulatoryWatchService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateTextAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryManage);

        group.MapPost("/texts/{id:guid}/assessment", async (Guid id, AssessRegulatoryTextRequest request, IRegulatoryWatchService service, HttpContext http, CancellationToken ct) =>
            (await service.AssessTextAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryManage);

        group.MapPost("/texts/{id:guid}/archive", async (Guid id, IRegulatoryWatchService service, HttpContext http, CancellationToken ct) =>
            (await service.ArchiveTextAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryManage);

        group.MapGet("/deadlines", async (bool? onlyOpen, IRegulatoryWatchService service, CancellationToken ct) =>
            (await service.GetDeadlinesAsync(onlyOpen ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryRead);

        group.MapPost("/deadlines", async (CreateComplianceDeadlineRequest request, IRegulatoryWatchService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateDeadlineAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryManage);

        group.MapPost("/deadlines/{id:guid}/settle", async (Guid id, SettleComplianceDeadlineRequest request, IRegulatoryWatchService service, HttpContext http, CancellationToken ct) =>
            (await service.SettleDeadlineAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.RegulatoryManage);

        return api;
    }
}
