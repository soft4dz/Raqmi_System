using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.TechnicalMaintenance;

namespace RaqmiSystem.Application.TechnicalMaintenance;

public sealed record CreateEquipmentRequest(string HotelUnitCode, string Code, string Name, string Location, int? PreventiveIntervalDays, DateOnly? NextMaintenanceDate);
public sealed record ScheduleEquipmentRequest(int? PreventiveIntervalDays, DateOnly? NextMaintenanceDate);
public sealed record CreateWorkOrderRequest(Guid EquipmentId, string Description, MaintenancePriority Priority, bool IsPreventive, DateOnly DueDate);
public sealed record AssignWorkOrderRequest(string Technician, int Version);
public sealed record TransitionWorkOrderRequest(WorkOrderStatus Status, string? Resolution, int Version);
public sealed record EquipmentResponse(Guid Id, string HotelUnitCode, string Code, string Name, string Location, int? PreventiveIntervalDays, DateOnly? NextMaintenanceDate);
public sealed record WorkOrderResponse(Guid Id, Guid EquipmentId, string HotelUnitCode, string Description, MaintenancePriority Priority, bool IsPreventive, DateOnly DueDate, string? Technician, WorkOrderStatus Status, string? Resolution, int Version);
public interface ITechnicalMaintenanceService
{
    Task<IReadOnlyCollection<EquipmentResponse>> ListEquipmentAsync(string? hotelUnitCode, CancellationToken ct);
    Task<IReadOnlyCollection<WorkOrderResponse>> ListWorkOrdersAsync(string? hotelUnitCode, CancellationToken ct);
    Task<ApplicationResult<EquipmentResponse>> CreateEquipmentAsync(CreateEquipmentRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<EquipmentResponse>> ScheduleEquipmentAsync(Guid id, ScheduleEquipmentRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<WorkOrderResponse>> CreateWorkOrderAsync(CreateWorkOrderRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<WorkOrderResponse>> AssignAsync(Guid id, AssignWorkOrderRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<WorkOrderResponse>> TransitionAsync(Guid id, TransitionWorkOrderRequest request, OperationContext actor, CancellationToken ct);
}
