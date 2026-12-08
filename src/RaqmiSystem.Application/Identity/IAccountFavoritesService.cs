using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Mes favoris » (module 1.8) : chacun lit et réordonne les siens, sans permission
/// d'administration. Seuls les écrans que le compte peut ouvrir sont visibles ou ajoutables.
/// </summary>
public interface IAccountFavoritesService
{
    Task<ApplicationResult<AccountFavoritesResponse>> GetAsync(
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AccountFavoritesResponse>> UpdateAsync(
        UpdateAccountFavoritesRequest request,
        OperationContext context,
        CancellationToken cancellationToken);
}
