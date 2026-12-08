using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Organization;

/// <summary>
/// Un établissement du référentiel : hôtel, résidence, boutique, cabinet, école... Le nom de
/// la classe est historique (381 fichiers le portent) ; le concept, lui, est déjà générique.
/// <see cref="UnitType"/> dit ce qu'est le lieu, <see cref="Sector"/> dit ce que l'entreprise
/// y fait - et c'est le secteur qui décide des paquets fonctionnels proposés par défaut.
/// </summary>
public sealed class HotelUnit : AuditableEntity
{
    private HotelUnit()
    {
    }

    /// <param name="sector">
    /// Secteur d'activité. Hôtellerie par défaut : c'est ce que sont toutes les unités créées
    /// avant que la notion existe, et ce qu'un appelant historique attend sans le dire.
    /// </param>
    public HotelUnit(
        string code,
        string name,
        HotelUnitType unitType,
        int displayOrder = 0,
        BusinessSector sector = BusinessSector.Hospitality)
    {
        Code = NormalizeCode(code);
        Name = RequireValue(name, nameof(name), 160);
        UnitType = RequireDefined(unitType, nameof(unitType));
        DisplayOrder = RequirePositiveOrZero(displayOrder, nameof(displayOrder));
        Sector = RequireDefined(sector, nameof(sector));
        IsActive = true;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public HotelUnitType UnitType { get; private set; } = HotelUnitType.Hotel;

    /// <summary>Le secteur d'activité de l'établissement. Jamais nul : sans lui, aucun paquet ne saurait s'activer.</summary>
    public BusinessSector Sector { get; private set; } = BusinessSector.Hospitality;

    public int DisplayOrder { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Longueur maximale d'un préfixe de numérotation (« FAC-{préfixe}-2026-000001 » tient en 30).</summary>
    public const int DocumentPrefixMaxLength = 8;

    /// <summary>
    /// Préfixe de l'établissement dans les numéros légaux de ses pièces (factures
    /// <c>FAC-{préfixe}-{année}-{séquence}</c>, avoirs <c>AV-{préfixe}-{année}-{séquence}</c>).
    /// Nul = non choisi : <see cref="EffectiveDocumentPrefix"/> le dérive alors du code. Chaque
    /// établissement tient sa propre série par année ; le préfixe rend le numéro lisible et unique
    /// d'un établissement à l'autre. Il se choisit avant la première pièce numérotée et se fige
    /// ensuite (règle tenue par le service, qui seul voit les pièces).
    /// </summary>
    public string? DocumentPrefix { get; private set; }

    /// <summary>Le préfixe réellement utilisé : celui choisi, sinon celui dérivé du code.</summary>
    public string EffectiveDocumentPrefix => DocumentPrefix ?? DeriveDocumentPrefix(Code);

    /// <param name="prefix">Nul ou vide = revenir au préfixe dérivé du code.</param>
    public void ChangeDocumentPrefix(string? prefix)
    {
        DocumentPrefix = string.IsNullOrWhiteSpace(prefix) ? null : NormalizeDocumentPrefix(prefix);
    }

    /// <summary>
    /// Un préfixe : 1 à <see cref="DocumentPrefixMaxLength"/> lettres latines ou chiffres, en
    /// majuscules. Pas de tiret : il sépare déjà les parties du numéro.
    /// </summary>
    public static string NormalizeDocumentPrefix(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Le préfixe de numérotation est obligatoire.", nameof(value));
        }

        var normalized = value.Trim().ToUpperInvariant();

        if (normalized.Length > DocumentPrefixMaxLength || !normalized.All(IsPrefixCharacter))
        {
            throw new ArgumentException(
                $"Le préfixe de numérotation doit compter 1 à {DocumentPrefixMaxLength} lettres (A-Z) ou chiffres.",
                nameof(value));
        }

        return normalized;
    }

    /// <summary>
    /// Préfixe par défaut : les lettres et chiffres du code, tronqués à
    /// <see cref="DocumentPrefixMaxLength"/> (« HOT-A » donne « HOTA »). Deux codes peuvent donner
    /// le même préfixe : l'émission le refuse alors et demande d'en choisir un.
    /// </summary>
    public static string DeriveDocumentPrefix(string code)
    {
        var characters = (code ?? string.Empty)
            .ToUpperInvariant()
            .Where(IsPrefixCharacter)
            .Take(DocumentPrefixMaxLength)
            .ToArray();

        return characters.Length == 0 ? "ETAB" : new string(characters);
    }

    private static bool IsPrefixCharacter(char character)
    {
        return character is >= 'A' and <= 'Z' or >= '0' and <= '9';
    }

    /// <param name="sector">
    /// Nul = inchangé. Un client qui ne connaît pas encore le secteur (ancien écran, script
    /// d'import) ne doit pas le remettre à l'hôtellerie en corrigeant un libellé.
    /// </param>
    public void UpdateDetails(string name, HotelUnitType unitType, int displayOrder, BusinessSector? sector = null)
    {
        Name = RequireValue(name, nameof(name), 160);
        UnitType = RequireDefined(unitType, nameof(unitType));
        DisplayOrder = RequirePositiveOrZero(displayOrder, nameof(displayOrder));

        if (sector is { } requested)
        {
            Sector = RequireDefined(requested, nameof(sector));
        }
    }

    public void Rename(string name)
    {
        Name = RequireValue(name, nameof(name), 160);
    }

    public void Activate()
    {
        IsActive = true;
    }

    public void Deactivate()
    {
        IsActive = false;
    }

    public static string NormalizeCode(string value)
    {
        return RequireValue(value, nameof(value), 40).ToUpperInvariant();
    }

    private static string RequireValue(string value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value is required.", argumentName);
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value cannot exceed {maxLength} characters.", argumentName);
        }

        return trimmed;
    }

    private static int RequirePositiveOrZero(int value, string argumentName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(argumentName, value, "Value cannot be negative.");
        }

        return value;
    }

    // Une valeur hors énumération passerait la conversion en chaîne et casserait la contrainte
    // CHECK en base : mieux vaut la refuser ici, avec le nom de l'argument.
    private static TEnum RequireDefined<TEnum>(TEnum value, string argumentName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(argumentName, value, $"Unknown {typeof(TEnum).Name}.");
        }

        return value;
    }
}
