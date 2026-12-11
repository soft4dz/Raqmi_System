using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.TechnicalMaintenance;

public sealed class Equipment : AuditableEntity
{
    private Equipment() { }
    public Equipment(string hotelUnitCode, string code, string name, string location, int? preventiveIntervalDays, DateOnly? nextMaintenanceDate)
    {
        HotelUnitCode = Required(hotelUnitCode, 40).ToUpperInvariant();
        Code = Required(code, 40).ToUpperInvariant();
        Name = Required(name, 160);
        Location = Required(location, 160);
        SetSchedule(preventiveIntervalDays, nextMaintenanceDate);
    }
    public string HotelUnitCode { get; private set; } = "";
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Location { get; private set; } = "";
    public int? PreventiveIntervalDays { get; private set; }
    public DateOnly? NextMaintenanceDate { get; private set; }
    public void SetSchedule(int? interval, DateOnly? due)
    {
        if (interval is < 1 or > 3650 || interval.HasValue != due.HasValue)
            throw new ArgumentException("Indiquer une périodicité de 1 à 3650 jours et une prochaine échéance, ou laisser les deux vides.");
        PreventiveIntervalDays = interval;
        NextMaintenanceDate = due;
    }
    public void CompletePreventive(DateOnly completedOn)
    {
        if (PreventiveIntervalDays.HasValue) NextMaintenanceDate = completedOn.AddDays(PreventiveIntervalDays.Value);
    }
    internal static string Required(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max)
            throw new ArgumentException($"Un texte de 1 à {max} caractères est requis.");
        return value.Trim();
    }
}
