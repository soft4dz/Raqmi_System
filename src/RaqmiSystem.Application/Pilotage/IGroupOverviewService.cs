using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord du PDG (module 24.2), version complete : sections d'indicateurs du moteur
/// KPI, classement des unites, series de l'annee et alertes de direction. Lecture pure, restreinte
/// au PERIMETRE D'UNITES de l'appelant : un compte restreint ne lit que ses unites (un filtre hors
/// perimetre rend « introuvable »), un compte global les lit toutes.
/// </summary>
public interface IGroupOverviewService
{
    Task<ApplicationResult<GroupOverviewResponse>> GetOverviewAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken);
}

/// <summary>Rend le tableau du PDG deja calcule (et deja filtre par droits) en Excel ou en PDF.</summary>
public interface IGroupOverviewExporter
{
    GroupOverviewExportFile Export(GroupOverviewResponse dashboard, DirectionalExportFormat format, DateTimeOffset generatedAt);
}
