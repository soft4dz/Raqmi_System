using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Identity;

/// <summary>
/// Role administration (module 1.2). Roles are addressed by their stable NAME, not by their id:
/// it is the key the unique index carries, the one role assignment already speaks
/// (<see cref="SetUserRolesRequest"/>), and the one an audit trail can still be read against years
/// later.
///
/// Four rules are enforced HERE rather than in the screen, because hiding a button stops nobody
/// holding an HTTP client:
///
/// <list type="number">
///   <item>a SYSTEM role is read-only - the security seeder re-grants its permissions on every run,
///         so any edit would be silently undone (see <see cref="Domain.Identity.Role"/>);</item>
///   <item>an unknown permission key is refused WHOLESALE, never silently dropped: a role believed
///         to grant something it does not is worse than a rejected request;</item>
///   <item>nobody can strip their own last path to <c>roles.write</c> - the module would become
///         unadministrable by the very person administering it;</item>
///   <item>the last ACTIVE path to <c>roles.write</c> or <c>users.write</c> cannot be removed, by
///         anyone, whether by revoking the permission or by retiring the role that carries it.</item>
/// </list>
/// </summary>
public interface IRoleAdministrationService
{
    Task<IReadOnlyCollection<RoleAdministrationResponse>> ListAsync(
        bool includeInactive,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RoleDetailResponse>> GetAsync(
        string name,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RoleDetailResponse>> CreateAsync(
        CreateRoleRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RoleDetailResponse>> UpdateAsync(
        string name,
        UpdateRoleRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RoleDetailResponse>> SetPermissionsAsync(
        string name,
        IReadOnlyCollection<string> permissions,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<RoleDetailResponse>> SetActiveAsync(
        string name,
        bool isActive,
        OperationContext context,
        CancellationToken cancellationToken);
}
