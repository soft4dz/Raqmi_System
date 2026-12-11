namespace RaqmiSystem.Domain.Pos;

/// <summary>
/// Normalisation partagee par les entites du point de vente, sur le modele de
/// <c>LodgingText</c> : meme trim, memes bornes, memes messages. Elle existe pour que les six
/// entites du module ne recopient pas six fois la meme garde, et pour qu'un message d'erreur
/// vu par un caissier soit le meme quel que soit le champ qui l'a produit.
/// </summary>
internal static class PosText
{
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

    public static string RequireCode(string? value, string argumentName, int maxLength = 40)
    {
        return Require(value, argumentName, maxLength).ToUpperInvariant();
    }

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

    public static string? OptionalCode(string? value, string argumentName, int maxLength = 40)
    {
        return Optional(value, argumentName, maxLength)?.ToUpperInvariant();
    }

    /// <summary>
    /// Arrondi monetaire du produit, identique a celui de la facturation
    /// (<c>InvoiceLine.RoundMoney</c>) : deux decimales, moitie loin de zero. Recopie ici plutot
    /// qu'importee parce que le domaine POS ne doit pas dependre du domaine Facturation ; toute
    /// divergence entre les deux ferait diverger le ticket de sa facture.
    /// </summary>
    public static decimal RoundMoney(decimal value)
    {
        return Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
