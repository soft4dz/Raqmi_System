using RaqmiSystem.Domain.Common;
using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Domain.Treasury;

/// <summary>
/// UNE CAISSE (un poste d'encaissement) d'une unite : le comptoir de la reception, la caisse
/// du centre d'affaires... C'est sur elle qu'un caissier ouvre sa session de caisse.
///
/// LA CAISSE PORTE LE SEUIL D'ECART. Au-dela de <see cref="VarianceThreshold"/> (en valeur
/// absolue, par mode de paiement), un ecart de cloture exige une justification ecrite. Le seuil
/// est fige dans la session a sa cloture : le changer apres coup ne reecrit pas l'histoire.
///
/// UNE UNITE QUI A AU MOINS UNE CAISSE ACTIVE EST SOUS CONTROLE DE CAISSE : tout encaissement en
/// especes de cette unite exige alors une session ouverte par celui qui encaisse
/// (voir <c>CashSessionGuard</c>). Une unite sans caisse garde le fonctionnement anterieur - c'est
/// la marche d'installation : declarer ses caisses EST la mise en service du controle.
/// </summary>
public sealed class CashRegister : AuditableEntity
{
    public const int CodeMaxLength = 40;

    public const int LabelMaxLength = 120;

    private CashRegister()
    {
    }

    public CashRegister(string hotelUnitCode, string code, string label, decimal varianceThreshold)
    {
        HotelUnitCode = HotelUnit.NormalizeCode(hotelUnitCode);
        Code = NormalizeCode(code);
        Label = CashMoney.RequireText(label, nameof(label), LabelMaxLength);
        VarianceThreshold = CashMoney.Require(varianceThreshold, nameof(varianceThreshold));
        IsActive = true;
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Label { get; private set; } = string.Empty;

    /// <summary>Ecart toleré sans justification, par mode de paiement, en valeur absolue.</summary>
    public decimal VarianceThreshold { get; private set; }

    public bool IsActive { get; private set; }

    public void Update(string label, decimal varianceThreshold, bool isActive)
    {
        Label = CashMoney.RequireText(label, nameof(label), LabelMaxLength);
        VarianceThreshold = CashMoney.Require(varianceThreshold, nameof(varianceThreshold));
        IsActive = isActive;
    }

    public static string NormalizeCode(string value)
    {
        return CashMoney.RequireText(value, nameof(value), CodeMaxLength).ToUpperInvariant();
    }
}

/// <summary>Regles de montant et de texte partagees par la caisse et ses sessions.</summary>
public static class CashMoney
{
    public const decimal MaximumAmount = 100_000_000m;

    /// <summary>Montant positif ou nul, deux decimales au plus, sous 100 000 000.</summary>
    public static decimal Require(decimal value, string argumentName)
    {
        if (value < 0m || value > MaximumAmount)
        {
            throw new ArgumentException("Le montant doit être positif et rester sous 100 000 000.", argumentName);
        }

        if (decimal.Round(value, 2) != value)
        {
            throw new ArgumentException("Le montant ne peut pas porter plus de deux décimales.", argumentName);
        }

        return value;
    }

    public static string RequireText(string? value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Une valeur est requise.", argumentName);
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"La valeur ne peut pas dépasser {maxLength} caractères.", argumentName);
        }

        return trimmed;
    }

    public static string? OptionalText(string? value, string argumentName, int maxLength)
    {
        return string.IsNullOrWhiteSpace(value) ? null : RequireText(value, argumentName, maxLength);
    }
}
