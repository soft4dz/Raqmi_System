namespace RaqmiSystem.Application.Identity;

/// <param name="StationKey">
/// Cle d'installation du poste (client Windows). Facultative et declarative : elle sert a
/// reconnaitre la session dans « Ma securite », jamais a autoriser.
/// </param>
/// <param name="StationLabel">Nom de machine du poste, pour l'affichage.</param>
/// <param name="ClientVersion">Version du client, pour l'affichage.</param>
public sealed record LoginRequest(
    string UserNameOrEmail,
    string Password,
    Guid? StationKey = null,
    string? StationLabel = null,
    string? ClientVersion = null);
