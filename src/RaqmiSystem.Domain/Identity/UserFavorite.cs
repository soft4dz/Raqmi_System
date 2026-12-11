namespace RaqmiSystem.Domain.Identity;

/// <summary>
/// Un écran épinglé par un compte (« Mes favoris », cahier des charges « Mon espace », § 4).
/// Une ligne par couple compte-écran ; la position donne l'ordre d'affichage, de 0 à n-1.
///
/// UN FAVORI VISE UN ÉCRAN PAR SON IDENTIFIANT STABLE de l'arbre fonctionnel
/// (« 01.compte.preferences.mes-preferences »), jamais par son onglet : l'ordre des onglets est un
/// détail du client Windows, l'identifiant survit à leur renumérotation.
///
/// UN FAVORI DONT LE COMPTE A PERDU LE DROIT EST MASQUÉ, PAS SUPPRIMÉ. L'administrateur qui retire
/// une permission n'a pas à savoir qu'elle servait de favori ; si le droit revient, le favori
/// revient à sa place. C'est <see cref="Arrange"/> qui garantit qu'un remplacement de la liste
/// visible ne l'efface pas.
/// </summary>
public sealed class UserFavorite
{
    public const int ScreenIdMaxLength = 64;

    /// <summary>Nombre maximal de favoris VISIBLES qu'un compte peut demander.</summary>
    public const int MaxVisible = 20;

    private UserFavorite()
    {
        ScreenId = string.Empty;
    }

    public UserFavorite(Guid userId, string screenId, int position, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Un compte est requis.", nameof(userId));
        }

        UserId = userId;
        ScreenId = NormalizeScreenId(screenId);
        Position = RequirePosition(position);
        CreatedAt = now;
    }

    public Guid UserId { get; private set; }

    public string ScreenId { get; private set; }

    public int Position { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void MoveTo(int position) => Position = RequirePosition(position);

    /// <summary>
    /// La nouvelle liste ordonnée d'un compte, quand il remplace ses favoris VISIBLES par
    /// <paramref name="requestedVisible"/>.
    /// </summary>
    /// <param name="stored">Les favoris enregistrés, dans leur ordre.</param>
    /// <param name="requestedVisible">La liste visible voulue par le compte, dans l'ordre voulu.</param>
    /// <param name="isVisible">Vrai si le compte peut encore ouvrir l'écran.</param>
    /// <remarks>
    /// Les favoris masqués GARDENT LEUR RANG : chaque place masquée de l'ancienne liste reste à
    /// son indice, les places visibles reçoivent la liste demandée dans l'ordre, et ce qui reste de
    /// la demande s'ajoute à la fin. Avec [A, H, B] où H est masqué : demander [B, A] donne
    /// [B, H, A] ; demander [B] donne [B, H] ; demander [B, A, C] donne [B, H, A, C].
    /// </remarks>
    public static IReadOnlyList<string> Arrange(
        IReadOnlyList<string> stored,
        IReadOnlyList<string> requestedVisible,
        Func<string, bool> isVisible)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(requestedVisible);
        ArgumentNullException.ThrowIfNull(isVisible);

        var requested = new List<string>(requestedVisible.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in requestedVisible)
        {
            var screenId = NormalizeScreenId(candidate);

            if (!seen.Add(screenId))
            {
                throw new ArgumentException("Un même écran ne peut figurer qu'une fois parmi vos favoris.", nameof(requestedVisible));
            }

            requested.Add(screenId);
        }

        if (requested.Count > MaxVisible)
        {
            throw new ArgumentException(
                $"Vous avez droit à {MaxVisible} favoris au plus : retirez-en un avant d'en ajouter un autre.",
                nameof(requestedVisible));
        }

        var result = new List<string>(stored.Count + requested.Count);
        var next = 0;

        foreach (var screenId in stored)
        {
            if (requested.Contains(screenId, StringComparer.Ordinal) || isVisible(screenId))
            {
                // Une place visible : elle reçoit le prochain écran demandé, s'il en reste.
                if (next < requested.Count)
                {
                    result.Add(requested[next++]);
                }
            }
            else
            {
                // Une place masquée : elle ne bouge pas.
                result.Add(screenId);
            }
        }

        result.AddRange(requested.Skip(next));

        return result;
    }

    private static string NormalizeScreenId(string? screenId)
    {
        var value = screenId?.Trim();

        if (string.IsNullOrEmpty(value))
        {
            throw new ArgumentException("Un favori doit désigner un écran.", nameof(screenId));
        }

        if (value.Length > ScreenIdMaxLength)
        {
            throw new ArgumentException(
                $"L'identifiant d'un écran ne dépasse pas {ScreenIdMaxLength} caractères.",
                nameof(screenId));
        }

        return value;
    }

    private static int RequirePosition(int position) =>
        position >= 0
            ? position
            : throw new ArgumentOutOfRangeException(nameof(position), "La position d'un favori est positive ou nulle.");
}
