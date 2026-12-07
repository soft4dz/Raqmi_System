using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.TechnicalMaintenance;

public enum WorkOrderStatus { Open, Assigned, InProgress, Completed, Cancelled }
public enum MaintenancePriority { Low, Normal, Urgent }
public sealed class WorkOrder : AuditableEntity
{
    private WorkOrder() { }
    public WorkOrder(Equipment equipment, string description, MaintenancePriority priority, bool preventive, DateOnly dueDate)
    {
        if (!Enum.IsDefined(priority)) throw new ArgumentException("Priorité invalide.");
        EquipmentId = equipment.Id;
        HotelUnitCode = equipment.HotelUnitCode;
        Description = Equipment.Required(description, 2000);
        Priority = priority;
        IsPreventive = preventive;
        DueDate = dueDate;
    }
    public Guid EquipmentId { get; private set; }
    public string HotelUnitCode { get; private set; } = "";
    public string Description { get; private set; } = "";
    public MaintenancePriority Priority { get; private set; }
    public bool IsPreventive { get; private set; }
    public DateOnly DueDate { get; private set; }
    public string? Technician { get; private set; }
    public WorkOrderStatus Status { get; private set; }
    public string? Resolution { get; private set; }
    public DateOnly? CompletedOn { get; private set; }
    public int Version { get; private set; }
    public void Assign(string technician)
    {
        if (Status is WorkOrderStatus.Completed or WorkOrderStatus.Cancelled) throw new ArgumentException("Intervention clôturée.");
        Technician = Equipment.Required(technician, 160);
        if (Status == WorkOrderStatus.Open) Status = WorkOrderStatus.Assigned;
        Version++;
    }
    public void Transition(WorkOrderStatus status, string? resolution, DateOnly today)
    {
        var allowed = status switch
        {
            WorkOrderStatus.InProgress => Status == WorkOrderStatus.Assigned,
            WorkOrderStatus.Completed => Status == WorkOrderStatus.InProgress,
            WorkOrderStatus.Cancelled => Status is WorkOrderStatus.Open or WorkOrderStatus.Assigned or WorkOrderStatus.InProgress,
            _ => false
        };
        if (!allowed) throw new ArgumentException("Transition impossible : affecter, démarrer puis terminer l’intervention.");
        if (status is WorkOrderStatus.Completed or WorkOrderStatus.Cancelled) Resolution = Equipment.Required(resolution, 2000);
        Status = status;
        if (status == WorkOrderStatus.Completed) CompletedOn = today;
        Version++;
    }
}
