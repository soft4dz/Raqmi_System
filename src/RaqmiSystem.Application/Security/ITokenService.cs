using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Application.Security;

public interface ITokenService
{
    /// <param name="sessionId">
    /// Session a laquelle appartient le jeton de renouvellement emis avec ce jeton d'acces
    /// (<see cref="RefreshToken.SessionId"/>). Portee dans le claim <see cref="SecurityClaimTypes.Session"/>
    /// pour que l'API sache, a chaque appel, de quelle session il vient.
    /// </param>
    LoginResponse CreateToken(
        User user,
        IReadOnlyCollection<string> roles,
        IReadOnlyCollection<string> permissions,
        IUnitScope unitScope,
        string refreshToken,
        Guid sessionId);
}
