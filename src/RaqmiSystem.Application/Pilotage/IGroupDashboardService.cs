using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Module 24.2 - Dashboard PDG, premiere forme (route <c>pilotage/group-dashboard</c>, conservee
/// pour compatibilite ; l'ecran lit desormais <see cref="IGroupOverviewService"/>). Les unites
/// lues sont restreintes au PERIMETRE de l'appelant : un compte restreint ne voit ni les unites ni
/// les totaux des autres. Pure agregation des autres modules - aucune table propre, aucune ecriture.
/// </summary>
public interface IGroupDashboardService
{
    Task<ApplicationResult<GroupDashboardResponse>> GetGroupDashboardAsync(
        DateOnly from,
        DateOnly to,
        IUnitScope scope,
        CancellationToken cancellationToken);
}
