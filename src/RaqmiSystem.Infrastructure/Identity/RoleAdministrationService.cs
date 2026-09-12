using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;
using System.Data;
using System.Text.Json;

namespace RaqmiSystem.Infrastructure.Identity;

/// <summary>
/// Server side of the role administration module. See <see cref="IRoleAdministrationService"/> for
/// the four rules; they are implemented here rather than in the endpoints so that no caller - HTTP
/// client, desktop screen, or another service - can reach a mutation without crossing them.
/// </summary>
public sealed class RoleAdministrationService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter) : IRoleAdministrationService
{
    private const string AuditEntityName = "security.roles";

    /// <summary>
    /// The permissions without which the installation becomes unadministrable. They are the two
    /// keys that open the administration modules themselves: lose every active holder of one and
    /// no one can grant it back, because granting it is exactly what it protects.
    /// </summary>
    private static readonly string[] CriticalPermissions =
    [
        PermissionCatalog.RolesWrite,
        PermissionCatalog.UsersWrite
    ];

    private const string SystemRoleRefused =
        "Ce rôle est un rôle système : le semeur de sécurité en réécrit les permissions à chaque "
        + "exécution, une modification serait donc annulée en silence. Dupliquez-le en rôle "
        + "personnalisé et modifiez la copie.";

    private const string NameTakenRefused =
        "Un rôle porte déjà cette clé. La clé d'un rôle est définitive : choisissez-en une autre.";

    private const string ReservedNameRefused =
        "Cette clé est réservée aux rôles système du produit.";

    private const string InvalidKeyRefused =
        "La clé d'un rôle est en minuscules, sans accent ni espace, et sépare ses mots par un point "
        + "ou un tiret (exemple : « reception.nuit »).";

    private const string SelfRoleAdministrationRefused =
        "Vous ne pouvez pas retirer de ce rôle la gestion des rôles (roles.write) : c'est le seul "
        + "qui vous la donne, et vous ne pourriez plus la rétablir. Demandez-le à un autre "
        + "administrateur.";

    private const string ConcurrentAdministrationRefused =
        "Une autre modification des rôles a été validée au même instant : celle-ci a été annulée et "
        + "rien n'a été modifié. Rechargez la liste des rôles et recommencez.";

    // ------------------------------------------------------------------ lecture

    public async Task<IReadOnlyCollection<RoleAdministrationResponse>> ListAsync(
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Roles.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(role => role.IsActive);
        }

        // Le nombre de comptes ACTIFS porteurs est compte en base, dans la meme requete : le
        // ramener par un aller-retour supplementaire par role ferait N+1 sur un ecran qui en
        // liste une dizaine.
        return await query
            .OrderByDescending(role => role.IsSystem)
            .ThenBy(role => role.Name)
            .Select(role => new RoleAdministrationResponse(
                role.Id,
                role.Name,
                role.DisplayName,
                role.Description,
                role.IsSystem,
                role.IsActive,
                role.Permissions.Count,
                dbContext.Users.Count(user =>
                    user.IsActive && user.Roles.Any(link => link.RoleId == role.Id))))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<ApplicationResult<RoleDetailResponse>> GetAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var key = Normalize(name);

        if (!await dbContext.Roles.AsNoTracking().AnyAsync(role => role.Name == key, cancellationToken))
        {
            return ApplicationResult<RoleDetailResponse>.NotFound(NotFoundMessage(key));
        }

        return ApplicationResult<RoleDetailResponse>.Success(await LoadDetailAsync(key, cancellationToken));
    }

    // ------------------------------------------------------------------ creation

    public async Task<ApplicationResult<RoleDetailResponse>> CreateAsync(
        CreateRoleRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var key = Normalize(request.Name);

        if (!IsWellFormedKey(key))
        {
            return ApplicationResult<RoleDetailResponse>.Validation(InvalidKeyRefused);
        }

        // La clef est refusee meme si le role systeme correspondant n'a pas encore ete seme : un
        // role personnalise qui usurperait une clef systeme serait ECRASE au prochain semis.
        if (IsReservedKey(key))
        {
            return ApplicationResult<RoleDetailResponse>.Conflict(ReservedNameRefused);
        }

        if (await dbContext.Roles.AnyAsync(role => role.Name == key, cancellationToken))
        {
            return ApplicationResult<RoleDetailResponse>.Conflict(NameTakenRefused);
        }

        var wantedKeys = request.Permissions is not null
            ? Normalize(request.Permissions)
            : await CopiedPermissionsAsync(request.CopyFromRoleName, cancellationToken);

        if (wantedKeys is null)
        {
            return ApplicationResult<RoleDetailResponse>.NotFound(
                NotFoundMessage(Normalize(request.CopyFromRoleName ?? string.Empty)));
        }

        var permissions = await ResolveAsync(wantedKeys, cancellationToken);

        if (permissions is null)
        {
            return ApplicationResult<RoleDetailResponse>.Validation(
                UnknownPermissionMessage(wantedKeys, await KnownKeysAsync(cancellationToken)));
        }

        Role role;

        try
        {
            role = new Role(key, request.DisplayName, request.Description);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<RoleDetailResponse>.Validation(exception.Message);
        }

        var now = DateTimeOffset.UtcNow;
        role.MarkCreated(context.UserName, now);
        role.ReplacePermissions(permissions, now);

        dbContext.Roles.Add(role);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            // Deux creations de la meme clef au meme instant : l'index unique tranche, et le
            // perdant recoit le meme message que la verification d'avant-vol.
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<RoleDetailResponse>.Conflict(NameTakenRefused);
        }

        await AuditAsync(
            context,
            "role.created",
            role,
            new
            {
                role.Name,
                role.DisplayName,
                Permissions = permissions.Select(permission => permission.Key).Order(StringComparer.Ordinal).ToArray(),
                CopiedFrom = request.Permissions is null && !string.IsNullOrWhiteSpace(request.CopyFromRoleName)
                    ? Normalize(request.CopyFromRoleName)
                    : null
            },
            cancellationToken);

        return ApplicationResult<RoleDetailResponse>.Success(await LoadDetailAsync(role.Name, cancellationToken));
    }

    // ------------------------------------------------------------------ modifications

    public async Task<ApplicationResult<RoleDetailResponse>> UpdateAsync(
        string name,
        UpdateRoleRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var key = Normalize(name);
        var role = await FindTrackedAsync(key, cancellationToken);

        if (role is null)
        {
            return ApplicationResult<RoleDetailResponse>.NotFound(NotFoundMessage(key));
        }

        if (role.IsSystem)
        {
            return ApplicationResult<RoleDetailResponse>.Conflict(SystemRoleRefused);
        }

        var before = new { role.DisplayName, role.Description };

        try
        {
            role.Rename(request.DisplayName, request.Description);
        }
        catch (ArgumentException exception)
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<RoleDetailResponse>.Validation(exception.Message);
        }

        // Un renommage ne touche ni les permissions ni les comptes : aucune garde de verrouillage
        // ne s'y applique, et il n'a donc pas besoin de la transaction serialisable.
        role.MarkUpdated(context.UserName, DateTimeOffset.UtcNow);

        await AuditAsync(
            context,
            "role.updated",
            role,
            new { role.Name, Before = before, After = new { role.DisplayName, role.Description } },
            cancellationToken);

        return ApplicationResult<RoleDetailResponse>.Success(await LoadDetailAsync(role.Name, cancellationToken));
    }

    public async Task<ApplicationResult<RoleDetailResponse>> SetPermissionsAsync(
        string name,
        IReadOnlyCollection<string> permissions,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var key = Normalize(name);
        var role = await FindTrackedAsync(key, cancellationToken);

        if (role is null)
        {
            return ApplicationResult<RoleDetailResponse>.NotFound(NotFoundMessage(key));
        }

        if (role.IsSystem)
        {
            return ApplicationResult<RoleDetailResponse>.Conflict(SystemRoleRefused);
        }

        var wantedKeys = Normalize(permissions);
        var resolved = await ResolveAsync(wantedKeys, cancellationToken);

        if (resolved is null)
        {
            return ApplicationResult<RoleDetailResponse>.Validation(
                UnknownPermissionMessage(wantedKeys, await KnownKeysAsync(cancellationToken)));
        }

        var revoked = role.Permissions
            .Select(granted => granted.Permission.Key)
            .Except(wantedKeys, StringComparer.Ordinal)
            .ToArray();

        // Retirer roles.write du seul role qui la donne a l'appelant le prive du module par lequel
        // il agit - et personne ne peut se la rendre a soi-meme. La garde est nominative : elle ne
        // se confond pas avec celle du dernier porteur, car l'installation peut rester
        // administrable par quelqu'un d'autre pendant que l'appelant, lui, s'est ferme la porte.
        if (revoked.Contains(PermissionCatalog.RolesWrite, StringComparer.Ordinal)
            && await IsOnlyRoleAdministrationPathAsync(role.Id, context.UserId, cancellationToken))
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<RoleDetailResponse>.Validation(SelfRoleAdministrationRefused);
        }

        var atRisk = revoked.Intersect(CriticalPermissions, StringComparer.Ordinal).ToArray();

        return await RunGuardedMutationAsync(
            role,
            now =>
            {
                role.ReplacePermissions(resolved, now);
                role.MarkUpdated(context.UserName, now);
            },
            atRisk,
            context,
            "role.permissions.replaced",
            () => new
            {
                role.Name,
                Granted = wantedKeys.Order(StringComparer.Ordinal).ToArray(),
                Revoked = revoked.Order(StringComparer.Ordinal).ToArray()
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<RoleDetailResponse>> SetActiveAsync(
        string name,
        bool isActive,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var key = Normalize(name);
        var role = await FindTrackedAsync(key, cancellationToken);

        if (role is null)
        {
            return ApplicationResult<RoleDetailResponse>.NotFound(NotFoundMessage(key));
        }

        if (role.IsSystem)
        {
            return ApplicationResult<RoleDetailResponse>.Conflict(SystemRoleRefused);
        }

        if (role.IsActive == isActive)
        {
            return ApplicationResult<RoleDetailResponse>.Success(await LoadDetailAsync(role.Name, cancellationToken));
        }

        // Retirer un role du service n'est critique que dans le sens de la desactivation : le
        // reactiver ne peut que rendre des droits.
        var atRisk = isActive
            ? []
            : role.Permissions
                .Select(granted => granted.Permission.Key)
                .Intersect(CriticalPermissions, StringComparer.Ordinal)
                .ToArray();

        if (atRisk.Contains(PermissionCatalog.RolesWrite, StringComparer.Ordinal)
            && await IsOnlyRoleAdministrationPathAsync(role.Id, context.UserId, cancellationToken))
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<RoleDetailResponse>.Validation(SelfRoleAdministrationRefused);
        }

        return await RunGuardedMutationAsync(
            role,
            now =>
            {
                if (isActive)
                {
                    role.Activate();
                }
                else
                {
                    role.Deactivate();
                }

                role.MarkUpdated(context.UserName, now);
            },
            atRisk,
            context,
            isActive ? "role.activated" : "role.deactivated",
            () => new { role.Name, IsActive = isActive },
            cancellationToken);
    }

    // ------------------------------------------------------------------ gardes

    /// <summary>
    /// Applies a mutation that may remove the last active path to a critical permission.
    ///
    /// The invariant is not read BEFORE the mutation and trusted afterwards: two concurrent
    /// requests, each revoking users.write from a different role, would both read "another role
    /// still grants it", both pass, and the installation would be left with none. The mutation is
    /// therefore applied and flushed first, inside a Serializable transaction, and the invariant is
    /// re-read THROUGH that write - so the check answers the state about to be committed, not the
    /// one that preceded it. A violated invariant rolls the whole thing back.
    ///
    /// Serializable, and not the conditional-UPDATE claim the user module uses: what must hold here
    /// is a count over rows this transaction has just modified, which no single WHERE clause on one
    /// row can express. PostgreSQL aborts one of two conflicting transactions (SQLSTATE 40001);
    /// that abort is translated below into a retryable 409 rather than an escaping 500.
    /// </summary>
    private async Task<ApplicationResult<RoleDetailResponse>> RunGuardedMutationAsync(
        Role role,
        Action<DateTimeOffset> mutate,
        IReadOnlyCollection<string> criticalPermissionsAtRisk,
        OperationContext context,
        string auditAction,
        Func<object> auditDetails,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            var now = DateTimeOffset.UtcNow;

            mutate(now);
            await dbContext.SaveChangesAsync(cancellationToken);

            foreach (var permission in criticalPermissionsAtRisk)
            {
                if (!await AnyActiveHolderAsync(permission, cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    dbContext.ChangeTracker.Clear();

                    return ApplicationResult<RoleDetailResponse>.Validation(LastHolderMessage(permission));
                }
            }

            // WriteAsync valide le contexte : l'entree d'audit et la mutation partent ensemble.
            await AuditAsync(context, auditAction, role, auditDetails(), cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<RoleDetailResponse>.Conflict(ConcurrentAdministrationRefused);
        }

        return ApplicationResult<RoleDetailResponse>.Success(await LoadDetailAsync(role.Name, cancellationToken));
    }

    /// <summary>At least one ACTIVE account still reaches this permission through an ACTIVE role.</summary>
    private Task<bool> AnyActiveHolderAsync(string permissionKey, CancellationToken cancellationToken) =>
        dbContext.Users.AnyAsync(
            user => user.IsActive
                && user.Roles.Any(link => link.Role.IsActive
                    && link.Role.Permissions.Any(granted => granted.Permission.Key == permissionKey)),
            cancellationToken);

    /// <summary>
    /// True when <paramref name="roleId"/> is the caller's ONLY active path to roles.write. A null
    /// caller is the system context (seeding, migrations): it holds no role and is never locked out.
    /// </summary>
    private async Task<bool> IsOnlyRoleAdministrationPathAsync(
        Guid roleId,
        Guid? callerId,
        CancellationToken cancellationToken)
    {
        if (callerId is not { } userId)
        {
            return false;
        }

        var holdsItHere = await dbContext.Users.AnyAsync(
            user => user.Id == userId && user.Roles.Any(link => link.RoleId == roleId),
            cancellationToken);

        if (!holdsItHere)
        {
            return false;
        }

        return !await dbContext.Users.AnyAsync(
            user => user.Id == userId
                && user.Roles.Any(link => link.RoleId != roleId
                    && link.Role.IsActive
                    && link.Role.Permissions.Any(granted =>
                        granted.Permission.Key == PermissionCatalog.RolesWrite)),
            cancellationToken);
    }

    // ------------------------------------------------------------------ outils

    private Task<Role?> FindTrackedAsync(string key, CancellationToken cancellationToken) =>
        dbContext.Roles
            .Include(role => role.Permissions)
            .ThenInclude(granted => granted.Permission)
            .SingleOrDefaultAsync(role => role.Name == key, cancellationToken);

    private async Task<RoleDetailResponse> LoadDetailAsync(string key, CancellationToken cancellationToken)
    {
        var role = await dbContext.Roles
            .AsNoTracking()
            .Include(entity => entity.Permissions)
            .ThenInclude(granted => granted.Permission)
            .SingleAsync(entity => entity.Name == key, cancellationToken);

        var activeUsers = await dbContext.Users.CountAsync(
            user => user.IsActive && user.Roles.Any(link => link.RoleId == role.Id),
            cancellationToken);

        return new RoleDetailResponse(
            new RoleAdministrationResponse(
                role.Id,
                role.Name,
                role.DisplayName,
                role.Description,
                role.IsSystem,
                role.IsActive,
                role.Permissions.Count,
                activeUsers),
            role.Permissions
                .Select(granted => granted.Permission.Key)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    /// <summary>
    /// Resolves permission keys to rows. Returns null as soon as ONE key is unknown: a role that
    /// silently grants less than what was asked for is the kind of mistake nobody notices until an
    /// operator is refused something they were told they had.
    /// </summary>
    private async Task<IReadOnlyCollection<Permission>?> ResolveAsync(
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        var rows = await dbContext.Permissions
            .Where(permission => keys.Contains(permission.Key))
            .ToArrayAsync(cancellationToken);

        return rows.Length == keys.Count ? rows : null;
    }

    /// <summary>
    /// The permissions of the role to duplicate, or null when that role does not exist. An absent
    /// source name is not an error: it simply means "start from nothing".
    /// </summary>
    private async Task<IReadOnlyCollection<string>?> CopiedPermissionsAsync(
        string? sourceRoleName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceRoleName))
        {
            return [];
        }

        var key = Normalize(sourceRoleName);

        return await dbContext.Roles
            .AsNoTracking()
            .Where(role => role.Name == key)
            .Select(role => role.Permissions.Select(granted => granted.Permission.Key).ToArray())
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<IReadOnlyCollection<string>> KnownKeysAsync(CancellationToken cancellationToken) =>
        await dbContext.Permissions
            .AsNoTracking()
            .Select(permission => permission.Key)
            .ToArrayAsync(cancellationToken);

    private static string UnknownPermissionMessage(
        IReadOnlyCollection<string> wanted,
        IReadOnlyCollection<string> known)
    {
        var unknown = wanted.Except(known, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        return "Permissions inconnues, la demande est refusée en bloc : "
            + string.Join(", ", unknown)
            + ". Aucune permission n'a été modifiée.";
    }

    private static string LastHolderMessage(string permission) =>
        $"C'est le dernier rôle actif donnant « {permission} » à un compte actif : l'installation "
        + "doit en garder au moins un, sinon plus personne ne pourrait administrer le produit. "
        + "Accordez cette permission à un autre rôle actif d'abord.";

    private static string NotFoundMessage(string key) => $"Rôle « {key} » introuvable.";

    /// <summary>
    /// Minuscules, chiffres, et des separateurs qui ne se doublent ni ne terminent la clef. Ecrit a
    /// la main plutot qu'en expression reguliere : le depot n'en emploie aucune, et la regle tient
    /// en dix lignes lisibles.
    /// </summary>
    private static bool IsWellFormedKey(string key)
    {
        if (key.Length == 0 || key.Length > Role.NameMaxLength)
        {
            return false;
        }

        if (!char.IsAsciiLetterLower(key[0]) || !char.IsAsciiLetterOrDigit(key[^1]))
        {
            return false;
        }

        for (var index = 0; index < key.Length; index++)
        {
            var character = key[index];

            if (char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character))
            {
                continue;
            }

            if (character is not ('.' or '-') || key[index - 1] is '.' or '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsReservedKey(string key) =>
        key == RoleCatalog.SystemAdministrator
        || key == RoleCatalog.Direction
        || key == RoleCatalog.ExploitationControl
        || key == RoleCatalog.UnitManager
        || key == RoleCatalog.Cashier
        || key == RoleCatalog.Reception
        || key == RoleCatalog.Reader
        || key == RoleCatalog.HrManager;

    private static string Normalize(string value) => value.Trim().ToLowerInvariant();

    private static IReadOnlyCollection<string> Normalize(IReadOnlyCollection<string> values) =>
        values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(Normalize)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private Task AuditAsync(
        OperationContext context,
        string action,
        Role role,
        object details,
        CancellationToken cancellationToken) =>
        auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                AuditEntityName,
                role.Id.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
}
