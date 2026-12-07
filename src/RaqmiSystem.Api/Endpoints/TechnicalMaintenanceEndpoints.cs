using RaqmiSystem.Application.TechnicalMaintenance;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

internal static class TechnicalMaintenanceEndpoints
{
    public static RouteGroupBuilder MapTechnicalMaintenanceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/technical-maintenance").WithTags("Maintenance technique");
        group.MapGet("/equipment", async (string? hotelUnitCode, ITechnicalMaintenanceService service, CancellationToken ct) => Results.Ok(await service.ListEquipmentAsync(hotelUnitCode, ct)))
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceRead);
        group.MapGet("/orders", async (string? hotelUnitCode, ITechnicalMaintenanceService service, CancellationToken ct) => Results.Ok(await service.ListWorkOrdersAsync(hotelUnitCode, ct)))
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceRead);
        group.MapPost("/equipment", async (CreateEquipmentRequest request, ITechnicalMaintenanceService service, HttpContext http, CancellationToken ct) => (await service.CreateEquipmentAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceManage);
        group.MapPut("/equipment/{id:guid}/schedule", async (Guid id, ScheduleEquipmentRequest request, ITechnicalMaintenanceService service, HttpContext http, CancellationToken ct) => (await service.ScheduleEquipmentAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceManage);
        group.MapPost("/orders", async (CreateWorkOrderRequest request, ITechnicalMaintenanceService service, HttpContext http, CancellationToken ct) => (await service.CreateWorkOrderAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceManage);
        group.MapPut("/orders/{id:guid}/assignment", async (Guid id, AssignWorkOrderRequest request, ITechnicalMaintenanceService service, HttpContext http, CancellationToken ct) => (await service.AssignAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceManage);
        group.MapPut("/orders/{id:guid}/status", async (Guid id, TransitionWorkOrderRequest request, ITechnicalMaintenanceService service, HttpContext http, CancellationToken ct) => (await service.TransitionAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TechnicalMaintenanceManage);
        return api;
    }
}
