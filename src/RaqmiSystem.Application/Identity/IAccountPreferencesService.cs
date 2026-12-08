using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Mes préférences » (module 1.7) : chacun lit et remplace les siennes, sans permission
/// d'administration. Les choix permis dépendent des permissions et du périmètre d'unités du compte
/// au moment de la lecture.
/// </summary>
public interface IAccountPreferencesService
{
    Task<ApplicationResult<AccountPreferencesResponse>> GetAsync(
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AccountPreferencesResponse>> UpdateAsync(
        UpdateAccountPreferencesRequest request,
        OperationContext context,
        CancellationToken cancellationToken);
}
