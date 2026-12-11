using RaqmiSystem.Domain.Approvals;

namespace RaqmiSystem.Application.Approvals;

/// <summary>
/// Tout ce que l'écran « Mes délégations » affiche, en un appel : les délégations visibles par
/// l'appelant (données, reçues, et celles des autres s'il les gère), les comptes qu'il peut
/// choisir comme délégant et comme délégataire, et les règles du jour.
/// </summary>
public sealed record ApprovalDelegationsResponse(
    IReadOnlyList<ApprovalDelegationResponse> Delegations,
    IReadOnlyList<DelegationAccountOption> Delegators,
    IReadOnlyList<DelegationAccountOption> Delegates,
    bool CanManageOthers,
    int MaxDays,
    DateOnly Today,
    string CurrentUserName);

/// <summary>
/// Un compte proposable. <see cref="DeciderRoles"/> liste les rôles de validation qu'il détient EN
/// PROPRE - ceux qu'il peut déléguer ; vide pour un délégataire, à qui on ne demande que de
/// pouvoir décider.
/// </summary>
public sealed record DelegationAccountOption(
    string UserName,
    string DisplayName,
    IReadOnlyList<string> DeciderRoles);

public sealed record ApprovalDelegationResponse(
    Guid Id,
    string DelegatorUserName,
    string DelegatorDisplayName,
    string DelegateUserName,
    string DelegateDisplayName,
    string? Role,
    DateOnly StartsOn,
    DateOnly EndsOn,
    string? Reason,
    ApprovalDelegationStatus Status,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? RevokedAt,
    string? RevokedBy,
    bool CanRevoke);

/// <param name="Role">Le rôle délégué, ou nul pour tous les rôles de validation du délégant.</param>
/// <param name="DelegatorUserName">
/// Nul ou vide : l'appelant délègue ses propres validations. Renseigné avec un autre compte :
/// délégation d'un absent, réservée à qui détient workflow.delegation.manage.
/// </param>
public sealed record CreateApprovalDelegationRequest(
    string? DelegateUserName,
    string? Role,
    DateOnly StartsOn,
    DateOnly EndsOn,
    string? Reason,
    string? DelegatorUserName = null);
