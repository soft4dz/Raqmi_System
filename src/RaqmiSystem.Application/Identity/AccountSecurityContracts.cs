namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Ma securite » : l'etat d'acces du compte de l'appelant, et rien d'autre.
/// Les instants sont rendus a l'heure d'Alger (BusinessClock).
/// </summary>
/// <param name="RecentFailedAttempts">Echecs de mot de passe de la fenetre en cours (remis a zero a la connexion suivante).</param>
/// <param name="LockedOutUntil">Fin du verrouillage en cours, null si le compte n'est pas verrouille.</param>
/// <param name="PasswordChangedAt">
/// Dernier changement de mot de passe connu du journal : par le titulaire, ou reinitialisation
/// par un administrateur. Null si le journal n'en garde aucun (compte ancien, journal purge).
/// </param>
/// <param name="PasswordChangedByAdministrator">Vrai si ce dernier changement est une reinitialisation.</param>
public sealed record AccountSecurityResponse(
    string UserName,
    string DisplayName,
    DateTimeOffset? LastLoginAt,
    int RecentFailedAttempts,
    DateTimeOffset? LockedOutUntil,
    bool MustChangePassword,
    DateTimeOffset? PasswordChangedAt,
    bool PasswordChangedByAdministrator,
    int ActiveSessionCount,
    IReadOnlyList<AccountSignInEvent> RecentSignIns);

public enum AccountSignInOutcome
{
    /// <summary>Connexion acceptee.</summary>
    Succeeded,

    /// <summary>Mot de passe refuse (compte connu).</summary>
    WrongPassword,

    /// <summary>Tentative pendant un verrouillage.</summary>
    LockedOut
}

/// <param name="StationLabel">Poste declare par le client a la tentative, quand il l'a envoye.</param>
public sealed record AccountSignInEvent(
    DateTimeOffset OccurredAt,
    AccountSignInOutcome Outcome,
    string? IpAddress,
    string? StationLabel);

/// <summary>Un poste connecte : une session dont le jeton de renouvellement est encore valide.</summary>
/// <param name="LastRenewedAt">
/// Dernier renouvellement du jeton. Le client renouvelle environ une fois par heure d'activite :
/// c'est une activite recente a l'heure pres, pas un horodatage de chaque geste.
/// </param>
/// <param name="ExpiresAt">Au-dela, sans renouvellement, la session se ferme d'elle-meme.</param>
/// <param name="IsCurrent">Vrai pour la session d'ou vient la requete.</param>
public sealed record AccountSessionResponse(
    Guid SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset LastRenewedAt,
    DateTimeOffset ExpiresAt,
    Guid? StationKey,
    string? StationLabel,
    string? ClientVersion,
    string? IpAddress,
    bool IsCurrent);

/// <param name="RevokedSessionCount">Sessions actives fermees par l'operation.</param>
public sealed record RevokeSessionsResponse(
    int RevokedSessionCount,
    DateTimeOffset RevokedAt);
