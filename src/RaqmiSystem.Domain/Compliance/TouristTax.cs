using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Compliance;

/// <summary>
/// Bareme de la taxe de sejour : combien par personne et par nuit, et qui la paie.
///
/// LE BAREME NE PARLE PAS D'AGE, ET C'EST UNE CONTRAINTE ASSUMEE. Les communes exonerent souvent
/// les mineurs d'un certain age ; le PMS, lui, tient des COMPTES - adultes, enfants, bebes - et
/// aucune date de naissance d'occupant. Un champ « exonere en dessous de 12 ans » serait donc
/// invérifiable et se contenterait de faire croire a une regle appliquee. Le bareme dit ce que la
/// donnee permet de dire : les enfants sont taxes, ou ils ne le sont pas. Les bebes ne le sont
/// jamais - un berceau n'est pas un couchage.
///
/// LES PERIODES DE VALIDITE NE SE CHEVAUCHENT PAS pour une meme unite : deux baremes applicables
/// le meme jour, c'est un montant qui depend de l'ordre de lecture, donc du hasard.
/// </summary>
public sealed class TouristTaxTariff : AuditableEntity
{
    public const int LabelMaxLength = 160;

    private TouristTaxTariff()
    {
    }

    public TouristTaxTariff(
        string? hotelUnitCode,
        string label,
        decimal amountPerPersonPerNight,
        bool taxesChildren,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo)
    {
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        AmountPerPersonPerNight = DomainText.RequirePositiveAmount(
            amountPerPersonPerNight, nameof(amountPerPersonPerNight), 100_000m);
        TaxesChildren = taxesChildren;

        if (effectiveTo is { } end && end <= effectiveFrom)
        {
            throw new ArgumentException("La fin de validite doit suivre son debut.", nameof(effectiveTo));
        }

        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    /// <summary>Unite concernee, ou nul : le bareme par defaut du groupe.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public decimal AmountPerPersonPerNight { get; private set; }

    /// <summary>Les enfants sont-ils taxes ? Les bebes ne le sont jamais.</summary>
    public bool TaxesChildren { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>Fin de validite, ou nul quand le bareme court toujours.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Le bareme s'applique-t-il a cette date ?</summary>
    public bool AppliesOn(DateOnly date) =>
        IsActive && date >= EffectiveFrom && (EffectiveTo is null || date <= EffectiveTo);

    /// <summary>Deux baremes se recouvrent-ils d'au moins un jour ?</summary>
    public bool OverlapsValidity(DateOnly from, DateOnly? to)
    {
        var thisEnd = EffectiveTo ?? DateOnly.MaxValue;
        var otherEnd = to ?? DateOnly.MaxValue;

        return EffectiveFrom <= otherEnd && from <= thisEnd;
    }

    /// <summary>
    /// Personnes taxables d'un sejour, d'apres les comptes que le PMS tient reellement. Les bebes
    /// sont toujours hors champ.
    /// </summary>
    public int TaxablePersons(int adults, int children) =>
        Math.Max(adults, 0) + (TaxesChildren ? Math.Max(children, 0) : 0);

    public void Deactivate() => IsActive = false;
}

/// <summary>
/// Liquidation de la taxe de sejour d'un sejour : ce qui a ete calcule, et ce qui a ete pose sur
/// la note.
///
/// LE TARIF EST FIGE A LA LIQUIDATION, comme le prix d'une ligne de facture ou le tarif d'un
/// contrat d'amarrage : si la commune releve la taxe le mois prochain, un sejour deja liquide ne
/// doit pas se reecrire tout seul.
///
/// UNE SEULE LIQUIDATION PAR SEJOUR, garantie par un index unique. Rejouer - reseau coupe, double
/// clic, reprise apres incident - rend celle qui existe. Sans cette garde, le client paierait la
/// taxe deux fois, et sur SA note : c'est la faute la moins pardonnable du module.
/// </summary>
public sealed class TouristTaxAssessment : AuditableEntity
{
    private TouristTaxAssessment()
    {
    }

    public TouristTaxAssessment(
        Guid reservationId,
        string hotelUnitCode,
        string reservationNumber,
        Guid tariffId,
        decimal amountPerPersonPerNight,
        int taxablePersons,
        int nights,
        DateOnly arrivalDate,
        DateOnly departureDate,
        string sourceReference,
        DateTimeOffset now,
        string actor)
    {
        if (taxablePersons <= 0)
        {
            throw new InvalidOperationException(
                "Aucune personne taxable sur ce sejour : il n'y a rien a liquider.");
        }

        if (nights <= 0)
        {
            throw new InvalidOperationException("Un sejour sans nuitee ne porte pas de taxe de sejour.");
        }

        ReservationId = reservationId;
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        ReservationNumber = DomainText.RequireCode(reservationNumber, nameof(reservationNumber), 24);
        TariffId = tariffId;
        AmountPerPersonPerNight = DomainText.RequirePositiveAmount(
            amountPerPersonPerNight, nameof(amountPerPersonPerNight), 100_000m);
        TaxablePersons = taxablePersons;
        Nights = nights;
        ArrivalDate = arrivalDate;
        DepartureDate = departureDate;
        SourceReference = DomainText.Require(sourceReference, nameof(sourceReference), 120);
        AssessedAt = now;
        AssessedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public Guid ReservationId { get; private set; }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string ReservationNumber { get; private set; } = string.Empty;

    public Guid TariffId { get; private set; }

    /// <summary>Tarif fige a la liquidation.</summary>
    public decimal AmountPerPersonPerNight { get; private set; }

    public int TaxablePersons { get; private set; }

    public int Nights { get; private set; }

    public DateOnly ArrivalDate { get; private set; }

    public DateOnly DepartureDate { get; private set; }

    /// <summary>Cle d'idempotence de la ligne posee sur le folio.</summary>
    public string SourceReference { get; private set; } = string.Empty;

    public DateTimeOffset AssessedAt { get; private set; }

    public string AssessedBy { get; private set; } = string.Empty;

    /// <summary>Montant du : tarif × personnes taxables × nuitees, a deux decimales.</summary>
    public decimal Amount => decimal.Round(AmountPerPersonPerNight * TaxablePersons * Nights, 2);
}
