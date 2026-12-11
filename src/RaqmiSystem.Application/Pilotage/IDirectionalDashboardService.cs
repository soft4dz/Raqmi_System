using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord directionnel (module 24). Lecture pure, restreinte au PERIMETRE D'UNITES de
/// l'appelant : un compte restreint ne voit que ses unites (et un filtre d'unite hors perimetre
/// est refuse), un compte global les voit toutes.
/// </summary>
public interface IDirectionalDashboardService
{
    Task<ApplicationResult<DirectionalDashboardResponse>> GetDashboardAsync(
        DateOnly date,
        DirectionalPeriod period,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DirectionalUnitDetailResponse>> GetUnitDetailAsync(
        DateOnly date,
        string hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken);
}

/// <summary>Rend le tableau directionnel deja calcule (et deja filtre par droits) en Excel ou en PDF.</summary>
public interface IDirectionalDashboardExporter
{
    DirectionalExportFile Export(DirectionalDashboardResponse dashboard, DirectionalExportFormat format, DateTimeOffset generatedAt);
}
