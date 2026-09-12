using RaqmiSystem.Application.TimeClock;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Pointeuses et badgeuses : declaration des boitiers, import des passages et rapprochement.
/// </summary>
internal static class TimeClockEndpoints
{
    public static RouteGroupBuilder MapTimeClockEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/timeclock").WithTags("Pointeuses");

        group.MapGet("/devices", async (bool? includeInactive, ITimeClockService service, CancellationToken ct) =>
            (await service.GetDevicesAsync(includeInactive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingRead);

        group.MapPost("/devices", async (CreateTimeClockDeviceRequest request, ITimeClockService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateDeviceAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingManage);

        group.MapGet("/imports", async (ITimeClockService service, CancellationToken ct) =>
            (await service.GetImportsAsync(ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingRead);

        group.MapPost("/imports", async (ImportClockingsRequest request, ITimeClockService service, HttpContext http, CancellationToken ct) =>
            (await service.ImportAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingManage);

        group.MapGet("/records", async (DateOnly businessDate, string? deviceCode, bool? onlyRejected, ITimeClockService service, CancellationToken ct) =>
            (await service.GetRecordsAsync(businessDate, deviceCode, onlyRejected ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingRead);

        group.MapPost("/records/{businessDate}/reconcile", async (DateOnly businessDate, ITimeClockService service, HttpContext http, CancellationToken ct) =>
            (await service.ReconcileAsync(businessDate, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ClockingManage);

        return api;
    }
}
