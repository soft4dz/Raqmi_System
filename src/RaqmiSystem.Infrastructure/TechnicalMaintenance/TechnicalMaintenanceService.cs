using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.TechnicalMaintenance;
using RaqmiSystem.Domain.TechnicalMaintenance;
using RaqmiSystem.Infrastructure.Persistence;
using System.Text.Json;

namespace RaqmiSystem.Infrastructure.TechnicalMaintenance;

public sealed class TechnicalMaintenanceService(RaqmiDbContext db, ICurrentUnitScope currentScope, IAuditLogWriter audit) : ITechnicalMaintenanceService
{
    private IQueryable<Equipment> EquipmentQuery(string? unit = null)
    {
        var q = db.Set<Equipment>().AsQueryable();
        if (!currentScope.Scope.IsGlobal) { var codes = currentScope.Scope.AllowedUnitCodes.ToArray(); q = q.Where(x => codes.Contains(x.HotelUnitCode)); }
        if (!string.IsNullOrWhiteSpace(unit)) { var code = unit.Trim().ToUpperInvariant(); q = q.Where(x => x.HotelUnitCode == code); }
        return q;
    }
    private IQueryable<WorkOrder> OrderQuery(string? unit = null)
    {
        var q = db.Set<WorkOrder>().AsQueryable();
        if (!currentScope.Scope.IsGlobal) { var codes = currentScope.Scope.AllowedUnitCodes.ToArray(); q = q.Where(x => codes.Contains(x.HotelUnitCode)); }
        if (!string.IsNullOrWhiteSpace(unit)) { var code = unit.Trim().ToUpperInvariant(); q = q.Where(x => x.HotelUnitCode == code); }
        return q;
    }
    public async Task<IReadOnlyCollection<EquipmentResponse>> ListEquipmentAsync(string? hotelUnitCode, CancellationToken ct) =>
        (await EquipmentQuery(hotelUnitCode).AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(Map).ToArray();
    public async Task<IReadOnlyCollection<WorkOrderResponse>> ListWorkOrdersAsync(string? hotelUnitCode, CancellationToken ct) =>
        (await OrderQuery(hotelUnitCode).AsNoTracking().OrderBy(x => x.DueDate).ToListAsync(ct)).Select(Map).ToArray();

    public async Task<ApplicationResult<EquipmentResponse>> CreateEquipmentAsync(CreateEquipmentRequest r, OperationContext actor, CancellationToken ct)
    {
        try
        {
            var e = new Equipment(r.HotelUnitCode, r.Code, r.Name, r.Location, r.PreventiveIntervalDays, r.NextMaintenanceDate);
            if (!currentScope.Scope.Allows(e.HotelUnitCode) || !await db.HotelUnits.AnyAsync(x => x.Code == e.HotelUnitCode && x.IsActive, ct))
                return ApplicationResult<EquipmentResponse>.NotFound("Unité introuvable ou inaccessible.");
            if (await db.Set<Equipment>().AnyAsync(x => x.HotelUnitCode == e.HotelUnitCode && x.Code == e.Code, ct))
                return ApplicationResult<EquipmentResponse>.Conflict("Ce code équipement existe déjà dans cette unité.");
            e.MarkCreated(actor.UserName, DateTimeOffset.UtcNow); db.Add(e);
            await Log("maintenance.equipment.create", e.Id, Map(e), actor, ct);
            return ApplicationResult<EquipmentResponse>.Success(Map(e));
        }
        catch (ArgumentException ex) { return ApplicationResult<EquipmentResponse>.Validation(ex.Message); }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation()) { db.ChangeTracker.Clear(); return ApplicationResult<EquipmentResponse>.Conflict("Ce code équipement existe déjà dans cette unité."); }
    }
    public async Task<ApplicationResult<EquipmentResponse>> ScheduleEquipmentAsync(Guid id, ScheduleEquipmentRequest r, OperationContext actor, CancellationToken ct)
    {
        var e = await EquipmentQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return ApplicationResult<EquipmentResponse>.NotFound("Équipement introuvable.");
        try { e.SetSchedule(r.PreventiveIntervalDays, r.NextMaintenanceDate); }
        catch (ArgumentException ex) { return ApplicationResult<EquipmentResponse>.Validation(ex.Message); }
        e.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await Log("maintenance.equipment.schedule", e.Id, Map(e), actor, ct);
        return ApplicationResult<EquipmentResponse>.Success(Map(e));
    }
    public async Task<ApplicationResult<WorkOrderResponse>> CreateWorkOrderAsync(CreateWorkOrderRequest r, OperationContext actor, CancellationToken ct)
    {
        var equipment = await EquipmentQuery().SingleOrDefaultAsync(x => x.Id == r.EquipmentId, ct);
        if (equipment is null) return ApplicationResult<WorkOrderResponse>.NotFound("Équipement introuvable.");
        if (r.IsPreventive && !equipment.PreventiveIntervalDays.HasValue) return ApplicationResult<WorkOrderResponse>.Validation("Configurer d’abord la périodicité de cet équipement.");
        if (r.IsPreventive && await OrderQuery().AnyAsync(x => x.EquipmentId == r.EquipmentId && x.IsPreventive && x.Status != WorkOrderStatus.Completed && x.Status != WorkOrderStatus.Cancelled, ct))
            return ApplicationResult<WorkOrderResponse>.Conflict("Une intervention préventive est déjà ouverte.");
        try
        {
            var order = new WorkOrder(equipment, r.Description, r.Priority, r.IsPreventive, r.DueDate);
            order.MarkCreated(actor.UserName, DateTimeOffset.UtcNow); db.Add(order);
            await Log("maintenance.order.create", order.Id, Map(order), actor, ct);
            return ApplicationResult<WorkOrderResponse>.Success(Map(order));
        }
        catch (ArgumentException ex) { return ApplicationResult<WorkOrderResponse>.Validation(ex.Message); }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation()) { db.ChangeTracker.Clear(); return ApplicationResult<WorkOrderResponse>.Conflict("Une intervention préventive est déjà ouverte."); }
    }
    public Task<ApplicationResult<WorkOrderResponse>> AssignAsync(Guid id, AssignWorkOrderRequest r, OperationContext actor, CancellationToken ct) =>
        Mutate(id, r.Version, actor, x => x.Assign(r.Technician), "maintenance.order.assign", ct);
    public Task<ApplicationResult<WorkOrderResponse>> TransitionAsync(Guid id, TransitionWorkOrderRequest r, OperationContext actor, CancellationToken ct) =>
        Mutate(id, r.Version, actor, x => x.Transition(r.Status, r.Resolution, DateOnly.FromDateTime(DateTime.UtcNow)), "maintenance.order.transition", ct);
    private async Task<ApplicationResult<WorkOrderResponse>> Mutate(Guid id, int version, OperationContext actor, Action<WorkOrder> change, string action, CancellationToken ct)
    {
        var order = await OrderQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (order is null) return ApplicationResult<WorkOrderResponse>.NotFound("Intervention introuvable.");
        if (version != order.Version) return ApplicationResult<WorkOrderResponse>.Conflict("Intervention modifiée par un autre utilisateur. Actualiser.");
        try { change(order); }
        catch (ArgumentException ex) { return ApplicationResult<WorkOrderResponse>.Validation(ex.Message); }
        order.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        if (order.IsPreventive && order.Status == WorkOrderStatus.Completed)
        {
            var equipment = await EquipmentQuery().SingleAsync(x => x.Id == order.EquipmentId, ct);
            equipment.CompletePreventive(order.CompletedOn!.Value); equipment.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        }
        try { await Log(action, order.Id, Map(order), actor, ct); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return ApplicationResult<WorkOrderResponse>.Conflict("Intervention modifiée par un autre utilisateur. Actualiser."); }
        return ApplicationResult<WorkOrderResponse>.Success(Map(order));
    }
    private Task Log(string action, Guid id, object details, OperationContext actor, CancellationToken ct) => audit.WriteAsync(new(actor.UserId, actor.UserName, action, "TechnicalMaintenance", id.ToString(), actor.IpAddress, JsonSerializer.Serialize(details)), ct);
    private static EquipmentResponse Map(Equipment x) => new(x.Id, x.HotelUnitCode, x.Code, x.Name, x.Location, x.PreventiveIntervalDays, x.NextMaintenanceDate);
    private static WorkOrderResponse Map(WorkOrder x) => new(x.Id, x.EquipmentId, x.HotelUnitCode, x.Description, x.Priority, x.IsPreventive, x.DueDate, x.Technician, x.Status, x.Resolution, x.Version);
}
