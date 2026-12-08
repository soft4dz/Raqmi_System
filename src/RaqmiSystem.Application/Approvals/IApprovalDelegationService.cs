using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Approvals;

/// <summary>
/// « Mes délégations » (module 1.9). Libre-service pour ses propres validations ; agir pour un
/// autre compte demande workflow.delegation.manage, que le service lit lui-même sur l'appelant.
/// </summary>
public interface IApprovalDelegationService
{
    Task<ApplicationResult<ApprovalDelegationsResponse>> GetAsync(
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ApprovalDelegationResponse>> CreateAsync(
        CreateApprovalDelegationRequest request,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ApprovalDelegationResponse>> RevokeAsync(
        Guid id,
        OperationContext actor,
        CancellationToken cancellationToken);
}
