using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Approvals;

/// <summary>
/// Serveur de « Mes délégations » (module 1.9, voir <see cref="IApprovalDelegationService"/>).
///
/// Le domaine (<see cref="ApprovalDelegation"/>) tient les règles qui ne regardent que la ligne :
/// comptes distincts, période, 90 jours, pas de départ dans le passé, rôle de validation connu.
/// Ce service tient celles qui demandent de lire la base :
/// <list type="bullet">
///   <item>le délégant détient EN PROPRE le rôle délégué (ou, pour « tous », au moins un rôle de
///         validation) - un rôle reçu par délégation ne se redélègue pas ;</item>
///   <item>le délégataire est actif et peut déjà décider des validations. La délégation lui prête
///         un rôle, pas l'accès aux écrans : sans la permission de décider, elle ne lui ouvrirait
///         rien, et le lui laisser croire serait pire que de refuser ;</item>
///   <item>le périmètre d'unités du délégataire couvre celui du délégant : on ne confie pas à
///         quelqu'un des décisions sur des unités qu'il ne voit pas ;</item>
///   <item>pas deux délégations du même délégant au même délégataire pour un même rôle et des
///         jours communs.</item>
/// </list>
/// </summary>
public sealed class ApprovalDelegationService(
    RaqmiDbContext dbContext,
    ICurrentPermissions permissions,
    IUnitScopeProvider unitScopes,
    INotificationDispatcher notifications,
    IAuditLogWriter auditLogWriter) : IApprovalDelegationService
{
    private const string AuditEntityName = "approvals.delegations";

    private const string AccountRequired = "Compte introuvable.";

    private const string DelegationNotFound = "Délégation introuvable.";

    public async Task<ApplicationResult<ApprovalDelegationsResponse>> GetAsync(
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<ApprovalDelegationsResponse>.NotFound(AccountRequired);
        }

        var today = BusinessClock.DateOf(DateTimeOffset.UtcNow);
        var canManageOthers = permissions.Has(PermissionCatalog.WorkflowDelegationManage);

        var query = dbContext.Set<ApprovalDelegation>().AsNoTracking();

        if (!canManageOthers)
        {
            query = query.Where(delegation => delegation.DelegatorUserId == userId || delegation.DelegateUserId == userId);
        }

        var delegations = await query.ToArrayAsync(cancellationToken);

        var accountIds = delegations
            .SelectMany(delegation => new[] { delegation.DelegatorUserId, delegation.DelegateUserId })
            .Distinct()
            .ToArray();

        var accounts = await dbContext.Users
            .AsNoTracking()
            .Where(user => accountIds.Contains(user.Id))
            .Select(user => new { user.Id, user.UserName, user.DisplayName })
            .ToDictionaryAsync(user => user.Id, cancellationToken);

        var rows = delegations
            .OrderBy(delegation => StatusRank(delegation.StatusOn(today)))
            .ThenByDescending(delegation => delegation.StartsOn)
            .ThenBy(delegation => delegation.Id)
            .Select(delegation => Map(
                delegation,
                accounts.TryGetValue(delegation.DelegatorUserId, out var delegator) ? (delegator.UserName, delegator.DisplayName) : ("?", "?"),
                accounts.TryGetValue(delegation.DelegateUserId, out var delegate_) ? (delegate_.UserName, delegate_.DisplayName) : ("?", "?"),
                today,
                CanRevoke(delegation, userId, canManageOthers, today)))
            .ToArray();

        // Délégants proposables : soi-même si l'on détient un rôle de validation en propre, et
        // tout compte actif qui en détient un pour qui gère les délégations des autres.
        var deciders = await ApprovalDelegationLookup.DirectDeciderRolesAsync(
            dbContext,
            canManageOthers ? null : [userId],
            activeOnly: true,
            cancellationToken);

        var delegators = deciders
            .Select(pair => new DelegationAccountOption(pair.Value.UserName, pair.Value.DisplayName, pair.Value.Roles))
            .OrderBy(option => option.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        // Délégataires proposables, seulement à qui peut déléguer : la liste des comptes qui
        // décident n'a pas à être montrée à tout le personnel.
        var delegates = delegators.Length == 0
            ? []
            : (await LoadEligibleDelegatesAsync(cancellationToken))
                .Select(account => new DelegationAccountOption(account.UserName, account.DisplayName, []))
                .OrderBy(option => option.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

        return ApplicationResult<ApprovalDelegationsResponse>.Success(new ApprovalDelegationsResponse(
            rows,
            delegators,
            delegates,
            canManageOthers,
            ApprovalDelegation.MaxDays,
            today,
            actor.UserName));
    }

    public async Task<ApplicationResult<ApprovalDelegationResponse>> CreateAsync(
        CreateApprovalDelegationRequest request,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } actorId)
        {
            return ApplicationResult<ApprovalDelegationResponse>.NotFound(AccountRequired);
        }

        var now = DateTimeOffset.UtcNow;
        var today = BusinessClock.DateOf(now);

        // ------------------------------------------------------------------ délégant
        var delegatorName = string.IsNullOrWhiteSpace(request.DelegatorUserName)
            ? actor.UserName
            : request.DelegatorUserName.Trim();

        var delegator = await FindUserAsync(delegatorName, cancellationToken);

        if (delegator is null)
        {
            return Validation($"Le compte délégant « {delegatorName} » n'existe pas.");
        }

        var forSomeoneElse = delegator.Id != actorId;

        if (forSomeoneElse && !permissions.Has(PermissionCatalog.WorkflowDelegationManage))
        {
            // L'API refuse déjà ce cas (403) ; ce garde protège tout autre appelant du service.
            return Validation("Déléguer les validations d'un autre compte demande la permission « Gérer les délégations des autres ».");
        }

        if (!delegator.IsActive)
        {
            return Validation($"Le compte {delegator.UserName} est désactivé : il n'a plus de validations à déléguer.");
        }

        var delegatorRoles = (await ApprovalDelegationLookup.DirectDeciderRolesAsync(
                dbContext, [delegator.Id], activeOnly: true, cancellationToken))
            .TryGetValue(delegator.Id, out var held)
                ? held.Roles
                : [];

        if (delegatorRoles.Count == 0)
        {
            return Validation(forSomeoneElse
                ? $"{delegator.DisplayName} ne détient aucun rôle de validation : il n'y a rien à déléguer."
                : "Vous ne détenez aucun rôle de validation en propre : il n'y a rien à déléguer. Une délégation reçue ne se délègue pas à son tour.");
        }

        if (!string.IsNullOrWhiteSpace(request.Role)
            && !delegatorRoles.Contains(request.Role.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return Validation(forSomeoneElse
                ? $"{delegator.DisplayName} ne détient pas ce rôle en propre : il ne peut pas le déléguer."
                : "Vous ne détenez pas ce rôle en propre : vous ne pouvez pas le déléguer.");
        }

        // ---------------------------------------------------------------- délégataire
        if (string.IsNullOrWhiteSpace(request.DelegateUserName))
        {
            return Validation("Choisissez le collègue à qui confier les validations.");
        }

        var delegate_ = await FindUserAsync(request.DelegateUserName.Trim(), cancellationToken);

        if (delegate_ is null || !delegate_.IsActive)
        {
            return Validation("Le délégataire doit être un compte actif.");
        }

        if (delegate_.Id != delegator.Id)
        {
            var eligible = await LoadEligibleDelegatesAsync(cancellationToken);

            if (!eligible.Any(account => account.Id == delegate_.Id))
            {
                return Validation(
                    $"{delegate_.DisplayName} ne peut pas décider de validations : la délégation ne lui ouvrirait rien. " +
                    "Choisissez un compte qui détient la permission « Décider des validations ».");
            }

            var delegatorScope = await unitScopes.GetForUserAsync(delegator.Id, now, cancellationToken);
            var delegateScope = await unitScopes.GetForUserAsync(delegate_.Id, now, cancellationToken);

            if (!Covers(delegateScope, delegatorScope))
            {
                return Validation(
                    $"{delegate_.DisplayName} n'est pas affecté à toutes les unités de {delegator.DisplayName} : " +
                    "il déciderait sur des unités qu'il ne voit pas.");
            }
        }

        // ------------------------------------------------------------------ domaine
        ApprovalDelegation delegation;

        try
        {
            delegation = new ApprovalDelegation(
                delegator.Id,
                delegate_.Id,
                request.Role,
                request.StartsOn,
                request.EndsOn,
                request.Reason,
                today);
        }
        catch (ArgumentException exception)
        {
            return Validation(StripParameterName(exception));
        }

        var existing = await dbContext.Set<ApprovalDelegation>()
            .AsNoTracking()
            .Where(current => current.DelegatorUserId == delegator.Id
                && current.DelegateUserId == delegate_.Id
                && current.RevokedAt == null
                && current.EndsOn >= today)
            .ToArrayAsync(cancellationToken);

        if (existing.Any(current => current.Overlaps(delegation.Role, delegation.StartsOn, delegation.EndsOn)))
        {
            return ApplicationResult<ApprovalDelegationResponse>.Conflict(
                $"Une délégation de {delegator.DisplayName} à {delegate_.DisplayName} couvre déjà une partie de ces jours pour ce rôle. " +
                "Révoquez-la d'abord, ou choisissez d'autres dates.");
        }

        delegation.MarkCreated(actor.UserName, now);
        dbContext.Add(delegation);

        await notifications.NotifyAsync(
            new NotifyRequest(
                delegate_.UserName,
                $"{delegator.DisplayName} vous confie ses validations",
                $"Du {delegation.StartsOn:dd/MM/yyyy} au {delegation.EndsOn:dd/MM/yyyy}, " +
                $"{await DescribeRoleAsync(delegation.Role, cancellationToken)}. " +
                "Les étapes concernées apparaissent dans « Workflows & validations », marquées « par délégation ».",
                AlertSeverity.Information,
                AlertSourceKind.Event,
                delegation.Id),
            actor,
            cancellationToken);

        await WriteAuditAsync(
            "approvals.delegation.created",
            delegation.Id,
            actor,
            new
            {
                Delegator = delegator.UserName,
                Delegate = delegate_.UserName,
                Role = delegation.Role ?? "*",
                delegation.StartsOn,
                delegation.EndsOn,
                delegation.Reason,
                OnBehalfOfAbsent = forSomeoneElse
            },
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<ApprovalDelegationResponse>.Success(Map(
            delegation,
            (delegator.UserName, delegator.DisplayName),
            (delegate_.UserName, delegate_.DisplayName),
            today,
            canRevoke: true));
    }

    public async Task<ApplicationResult<ApprovalDelegationResponse>> RevokeAsync(
        Guid id,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } actorId)
        {
            return ApplicationResult<ApprovalDelegationResponse>.NotFound(AccountRequired);
        }

        var delegation = await dbContext.Set<ApprovalDelegation>()
            .SingleOrDefaultAsync(current => current.Id == id, cancellationToken);

        var canManageOthers = permissions.Has(PermissionCatalog.WorkflowDelegationManage);

        // Une délégation qui ne vous concerne pas n'existe pas pour vous : la réponse ne dit pas
        // si l'identifiant désigne la délégation d'un autre.
        if (delegation is null
            || (!canManageOthers && delegation.DelegatorUserId != actorId && delegation.DelegateUserId != actorId))
        {
            return ApplicationResult<ApprovalDelegationResponse>.NotFound(DelegationNotFound);
        }

        if (!canManageOthers && delegation.DelegatorUserId != actorId)
        {
            return Validation("Seul le délégant, ou un administrateur, peut révoquer cette délégation.");
        }

        var now = DateTimeOffset.UtcNow;
        var today = BusinessClock.DateOf(now);

        try
        {
            delegation.Revoke(actor.UserName, now, today);
        }
        catch (InvalidOperationException exception)
        {
            return ApplicationResult<ApprovalDelegationResponse>.Conflict(exception.Message);
        }

        var accounts = await dbContext.Users
            .AsNoTracking()
            .Where(user => user.Id == delegation.DelegatorUserId || user.Id == delegation.DelegateUserId)
            .Select(user => new { user.Id, user.UserName, user.DisplayName })
            .ToDictionaryAsync(user => user.Id, cancellationToken);

        var delegator = accounts[delegation.DelegatorUserId];
        var delegate_ = accounts[delegation.DelegateUserId];

        await notifications.NotifyAsync(
            new NotifyRequest(
                delegate_.UserName,
                $"La délégation de {delegator.DisplayName} est révoquée",
                $"Vous ne décidez plus pour son compte depuis le {today:dd/MM/yyyy}.",
                AlertSeverity.Information,
                AlertSourceKind.Event,
                delegation.Id),
            actor,
            cancellationToken);

        await WriteAuditAsync(
            "approvals.delegation.revoked",
            delegation.Id,
            actor,
            new
            {
                Delegator = delegator.UserName,
                Delegate = delegate_.UserName,
                Role = delegation.Role ?? "*",
                delegation.StartsOn,
                delegation.EndsOn
            },
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<ApprovalDelegationResponse>.Success(Map(
            delegation,
            (delegator.UserName, delegator.DisplayName),
            (delegate_.UserName, delegate_.DisplayName),
            today,
            canRevoke: false));
    }

    /// <summary>
    /// Les comptes actifs qui peuvent décider des validations : ceux dont un rôle porte la clé
    /// de décision, sous son nom historique ou cible (même règle que la politique d'autorisation
    /// des routes de décision).
    /// </summary>
    private async Task<IReadOnlyList<(Guid Id, string UserName, string DisplayName)>> LoadEligibleDelegatesAsync(
        CancellationToken cancellationToken)
    {
        var decideKeys = PermissionRegistry.AcceptedClaims(PermissionCatalog.ApprovalsDecide)
            .Select(key => key.ToLowerInvariant())
            .ToArray();

        var accounts = await dbContext.Set<UserRole>()
            .AsNoTracking()
            .Where(link => link.User.IsActive
                && link.Role.Permissions.Any(granted => decideKeys.Contains(granted.Permission.Key)))
            .Select(link => new { link.UserId, link.User.UserName, link.User.DisplayName })
            .Distinct()
            .ToArrayAsync(cancellationToken);

        return accounts
            .Select(account => (account.UserId, account.UserName, account.DisplayName))
            .ToArray();
    }

    private Task<User?> FindUserAsync(string userName, CancellationToken cancellationToken)
    {
        // Même normalisation que la connexion (AuthenticationService) : la colonne indexée, sans
        // fonction appliquée à la colonne.
        var normalized = userName.Trim().ToUpperInvariant();

        return dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(user => user.NormalizedUserName == normalized, cancellationToken);
    }

    private async Task<string> DescribeRoleAsync(string? role, CancellationToken cancellationToken)
    {
        if (role is null)
        {
            return "pour tous ses rôles de validation";
        }

        var displayName = await dbContext.Set<Role>()
            .AsNoTracking()
            .Where(current => current.Name == role)
            .Select(current => current.DisplayName)
            .FirstOrDefaultAsync(cancellationToken);

        return $"pour le rôle « {displayName ?? role} »";
    }

    /// <summary>
    /// Le périmètre du délégataire couvre-t-il celui du délégant ? Un global couvre tout ; un
    /// restreint ne couvre jamais un global, et couvre un restreint dont il contient chaque unité.
    /// </summary>
    private static bool Covers(IUnitScope delegateScope, IUnitScope delegatorScope)
    {
        if (delegateScope.IsGlobal)
        {
            return true;
        }

        return !delegatorScope.IsGlobal
            && delegatorScope.AllowedUnitCodes.All(delegateScope.Allows);
    }

    private static bool CanRevoke(ApprovalDelegation delegation, Guid userId, bool canManageOthers, DateOnly today)
    {
        var status = delegation.StatusOn(today);

        return status is ApprovalDelegationStatus.Active or ApprovalDelegationStatus.Upcoming
            && (canManageOthers || delegation.DelegatorUserId == userId);
    }

    // Les délégations en cours d'abord, puis celles à venir, puis l'historique.
    private static int StatusRank(ApprovalDelegationStatus status) => status switch
    {
        ApprovalDelegationStatus.Active => 0,
        ApprovalDelegationStatus.Upcoming => 1,
        ApprovalDelegationStatus.Expired => 2,
        _ => 3
    };

    private static ApprovalDelegationResponse Map(
        ApprovalDelegation delegation,
        (string UserName, string DisplayName) delegator,
        (string UserName, string DisplayName) delegate_,
        DateOnly today,
        bool canRevoke)
    {
        return new ApprovalDelegationResponse(
            delegation.Id,
            delegator.UserName,
            delegator.DisplayName,
            delegate_.UserName,
            delegate_.DisplayName,
            delegation.Role,
            delegation.StartsOn,
            delegation.EndsOn,
            delegation.Reason,
            delegation.StatusOn(today),
            delegation.CreatedAt,
            delegation.CreatedBy,
            delegation.RevokedAt,
            delegation.RevokedBy,
            canRevoke);
    }

    private static ApplicationResult<ApprovalDelegationResponse> Validation(string message) =>
        ApplicationResult<ApprovalDelegationResponse>.Validation(message);

    // ArgumentException ajoute « (Parameter 'x') » au message : l'utilisateur n'a pas à le lire.
    private static string StripParameterName(ArgumentException exception) =>
        exception.ParamName is null
            ? exception.Message
            : exception.Message.Replace($" (Parameter '{exception.ParamName}')", string.Empty, StringComparison.Ordinal);

    private async Task WriteAuditAsync(
        string action,
        Guid entityId,
        OperationContext actor,
        object details,
        CancellationToken cancellationToken)
    {
        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                actor.UserId,
                actor.UserName,
                action,
                AuditEntityName,
                entityId.ToString(),
                actor.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }
}
