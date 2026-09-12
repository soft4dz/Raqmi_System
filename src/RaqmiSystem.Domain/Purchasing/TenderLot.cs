using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Purchasing;

public enum TenderLotOutcome
{
    /// <summary>En attente : l'ouverture n'a pas eu lieu, ou le lot n'est pas encore tranche.</summary>
    EnAttente,

    /// <summary>Attribue a un soumissionnaire.</summary>
    Attribue,

    /// <summary>Aucune offre recevable : le lot est declare infructueux, avec un motif.</summary>
    Infructueux
}

/// <summary>
/// Un lot d'une consultation : ce qu'on met en concurrence, et son issue.
///
/// L'ISSUE PORTE LE MONTANT RETENU ET LE MOTIF, ET NON UNE SIMPLE REFERENCE AU PLI GAGNANT. Un pli
/// peut etre retire, une consultation rejouee ; le montant attribue, lui, est une decision, et une
/// decision se conserve telle qu'elle a ete prise. C'est le meme principe que le motif fige a
/// l'approbation d'une facture fournisseur (module 12.2).
/// </summary>
public sealed class TenderLot
{
    public const int LabelMaxLength = 200;
    public const int UnitMaxLength = 20;

    private TenderLot()
    {
    }

    internal TenderLot(Guid tenderId, int lotNumber, string label, decimal quantity, string unit, decimal? estimatedAmount)
    {
        if (lotNumber <= 0)
        {
            throw new ArgumentException("Le numéro de lot commence à 1.", nameof(lotNumber));
        }

        if (quantity <= 0m)
        {
            throw new ArgumentException("La quantité d'un lot est strictement positive.", nameof(quantity));
        }

        Id = Guid.NewGuid();
        TenderId = tenderId;
        LotNumber = lotNumber;
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Quantity = quantity;
        Unit = DomainText.Require(unit, nameof(unit), UnitMaxLength);
        EstimatedAmount = estimatedAmount is { } estimate
            ? DomainText.RequirePositiveAmount(estimate, nameof(estimatedAmount), 9_999_999_999.99m)
            : null;
    }

    public Guid Id { get; private set; }

    public Guid TenderId { get; private set; }

    public int LotNumber { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    /// <summary>Estimation interne. Elle ne sort JAMAIS vers un soumissionnaire.</summary>
    public decimal? EstimatedAmount { get; private set; }

    public TenderLotOutcome Outcome { get; private set; } = TenderLotOutcome.EnAttente;

    public string? AwardedSupplierCode { get; private set; }

    public decimal? AwardedAmount { get; private set; }

    /// <summary>Motif ecrit quand le lot n'est PAS attribue au moins-disant, ou qu'il est infructueux.</summary>
    public string? Reason { get; private set; }

    /// <summary>Faux quand l'attribution s'est ecartee du moins-disant : c'est ce qu'un audit cherche.</summary>
    public bool AwardedToLowest { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    /// <summary>Le lot a recu son issue : plus rien n'est attendu de lui.</summary>
    public bool IsSettled => Outcome is not TenderLotOutcome.EnAttente;

    internal void Award(string supplierCode, decimal amount, string? reason, bool awardedToLowest, DateTimeOffset now)
    {
        if (IsSettled)
        {
            throw new InvalidOperationException($"Le lot n° {LotNumber} a déjà reçu son issue.");
        }

        Outcome = TenderLotOutcome.Attribue;
        AwardedSupplierCode = supplierCode;
        AwardedAmount = amount;
        Reason = reason;
        AwardedToLowest = awardedToLowest;
        SettledAt = now;
    }

    internal void DeclareUnsuccessful(string reason, DateTimeOffset now)
    {
        if (IsSettled)
        {
            throw new InvalidOperationException($"Le lot n° {LotNumber} a déjà reçu son issue.");
        }

        Outcome = TenderLotOutcome.Infructueux;
        Reason = reason;
        AwardedToLowest = false;
        SettledAt = now;
    }
}
