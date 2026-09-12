namespace RaqmiSystem.Application.Identity;

/// <summary>
/// A role as the role administration screen lists it. <paramref name="ActiveUserCount"/> is the
/// number of ACTIVE accounts holding it: it is what tells an administrator whether retiring a role
/// is harmless or leaves people without rights, and it is counted server side because the screen
/// has no way to know it.
/// </summary>
public sealed record RoleAdministrationResponse(
    Guid Id,
    string Name,
    string DisplayName,
    string Description,
    bool IsSystem,
    bool IsActive,
    int PermissionCount,
    int ActiveUserCount);

/// <summary>
/// A role with the permission keys it grants. The keys are those of
/// <c>PermissionCatalog</c>; the screen turns them into labels with the permission catalogue it
/// already loads, so no French label is ever hard-coded here.
/// </summary>
public sealed record RoleDetailResponse(
    RoleAdministrationResponse Role,
    IReadOnlyCollection<string> Permissions);

/// <summary>
/// Creates a CUSTOM role. <paramref name="Name"/> is the stable key and can never be changed
/// afterwards - it is what audit trails and role assignments carry.
///
/// <paramref name="CopyFromRoleName"/> seeds the new role with the permissions of an existing one,
/// system role included: that is the supported way to "edit" a system role, and the reason system
/// roles may stay read-only without making the module useless. It is ignored when
/// <paramref name="Permissions"/> is supplied.
/// </summary>
public sealed record CreateRoleRequest(
    string Name,
    string DisplayName,
    string Description,
    IReadOnlyCollection<string>? Permissions = null,
    string? CopyFromRoleName = null);

/// <summary>Moves the label and the description of a custom role. The key never moves.</summary>
public sealed record UpdateRoleRequest(
    string DisplayName,
    string Description);

/// <summary>
/// REPLACES the permission set of a custom role: anything absent from <paramref name="Permissions"/>
/// is revoked. Null is refused by the endpoint - an absent field would otherwise read as "revoke
/// everything", which is too destructive a reading of a malformed body. An empty array asks for it
/// explicitly and is accepted.
/// </summary>
public sealed record SetRolePermissionsRequest(
    IReadOnlyCollection<string>? Permissions);
