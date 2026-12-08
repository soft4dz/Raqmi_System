namespace RaqmiSystem.Domain.Identity;

/// <summary>
/// Jeton de renouvellement, a usage unique : chaque renouvellement le consomme et en emet un autre
/// (voir AuthenticationService.RefreshAsync).
///
/// UNE SESSION EST UNE FAMILLE DE JETONS. La rotation remplace le jeton a chaque renouvellement,
/// si bien qu'un jeton isole ne dit rien de la connexion qui l'a fait naitre. Le jeton suivant
/// herite donc de <see cref="SessionId"/>, de <see cref="SessionStartedAt"/> et du poste : c'est ce
/// qui permet a « Ma securite » de montrer une ligne par poste connecte, et de deconnecter un poste
/// en revoquant sa famille entiere plutot qu'un jeton que la prochaine rotation aurait remplace.
///
/// LE POSTE EST DECLARATIF. <see cref="StationKey"/>, <see cref="StationLabel"/> et
/// <see cref="ClientVersion"/> sont envoyes par le client a la connexion, sans preuve : ils
/// servent a reconnaitre une ligne a l'ecran (« le PC de la reception »), jamais a autoriser quoi
/// que ce soit. L'autorisation reste le jeton.
/// </summary>
public sealed class RefreshToken
{
    public const int StationLabelMaxLength = 64;

    public const int ClientVersionMaxLength = 32;

    public const int IpAddressMaxLength = 64;

    private RefreshToken()
    {
    }

    /// <summary>Premier jeton d'une session : une connexion par mot de passe.</summary>
    public RefreshToken(
        Guid userId,
        string tokenHash,
        DateTimeOffset expiresAt,
        DateTimeOffset createdAt,
        Guid? stationKey = null,
        string? stationLabel = null,
        string? clientVersion = null,
        string? ipAddress = null)
    {
        Id = Guid.NewGuid();
        UserId = userId;
        TokenHash = RequireValue(tokenHash, nameof(tokenHash));
        ExpiresAt = expiresAt;
        CreatedAt = createdAt;
        SessionId = Guid.NewGuid();
        SessionStartedAt = createdAt;
        StationKey = stationKey == Guid.Empty ? null : stationKey;
        StationLabel = Bound(stationLabel, StationLabelMaxLength);
        ClientVersion = Bound(clientVersion, ClientVersionMaxLength);
        IpAddress = Bound(ipAddress, IpAddressMaxLength);
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>Emission de CE jeton : pour la session, c'est son dernier renouvellement.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>Identifiant de la session, commun a tous les jetons d'une meme connexion.</summary>
    public Guid SessionId { get; private set; }

    /// <summary>Instant de la connexion par mot de passe qui a ouvert la session.</summary>
    public DateTimeOffset SessionStartedAt { get; private set; }

    /// <summary>Cle d'installation declaree par le poste (voir StationIdentity cote client).</summary>
    public Guid? StationKey { get; private set; }

    /// <summary>Nom de machine declare par le poste.</summary>
    public string? StationLabel { get; private set; }

    public string? ClientVersion { get; private set; }

    /// <summary>
    /// Adresse vue par l'API a l'emission de ce jeton. Derriere un proxy qui ne transmet pas
    /// l'adresse d'origine, c'est celle du proxy.
    /// </summary>
    public string? IpAddress { get; private set; }

    public bool IsActive(DateTimeOffset utcNow)
    {
        return RevokedAt is null && ExpiresAt > utcNow;
    }

    public void Revoke(DateTimeOffset utcNow)
    {
        RevokedAt ??= utcNow;
    }

    /// <summary>
    /// Jeton suivant de la MEME session : meme compte, meme poste, meme debut. Seule l'adresse
    /// peut changer (un portable qui passe d'un reseau a l'autre) ; une adresse inconnue garde
    /// la precedente plutot que de l'effacer.
    /// </summary>
    public RefreshToken Rotate(
        string tokenHash,
        DateTimeOffset expiresAt,
        DateTimeOffset createdAt,
        string? ipAddress)
    {
        return new RefreshToken(
            UserId,
            tokenHash,
            expiresAt,
            createdAt,
            StationKey,
            StationLabel,
            ClientVersion,
            string.IsNullOrWhiteSpace(ipAddress) ? IpAddress : ipAddress)
        {
            SessionId = SessionId,
            SessionStartedAt = SessionStartedAt
        };
    }

    private static string RequireValue(string value, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value is required.", argumentName);
        }

        return value.Trim();
    }

    /// <summary>
    /// Une donnee declarative trop longue est TRONQUEE, pas refusee : refuser ferait echouer la
    /// connexion d'un poste pour un nom de machine, ce qui ne protege rien.
    /// </summary>
    private static string? Bound(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
