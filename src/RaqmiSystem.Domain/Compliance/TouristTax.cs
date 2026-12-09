using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Compliance;

/// <summary>
/// Classement de l'etablissement, tel que l'arrete de classement le fixe. C'est lui qui donne le
/// tarif legal de la taxe de sejour.
/// </summary>
public enum HotelClassification
{
    NonClasse = 0,
    UneEtoile = 1,
    DeuxEtoiles = 2,
    TroisEtoiles = 3,
    QuatreEtoiles = 4,
    CinqEtoiles = 5
}

/// <summary>
/// Le bareme LEGAL de la taxe de sejour au profit des communes, tel que le Code des impots directs
/// et taxes assimilees le fixe depuis la loi de finances pour 2022 (article 69, qui a cree les
/// articles 266 bis a 266 octies du CIDTA).
///
/// - art. 266 quinquies : tarif PAR PERSONNE ET PAR JOURNEE de sejour, selon le classement -
///   600 DA (5 etoiles), 500 DA (4), 300 DA (3), 200 DA (2), 100 DA (1).
/// - art. 266 sexies : reduction de 10 % PAR ENFANT A CHARGE pour les familles, sauf dans les
///   etablissements classes 4 et 5 etoiles. Le texte ne fixe aucune limite d'age.
/// - art. 266 septies : reversement a la recette des impots par bordereau avis de versement, au
///   plus tard le 20 du mois qui suit celui de la collecte.
///
/// LE TEXTE NE PREVOIT AUCUN TARIF POUR UN ETABLISSEMENT NON CLASSE. Le projet de loi de finances
/// pour 2027 propose 50 DA pour cette categorie : c'est un projet, pas une regle en vigueur, et le
/// bareme legal ne le connait donc pas. Une unite non classee se tarife a la main.
///
/// CE BAREME EST UN POINT DE DEPART, PAS UNE CONSTANTE DU CALCUL. Il sert a creer les baremes
/// des unites ; c'est le bareme enregistre, modifiable par la direction, que la liquidation lit.
/// Si la loi change, on enregistre un nouveau bareme date - on ne recompile pas.
/// </summary>
public static class AlgerianTouristTaxScale
{
    public const string LegalReference =
        "CIDTA art. 266 bis à 266 octies (loi de finances 2022, art. 69)";

    /// <summary>Entree en vigueur de la loi de finances pour 2022.</summary>
    public static readonly DateOnly InForceSince = new(2022, 1, 1);

    /// <summary>Reduction familiale legale, par enfant a charge (art. 266 sexies).</summary>
    public const int FamilyReductionPerChild = 10;

    /// <summary>Tarif legal par personne et par journee, ou nul quand la loi n'en fixe pas.</summary>
    public static decimal? AmountFor(HotelClassification classification) => classification switch
    {
        HotelClassification.CinqEtoiles => 600m,
        HotelClassification.QuatreEtoiles => 500m,
        HotelClassification.TroisEtoiles => 300m,
        HotelClassification.DeuxEtoiles => 200m,
        HotelClassification.UneEtoile => 100m,
        _ => null
    };

    /// <summary>
    /// Reduction par enfant a charge : 10 %, sauf dans les etablissements 4 et 5 etoiles que
    /// l'article 266 sexies exclut.
    /// </summary>
    public static int ChildReductionPercentFor(HotelClassification classification) =>
        classification is HotelClassification.QuatreEtoiles or HotelClassification.CinqEtoiles
            ? 0
            : FamilyReductionPerChild;

    /// <summary>Date limite de reversement de la taxe collectee un mois donne : le 20 du mois suivant.</summary>
    public static DateOnly PaymentDueOn(int year, int month) =>
        new DateOnly(year, month, 1).AddMonths(1).AddDays(19);

    public static string Describe(HotelClassification classification) => classification switch
    {
        HotelClassification.CinqEtoiles => "5 étoiles",
        HotelClassification.QuatreEtoiles => "4 étoiles",
        HotelClassification.TroisEtoiles => "3 étoiles",
        HotelClassification.DeuxEtoiles => "2 étoiles",
        HotelClassification.UneEtoile => "1 étoile",
        _ => "non classé"
    };
}

/// <summary>
/// Le calcul d'une liquidation, avant qu'elle soit enregistree : qui paie, et quelle reduction.
/// </summary>
public readonly record struct TouristTaxComputation(int TaxablePersons, int ExemptPersons, int ReductionPercent);

/// <summary>
/// Bareme de la taxe de sejour : combien par personne et par nuit, qui la paie, et quelle
/// reduction s'applique aux familles.
///
/// LE BAREME NE PARLE PAS D'AGE, ET C'EST UNE CONTRAINTE ASSUMEE. Le PMS tient des COMPTES -
/// adultes, enfants, bebes - et non l'age de chaque occupant. La loi, elle, ne connait que
/// « l'enfant a charge » sans limite d'age (art. 266 sexies). Le bareme dit donc ce que la donnee
/// permet de dire : les enfants sont taxes ou non, et chacun ouvre droit, ou non, a une reduction
/// familiale en pourcentage. Les bebes ne sont jamais taxes - un berceau n'est pas un couchage.
///
/// L'EXONERATION D'UNE PERSONNE se declare sur sa fiche de police, avec son motif (par exemple :
/// elle reside dans la commune - l'article 266 ter n'assujettit que les personnes qui n'y
/// possedent pas de residence). Le bareme ne la porte pas : elle tient a la personne, pas au tarif.
///
/// LES PERIODES DE VALIDITE NE SE CHEVAUCHENT PAS pour une meme unite : deux baremes applicables
/// le meme jour, c'est un montant qui depend de l'ordre de lecture, donc du hasard.
/// </summary>
public sealed class TouristTaxTariff : AuditableEntity
{
    public const int LabelMaxLength = 160;

    public const int LegalReferenceMaxLength = 200;

    private TouristTaxTariff()
    {
    }

    public TouristTaxTariff(
        string? hotelUnitCode,
        string label,
        decimal amountPerPersonPerNight,
        bool taxesChildren,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        HotelClassification? classification = null,
        int childReductionPercent = 0,
        string? legalReference = null)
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

        if (childReductionPercent is < 0 or > 100)
        {
            throw new ArgumentException(
                "La reduction par enfant est un pourcentage entier de 0 a 100.",
                nameof(childReductionPercent));
        }

        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
        Classification = classification is { } value ? DomainText.RequireDefined(value, nameof(classification)) : null;
        ChildReductionPercent = childReductionPercent;
        LegalReference = DomainText.Optional(legalReference, nameof(legalReference), LegalReferenceMaxLength);
    }

    /// <summary>
    /// Cree le bareme LEGAL d'une unite a partir de son classement : tarif de l'article 266
    /// quinquies, enfants taxes (la loi n'en exonere aucun), reduction familiale de l'article
    /// 266 sexies. Refuse un etablissement non classe : la loi ne lui fixe aucun tarif.
    /// </summary>
    public static TouristTaxTariff FromLegalScale(
        string hotelUnitCode,
        HotelClassification classification,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo = null)
    {
        DomainText.RequireDefined(classification, nameof(classification));

        var amount = AlgerianTouristTaxScale.AmountFor(classification)
            ?? throw new InvalidOperationException(
                "La loi ne fixe aucun tarif de taxe de sejour pour un etablissement non classe : saisissez le bareme a la main.");

        return new TouristTaxTariff(
            hotelUnitCode,
            $"Barème légal — {AlgerianTouristTaxScale.Describe(classification)}",
            amount,
            taxesChildren: true,
            effectiveFrom,
            effectiveTo,
            classification,
            AlgerianTouristTaxScale.ChildReductionPercentFor(classification),
            AlgerianTouristTaxScale.LegalReference);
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

    /// <summary>Classement de l'etablissement auquel le bareme s'applique, quand il est connu.</summary>
    public HotelClassification? Classification { get; private set; }

    /// <summary>
    /// Reduction accordee par enfant du sejour, en pourcentage de la taxe (10 % dans la loi, hors
    /// 4 et 5 etoiles). Plafonnee a 100 % au calcul.
    /// </summary>
    public int ChildReductionPercent { get; private set; }

    /// <summary>Texte qui fonde le bareme : il s'imprime sur l'etat de declaration.</summary>
    public string? LegalReference { get; private set; }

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

    /// <summary>
    /// Le calcul complet : personnes taxables, moins les personnes exonerees sur leur fiche, et
    /// reduction familiale par enfant, plafonnee a 100 %.
    /// </summary>
    public TouristTaxComputation Compute(int adults, int children, int exemptPersons)
    {
        var liable = TaxablePersons(adults, children);
        var exempt = Math.Clamp(exemptPersons, 0, liable);
        var reduction = children > 0 ? Math.Min(ChildReductionPercent * children, 100) : 0;

        return new TouristTaxComputation(liable - exempt, exempt, reduction);
    }

    public void Deactivate() => IsActive = false;
}

/// <summary>
/// Liquidation de la taxe de sejour d'un sejour : ce qui a ete calcule, et ce qui a ete pose sur
/// la note.
///
/// LE TARIF EST FIGE A LA LIQUIDATION, comme le prix d'une ligne de facture ou le tarif d'un
/// contrat d'amarrage : si la commune releve la taxe le mois prochain, un sejour deja liquide ne
/// doit pas se reecrire tout seul. La reduction familiale et les exonerations sont figees avec lui.
///
/// UNE SEULE LIQUIDATION PAR SEJOUR, garantie par un index unique. Rejouer - reseau coupe, double
/// clic, reprise apres incident, liquidation automatique au depart apres une liquidation a la
/// main - rend celle qui existe. Sans cette garde, le client paierait la taxe deux fois, et sur SA
/// note : c'est la faute la moins pardonnable du module.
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
        string actor,
        int exemptPersons = 0,
        int reductionPercent = 0,
        HotelClassification? classification = null,
        bool isAutomatic = false)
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

        if (exemptPersons < 0)
        {
            throw new ArgumentException("Le nombre de personnes exonerees ne peut pas etre negatif.", nameof(exemptPersons));
        }

        if (reductionPercent is < 0 or > 100)
        {
            throw new ArgumentException("La reduction est un pourcentage de 0 a 100.", nameof(reductionPercent));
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
        ExemptPersons = exemptPersons;
        ReductionPercent = reductionPercent;
        Classification = classification;
        IsAutomatic = isAutomatic;

        if (Amount <= 0m)
        {
            throw new InvalidOperationException(
                "Apres reduction familiale, la taxe de ce sejour est nulle : il n'y a rien a poser sur la note.");
        }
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

    /// <summary>Personnes du sejour exonerees sur leur fiche de police (hors assiette).</summary>
    public int ExemptPersons { get; private set; }

    /// <summary>Reduction familiale appliquee, en pourcentage, figee a la liquidation.</summary>
    public int ReductionPercent { get; private set; }

    /// <summary>Classement retenu par le bareme, fige pour l'etat de declaration.</summary>
    public HotelClassification? Classification { get; private set; }

    /// <summary>Liquidee d'office a la preparation du depart, et non par un geste de la reception.</summary>
    public bool IsAutomatic { get; private set; }

    /// <summary>Montant avant reduction : tarif × personnes taxables × nuitees.</summary>
    public decimal GrossAmount => decimal.Round(AmountPerPersonPerNight * TaxablePersons * Nights, 2);

    /// <summary>Montant du, reduction familiale deduite, a deux decimales.</summary>
    public decimal Amount => decimal.Round(GrossAmount * (100m - ReductionPercent) / 100m, 2);

    /// <summary>Nuitees taxees, telles que la commune les compte : personnes × nuits.</summary>
    public int PersonNights => TaxablePersons * Nights;
}
