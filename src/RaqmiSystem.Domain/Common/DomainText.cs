namespace RaqmiSystem.Domain.Common;

/// <summary>
/// Normalisation de saisie partagee : trim, bornes, majuscules pour les codes.
///
/// POURQUOI ELLE EST ICI ET NON RECOPIEE PAR MODULE. Le depot porte deja quatre copies de la
/// meme garde - <c>LodgingText</c>, <c>PosText</c>, <c>HumanResourcesText</c>, <c>CheckText</c> -
/// chacune interne a son module. C'etait defendable a deux ; a six ce serait un patron. Les
/// modules ajoutes par ce lot s'appuient donc tous sur celle-ci.
///
/// Les quatre copies existantes ne sont PAS rapatriees ici : ce serait toucher quatre modules
/// livres pour un gain purement interne, dans un lot qui n'a aucune raison d'y aller. Elles le
/// seront quand un lot touchera deja ces modules.
/// </summary>
public static class DomainText
{
    /// <summary>Valeur obligatoire : trimee, bornee, jamais vide.</summary>
    public static string Require(string? value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("La valeur est requise.", argumentName);
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"La valeur ne peut pas depasser {maxLength} caracteres.", argumentName);
        }

        return trimmed;
    }

    /// <summary>Code obligatoire : trime, borne, passe en majuscules.</summary>
    public static string RequireCode(string? value, string argumentName, int maxLength = 40)
    {
        return Require(value, argumentName, maxLength).ToUpperInvariant();
    }

    /// <summary>Valeur facultative : nulle quand elle est vide, sinon trimee et bornee.</summary>
    public static string? Optional(string? value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"La valeur ne peut pas depasser {maxLength} caracteres.", argumentName);
        }

        return trimmed;
    }

    /// <summary>Code facultatif : nul quand il est vide, sinon trime, borne et en majuscules.</summary>
    public static string? OptionalCode(string? value, string argumentName, int maxLength = 40)
    {
        return Optional(value, argumentName, maxLength)?.ToUpperInvariant();
    }

    /// <summary>
    /// Mesure physique ou monetaire strictement positive, bornee et a deux decimales. Sert aux
    /// dimensions d'un bateau comme a un tarif : dans les deux cas, une valeur nulle, negative ou
    /// a quatre decimales n'a pas de sens et doit etre refusee a la saisie, pas arrondie plus tard.
    /// </summary>
    public static decimal RequirePositiveAmount(decimal value, string argumentName, decimal maximum)
    {
        if (value <= 0m || value > maximum)
        {
            throw new ArgumentException($"La valeur doit etre strictement positive et ne pas depasser {maximum:0.##}.", argumentName);
        }

        if (decimal.Round(value, 2) != value)
        {
            throw new ArgumentException("La valeur ne peut pas porter plus de deux decimales.", argumentName);
        }

        return value;
    }

    /// <summary>Enumeration dont la valeur doit etre declaree : refuse un cast d'entier hors domaine.</summary>
    public static TEnum RequireDefined<TEnum>(TEnum value, string argumentName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentException("Valeur inconnue.", argumentName);
        }

        return value;
    }
}
