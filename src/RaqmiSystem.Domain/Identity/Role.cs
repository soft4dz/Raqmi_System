using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Identity;

/// <summary>
/// A role: a named bundle of permissions that user accounts are granted.
///
/// TWO KINDS OF ROLE LIVE IN THIS TABLE, AND THEY DO NOT OBEY THE SAME RULES.
///
/// <b>System roles</b> (<see cref="IsSystem"/>, the eight of <see cref="RoleCatalog"/>) are owned
/// by <c>SecuritySeeder</c>. It re-grants their permission set on every seeding run and never
/// revokes anything, so a permission removed from one here would come back silently at the next
/// <c>--seed-security</c> - an administrator would believe a right withdrawn while it is not.
/// Rather than offer an edit that lies, this entity REFUSES it: a system role can be neither
/// renamed, nor re-permissioned, nor deactivated. Copy it into a custom role and edit that.
///
/// <b>Custom roles</b> are created by the role administration module and the seeder never touches
/// them (<c>PermissionMigrationReportService</c> is built on that promise). They carry the full
/// set of mutations below.
///
/// <see cref="Name"/> IS IMMUTABLE FOR BOTH KINDS. It is the key written into every audit trail,
/// into the approval-step snapshots frozen at opening time (<c>ApprovalStep</c>), and into
/// <see cref="RoleCatalog.ApprovalDeciderRoles"/>. Renaming it would silently break circuits
/// already open. Only the human-facing label and description move.
/// </summary>
public sealed class Role : AuditableEntity
{
    public const int NameMaxLength = 80;
    public const int DisplayNameMaxLength = 120;
    public const int DescriptionMaxLength = 500;

    private const string SystemRoleIsReadOnly =
        "A system role is owned by the security seeder and cannot be modified: the next seeding run "
        + "would restore it. Duplicate it into a custom role and edit that one.";

    private Role()
    {
    }

    public Role(string name, string displayName, string description, bool isSystem = false)
    {
        Name = RequireValue(name, nameof(name), NameMaxLength).ToLowerInvariant();
        DisplayName = RequireValue(displayName, nameof(displayName), DisplayNameMaxLength);
        Description = RequireValue(description, nameof(description), DescriptionMaxLength);
        IsSystem = isSystem;
    }

    public string Name { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public bool IsSystem { get; private set; }

    public bool IsActive { get; private set; } = true;

    public ICollection<RolePermission> Permissions { get; private set; } = new List<RolePermission>();

    public void GrantPermission(Permission permission, DateTimeOffset utcNow)
    {
        if (Permissions.Any(rolePermission => rolePermission.PermissionId == permission.Id))
        {
            return;
        }

        Permissions.Add(new RolePermission(Id, permission.Id, utcNow));
    }

    /// <summary>
    /// Removes a permission from a CUSTOM role. Absent from the role, this is a no-op rather than
    /// an error: replacing a permission set must not depend on what the set held before.
    /// </summary>
    public void RevokePermission(Guid permissionId)
    {
        EnsureEditable();

        var granted = Permissions.FirstOrDefault(rolePermission => rolePermission.PermissionId == permissionId);

        if (granted is not null)
        {
            Permissions.Remove(granted);
        }
    }

    /// <summary>
    /// REPLACES the permission set of a custom role with <paramref name="permissions"/>: anything
    /// absent from it is revoked. An empty set is legitimate - a role that grants nothing is a
    /// perfectly ordinary intermediate state while an administrator builds one.
    /// </summary>
    public void ReplacePermissions(IReadOnlyCollection<Permission> permissions, DateTimeOffset utcNow)
    {
        EnsureEditable();

        var wanted = permissions.Select(permission => permission.Id).ToHashSet();

        foreach (var revoked in Permissions.Where(granted => !wanted.Contains(granted.PermissionId)).ToList())
        {
            Permissions.Remove(revoked);
        }

        foreach (var permission in permissions)
        {
            GrantPermission(permission, utcNow);
        }
    }

    /// <summary>Moves the human-facing label and description. <see cref="Name"/> never moves.</summary>
    public void Rename(string displayName, string description)
    {
        EnsureEditable();

        DisplayName = RequireValue(displayName, nameof(displayName), DisplayNameMaxLength);
        Description = RequireValue(description, nameof(description), DescriptionMaxLength);
    }

    /// <summary>
    /// Retires a custom role. It is NOT deleted: accounts keep their historical assignment and the
    /// audit trail keeps its meaning. An inactive role grants nothing and is no longer offered.
    /// </summary>
    public void Deactivate()
    {
        EnsureEditable();

        IsActive = false;
    }

    public void Activate()
    {
        EnsureEditable();

        IsActive = true;
    }

    private void EnsureEditable()
    {
        if (IsSystem)
        {
            throw new InvalidOperationException(SystemRoleIsReadOnly);
        }
    }

    private static string RequireValue(string value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value is required.", argumentName);
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value exceeds {maxLength} characters.", argumentName);
        }

        return trimmed;
    }
}
