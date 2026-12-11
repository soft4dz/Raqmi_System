using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Approvals;

/// <summary>Un rôle de validation prêté à un délégataire, avec le délégant qui le prête.</summary>
internal sealed record DelegatedRole(Guid DelegationId, string DelegatorUserName, string Role);

/// <summary>
/// La seule lecture qui dise « quels rôles me sont prêtés aujourd'hui ? ». La file « en attente
/// de ma décision » et la décision elle-même la partagent, pour ne jamais montrer une étape qu'on
/// refuserait ensuite de laisser décider - ni l'inverse.
///
/// Le rôle prêté est celui que le délégant détient EN PROPRE au moment de la lecture, et le
/// délégant doit être actif : c'est ce qui empêche la délégation en chaîne (un délégataire ne
/// détient pas ce qu'on lui prête) et ce qui l'éteint d'elle-même quand le délégant perd le rôle
/// ou quitte l'établissement.
/// </summary>
internal static class ApprovalDelegationLookup
{
    public static async Task<IReadOnlyList<DelegatedRole>> RolesLentToAsync(
        RaqmiDbContext dbContext,
        Guid delegateUserId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var delegations = await dbContext.Set<ApprovalDelegation>()
            .AsNoTracking()
            .Where(delegation => delegation.DelegateUserId == delegateUserId
                && delegation.RevokedAt == null
                && delegation.StartsOn <= today
                && delegation.EndsOn >= today)
            .ToArrayAsync(cancellationToken);

        if (delegations.Length == 0)
        {
            return [];
        }

        var delegatorIds = delegations.Select(delegation => delegation.DelegatorUserId).Distinct().ToArray();

        var directRoles = await DirectDeciderRolesAsync(dbContext, delegatorIds, activeOnly: true, cancellationToken);

        // Ordre stable : la plus ancienne délégation d'abord, puis le nom du délégant. Quand deux
        // délégants prêtent le même rôle, c'est toujours le même qui est retenu pour une décision.
        return delegations
            .OrderBy(delegation => delegation.StartsOn)
            .ThenBy(delegation => delegation.Id)
            .SelectMany(delegation => directRoles.TryGetValue(delegation.DelegatorUserId, out var account)
                ? account.Roles
                    .Where(delegation.Covers)
                    .Select(role => new DelegatedRole(delegation.Id, account.UserName, role))
                : [])
            .ToArray();
    }

    /// <summary>
    /// Les rôles de validation (<see cref="RoleCatalog.ApprovalDeciderRoles"/>) que chaque compte
    /// détient en propre, par identifiant. Un compte sans aucun de ces rôles est absent du
    /// résultat.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, (string UserName, string DisplayName, IReadOnlyList<string> Roles)>> DirectDeciderRolesAsync(
        RaqmiDbContext dbContext,
        IReadOnlyCollection<Guid>? userIds,
        bool activeOnly,
        CancellationToken cancellationToken)
    {
        var deciderRoles = RoleCatalog.ApprovalDeciderRoles.ToArray();

        var query = dbContext.Set<UserRole>()
            .AsNoTracking()
            .Where(link => deciderRoles.Contains(link.Role.Name));

        if (userIds is not null)
        {
            query = query.Where(link => userIds.Contains(link.UserId));
        }

        if (activeOnly)
        {
            query = query.Where(link => link.User.IsActive);
        }

        var links = await query
            .Select(link => new { link.UserId, link.User.UserName, link.User.DisplayName, RoleName = link.Role.Name })
            .ToArrayAsync(cancellationToken);

        return links
            .GroupBy(link => link.UserId)
            .ToDictionary(
                group => group.Key,
                group => (
                    group.First().UserName,
                    group.First().DisplayName,
                    (IReadOnlyList<string>)RoleCatalog.ApprovalDeciderRoles
                        .Where(role => group.Any(link => string.Equals(link.RoleName, role, StringComparison.OrdinalIgnoreCase)))
                        .ToArray()));
    }
}
