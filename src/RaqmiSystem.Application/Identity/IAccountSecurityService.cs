using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Ma securite » (domaine 01, Mon espace) : voir et maitriser l'acces a SON compte.
///
/// Le compte vise est toujours celui du jeton, passe par l'endpoint - jamais un identifiant lu
/// dans la requete. La session courante vient elle aussi du jeton (claim
/// <see cref="SecurityClaimTypes.Session"/>) ; elle est null pour un jeton emis avant ce module.
///
/// DECONNECTER UN POSTE ferme sa session au renouvellement : le jeton de renouvellement est
/// revoque, le poste ne peut plus en obtenir d'autre et devra se reconnecter. Son jeton d'acces en
/// cours reste valable jusqu'a son expiration (60 minutes au plus) : l'API ne relit pas la base a
/// chaque appel, et c'est ce qui la garde rapide.
/// </summary>
public interface IAccountSecurityService
{
    Task<ApplicationResult<AccountSecurityResponse>> GetOverviewAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken);

    Task<ApplicationResult<IReadOnlyList<AccountSessionResponse>>> GetSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Ferme une session de l'appelant. Une session d'un autre compte, ou deja fermee, repond
    /// « introuvable » : la route ne doit pas servir a sonder les sessions des autres.
    /// </summary>
    Task<ApplicationResult<RevokeSessionsResponse>> RevokeSessionAsync(
        Guid userId,
        Guid sessionId,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Ferme toutes les sessions de l'appelant SAUF la sienne. Refuse si la session courante est
    /// inconnue (jeton anterieur a ce module) : sans elle, « les autres » voudrait dire « toutes ».
    /// </summary>
    Task<ApplicationResult<RevokeSessionsResponse>> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        OperationContext context,
        CancellationToken cancellationToken);
}
