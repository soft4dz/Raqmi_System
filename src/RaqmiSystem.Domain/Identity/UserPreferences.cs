using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Domain.Identity;

/// <summary>Apparence choisie par le compte (« Mes préférences »).</summary>
public enum AppearancePreference
{
    /// <summary>Suit le réglage d'apparence de Windows.</summary>
    System = 1,

    Light = 2,

    Dark = 3
}

/// <summary>Densité des tableaux choisie par le compte.</summary>
public enum DensityPreference
{
    Comfortable = 1,

    Compact = 2
}

/// <summary>
/// Format des nombres choisi par le compte.
///
/// DEUX CHOIX SEULEMENT, et c'est une limite technique assumée, pas un oubli. Le client Windows
/// formate une partie de ses montants dans le code (culture courante) et l'autre dans le XAML,
/// où WPF ne connaît que la LANGUE de l'élément : il reprend les séparateurs standard de cette
/// langue et ignore toute personnalisation. Proposer « 1,234.56 » afficherait donc deux formats
/// sur le même écran. Le choix qui tient sur tous les écrans est le format français standard.
/// </summary>
public enum NumberFormatPreference
{
    /// <summary>Selon les réglages régionaux de Windows du poste (comportement historique).</summary>
    Windows = 1,

    /// <summary>« 1 234,56 » sur tous les postes, quels que soient les réglages de Windows.</summary>
    Standard = 2
}

/// <summary>
/// Les préférences d'un compte : ce qui doit le suivre d'un poste à l'autre (cahier des charges
/// « Mon espace », § 3). Une ligne par utilisateur, créée au premier enregistrement ; tant qu'elle
/// n'existe pas, le compte n'a aucune préférence et chaque poste garde ses réglages.
///
/// LE DOMAINE NE JUGE QUE LA FORME. Que l'écran d'accueil existe et soit permis, que l'unité soit
/// dans le périmètre du compte : cela dépend de l'arbre de navigation, des permissions et des
/// affectations, que seul le service connaît. Ici : longueurs, valeurs d'énumération, et la règle
/// qui ne dépend de rien d'autre - une alerte urgente ne se coupe pas.
/// </summary>
public sealed class UserPreferences
{
    public const int HomeScreenKeyMaxLength = 64;

    public const int DefaultUnitCodeMaxLength = 40;

    public const int MutedAlertKindsMaxLength = 200;

    private UserPreferences()
    {
    }

    public UserPreferences(Guid userId, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Un compte est requis.", nameof(userId));
        }

        UserId = userId;
        NumberFormat = NumberFormatPreference.Windows;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }

    /// <summary>Clé de l'écran ouvert après la connexion (arbre de navigation) ; nul = l'accueil.</summary>
    public string? HomeScreenKey { get; private set; }

    /// <summary>Unité présélectionnée ; nulle = aucune.</summary>
    public string? DefaultUnitCode { get; private set; }

    /// <summary>Nulle = le compte n'impose rien, chaque poste garde son apparence.</summary>
    public AppearancePreference? Appearance { get; private set; }

    /// <summary>Nulle = le compte n'impose rien, chaque poste garde sa densité.</summary>
    public DensityPreference? Density { get; private set; }

    public NumberFormatPreference NumberFormat { get; private set; }

    /// <summary>
    /// Natures d'alerte coupées, en clair et triées (« Anomaly,Opportunity ») : lisible en base,
    /// sans type de tableau propre à un fournisseur. Lire <see cref="MutedAlertKinds"/>.
    /// </summary>
    public string MutedAlertKindCodes { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Les natures d'alerte coupées. Une valeur inconnue en base est ignorée.</summary>
    public IReadOnlySet<AlertSourceKind> MutedAlertKinds => ParseKinds(MutedAlertKindCodes);

    /// <summary>
    /// Une nature peut-elle être coupée ? Les notifications (<see cref="AlertSourceKind.Event"/>)
    /// non : ce sont des faits adressés nommément au compte, pas des échéances recalculées. Les
    /// rappels d'agenda (<see cref="AlertSourceKind.Agenda"/>) non plus : le compte les a posés
    /// lui-même, événement par événement, et les retire en ôtant le rappel.
    /// </summary>
    public static bool CanMute(AlertSourceKind kind) =>
        kind != AlertSourceKind.Event && kind != AlertSourceKind.Agenda && Enum.IsDefined(kind);

    /// <summary>
    /// L'alerte doit-elle être tue pour ce compte ? JAMAIS si elle est urgente : couper une nature
    /// d'alerte enlève le bruit, pas le retard. Une échéance dépassée reste affichée.
    /// </summary>
    public bool Mutes(AlertSourceKind kind, AlertSeverity severity) =>
        severity != AlertSeverity.Urgent && MutedAlertKinds.Contains(kind);

    /// <summary>Remplace toutes les préférences (sémantique d'un PUT).</summary>
    public void Update(
        string? homeScreenKey,
        string? defaultUnitCode,
        AppearancePreference? appearance,
        DensityPreference? density,
        NumberFormatPreference numberFormat,
        IEnumerable<AlertSourceKind> mutedAlertKinds,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mutedAlertKinds);

        if (appearance is { } chosenAppearance && !Enum.IsDefined(chosenAppearance))
        {
            throw new ArgumentOutOfRangeException(nameof(appearance), "Apparence inconnue.");
        }

        if (density is { } chosenDensity && !Enum.IsDefined(chosenDensity))
        {
            throw new ArgumentOutOfRangeException(nameof(density), "Densité inconnue.");
        }

        if (!Enum.IsDefined(numberFormat))
        {
            throw new ArgumentOutOfRangeException(nameof(numberFormat), "Format des nombres inconnu.");
        }

        var kinds = mutedAlertKinds.Distinct().ToList();

        var refused = kinds.Where(kind => !CanMute(kind)).ToList();

        if (refused.Count > 0)
        {
            throw new ArgumentException(
                refused.Contains(AlertSourceKind.Event)
                    ? "Les notifications qui vous sont adressées ne se coupent pas."
                    : refused.Contains(AlertSourceKind.Agenda)
                        ? "Les rappels d'agenda se retirent sur l'événement, pas ici."
                        : "Nature d'alerte inconnue.",
                nameof(mutedAlertKinds));
        }

        HomeScreenKey = Bound(homeScreenKey, HomeScreenKeyMaxLength, nameof(homeScreenKey));
        DefaultUnitCode = Bound(defaultUnitCode, DefaultUnitCodeMaxLength, nameof(defaultUnitCode)) is { } code
            ? HotelUnit.NormalizeCode(code)
            : null;
        Appearance = appearance;
        Density = density;
        NumberFormat = numberFormat;
        MutedAlertKindCodes = string.Join(',', kinds.OrderBy(kind => (int)kind).Select(kind => kind.ToString()));
        UpdatedAt = now;
    }

    private static string? Bound(string? value, int maxLength, string argumentName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{maxLength} caractères au plus.", argumentName);
        }

        return trimmed;
    }

    private static IReadOnlySet<AlertSourceKind> ParseKinds(string codes)
    {
        var kinds = new HashSet<AlertSourceKind>();

        foreach (var code in codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<AlertSourceKind>(code, ignoreCase: false, out var kind) && CanMute(kind))
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }
}
