using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Compliance;

namespace RaqmiSystem.Application.Compliance;

public sealed record PoliceRecordResponse(
    Guid Id,
    Guid ReservationId,
    string ReservationNumber,
    string HotelUnitCode,
    string LastName,
    string FirstName,
    DateOnly BirthDate,
    string? BirthPlace,
    string Nationality,
    IdentityDocumentKind DocumentKind,
    string DocumentNumber,
    string? Residence,
    string? ComingFrom,
    DateOnly ArrivedOn,
    DateOnly? DepartedOn,
    bool IsPrimary,
    bool IsCancelled,
    string? CancellationReason,
    int AmendmentCount,
    DateTimeOffset? AmendedAt,
    string? AmendedBy,
    string? GoingTo = null,
    string? Profession = null,
    DateOnly? DocumentIssuedOn = null,
    string? DocumentIssuedPlace = null,
    string? TaxExemptionReason = null,
    bool IsComplete = true);

/// <summary>
/// Fiche de police a inscrire. Lieu de naissance, adresse habituelle, provenance et destination
/// sont OBLIGATOIRES, comme l'identite et la piece : le serveur refuse une fiche incomplete.
/// Un motif d'exoneration renseigne sort la personne de l'assiette de la taxe de sejour.
/// </summary>
public sealed record CreatePoliceRecordRequest(
    Guid ReservationId,
    string LastName,
    string FirstName,
    DateOnly BirthDate,
    string Nationality,
    IdentityDocumentKind DocumentKind,
    string DocumentNumber,
    string? BirthPlace = null,
    string? Residence = null,
    string? ComingFrom = null,
    DateOnly? DepartedOn = null,
    bool IsPrimary = false,
    string? GoingTo = null,
    string? Profession = null,
    DateOnly? DocumentIssuedOn = null,
    string? DocumentIssuedPlace = null,
    string? TaxExemptionReason = null);

public sealed record AmendPoliceRecordRequest(
    string LastName,
    string FirstName,
    DateOnly BirthDate,
    string Nationality,
    IdentityDocumentKind DocumentKind,
    string DocumentNumber,
    string? BirthPlace = null,
    string? Residence = null,
    string? ComingFrom = null,
    DateOnly? DepartedOn = null,
    string? GoingTo = null,
    string? Profession = null,
    DateOnly? DocumentIssuedOn = null,
    string? DocumentIssuedPlace = null,
    string? TaxExemptionReason = null);

public sealed record CancelPoliceRecordRequest(string Reason);

/// <summary>
/// Etat du registre pour un sejour : combien de fiches sont attendues, combien sont tenues. C'est
/// ce que la reception regarde avant de laisser partir un client.
/// </summary>
public sealed record ReservationRegisterStatus(
    Guid ReservationId,
    string ReservationNumber,
    string HotelUnitCode,
    string? GuestName,
    DateOnly ArrivalDate,
    DateOnly DepartureDate,
    int Adults,
    int Children,
    int Infants,
    int ExpectedRecords,
    int HeldRecords,
    bool IsComplete,
    bool HasTouristTax);

public sealed record TouristTaxTariffResponse(
    Guid Id,
    string? HotelUnitCode,
    string Label,
    decimal AmountPerPersonPerNight,
    bool TaxesChildren,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive,
    HotelClassification? Classification = null,
    int ChildReductionPercent = 0,
    string? LegalReference = null);

public sealed record CreateTouristTaxTariffRequest(
    string Label,
    decimal AmountPerPersonPerNight,
    bool TaxesChildren,
    DateOnly EffectiveFrom,
    string? HotelUnitCode = null,
    DateOnly? EffectiveTo = null,
    HotelClassification? Classification = null,
    int ChildReductionPercent = 0,
    string? LegalReference = null);

/// <summary>
/// Bareme d'une unite cree depuis son classement : le serveur reprend le tarif legal (art. 266
/// quinquies) et la reduction familiale (art. 266 sexies). Sans date, il court depuis l'entree en
/// vigueur de la loi de finances pour 2022.
/// </summary>
public sealed record CreateLegalTouristTaxTariffRequest(
    string HotelUnitCode,
    HotelClassification Classification,
    DateOnly? EffectiveFrom = null,
    DateOnly? EffectiveTo = null);

/// <summary>Le bareme legal, pour l'afficher avant de l'appliquer.</summary>
public sealed record LegalTouristTaxScaleRow(
    HotelClassification Classification,
    string Label,
    decimal? AmountPerPersonPerNight,
    int ChildReductionPercent);

public sealed record LegalTouristTaxScaleResponse(
    string LegalReference,
    DateOnly InForceSince,
    IReadOnlyList<LegalTouristTaxScaleRow> Rows);

public sealed record TouristTaxAssessmentResponse(
    Guid Id,
    Guid ReservationId,
    string ReservationNumber,
    string HotelUnitCode,
    decimal AmountPerPersonPerNight,
    int TaxablePersons,
    int Nights,
    decimal Amount,
    DateOnly ArrivalDate,
    DateOnly DepartureDate,
    DateTimeOffset AssessedAt,
    string AssessedBy,
    int ExemptPersons = 0,
    int ReductionPercent = 0,
    decimal GrossAmount = 0m,
    HotelClassification? Classification = null,
    bool IsAutomatic = false);

/// <summary>
/// Une ligne de l'etat recapitulatif : ce qu'une unite a collecte sur un mois. La taxe est
/// COLLECTEE AU DEPART - c'est la que la note se solde - et le mois de collecte est donc celui de
/// la date de depart. Elle se reverse au plus tard le 20 du mois suivant (art. 266 septies).
/// </summary>
public sealed record TouristTaxDeclarationRow(
    string HotelUnitCode,
    int Year,
    int Month,
    HotelClassification? Classification,
    int Stays,
    int TaxablePersons,
    int ExemptPersons,
    int PersonNights,
    decimal GrossAmount,
    decimal ReductionAmount,
    decimal Amount,
    DateOnly PaymentDueOn);

public sealed record TouristTaxDeclarationResponse(
    DateOnly From,
    DateOnly To,
    string? HotelUnitCode,
    string LegalReference,
    IReadOnlyList<TouristTaxDeclarationRow> Rows,
    int Stays,
    int PersonNights,
    decimal GrossAmount,
    decimal ReductionAmount,
    decimal Amount);

/// <summary>Nuitees et arrivees d'une nationalite sur une periode.</summary>
public sealed record NationalityFrequencyRow(string Nationality, int Arrivals, int Nights);

/// <summary>Un fichier produit par le module : fiche imprimable, registre, etat de declaration.</summary>
public sealed record ComplianceFile(string FileName, string ContentType, byte[] Content);

/// <summary>Formats d'export du registre des voyageurs.</summary>
public enum ComplianceExportFormat
{
    Pdf = 1,
    Csv = 2
}

/// <summary>
/// Conformite hoteliere : le registre des voyageurs, la taxe de sejour et la frequentation.
///
/// LE REGISTRE EST UNE OBLIGATION LEGALE. C'est l'exemple meme que porte le module 23.2 : une
/// fiche de police se traite au titre d'une obligation legale et JAMAIS du consentement - le
/// client ne peut pas la refuser, et lui demander son accord serait lui mentir.
///
/// LA TAXE DE SEJOUR TOUCHE LA NOTE D'UN CLIENT. A la main, elle passe par
/// <c>ILodgingService.PostModuleFolioChargeAsync</c> avec une cle d'idempotence decidee par le
/// serveur ; d'office, elle est posee par la preparation du depart du module Hebergement, avec LA
/// MEME cle. Une seule liquidation par sejour, garantie en base : faire payer deux fois la taxe a
/// un client est la faute la moins pardonnable du module.
///
/// LES DONNEES D'IDENTITE NE SORTENT QUE PAR UNE CLE DEDIEE. Imprimer une fiche ou exporter le
/// registre met des pieces d'identite sur papier ou dans un fichier : c'est un geste trace, et la
/// trace ne recopie jamais une donnee d'identite - seulement ce qui a ete sorti, et combien.
///
/// LIMITES DITES : aucune transmission automatique aux services de police - il n'existe aucun
/// canal dans le produit - et aucun formulaire de declaration au ministere du Tourisme. Le module
/// tient le registre, imprime les fiches et rend les chiffres ; l'envoi reste manuel.
/// </summary>
public interface IHotelComplianceService
{
    /// <summary>Etat du registre des sejours presents ou partis sur une journee.</summary>
    Task<ApplicationResult<IReadOnlyList<ReservationRegisterStatus>>> GetRegisterStatusAsync(
        string hotelUnitCode, DateOnly businessDate, bool onlyIncomplete, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<PoliceRecordResponse>>> GetRecordsAsync(
        Guid reservationId, CancellationToken ct);

    Task<ApplicationResult<PoliceRecordResponse>> CreateRecordAsync(
        CreatePoliceRecordRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<PoliceRecordResponse>> AmendRecordAsync(
        Guid recordId, AmendPoliceRecordRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<PoliceRecordResponse>> CancelRecordAsync(
        Guid recordId, CancelPoliceRecordRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>La fiche individuelle, imprimable, en PDF. Geste trace.</summary>
    Task<ApplicationResult<ComplianceFile>> RenderPoliceFormAsync(
        Guid recordId, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Le registre d'une journee : les fiches des voyageurs arrives ce jour-la, en PDF ou en CSV.
    /// Geste trace.
    /// </summary>
    Task<ApplicationResult<ComplianceFile>> ExportDailyRegisterAsync(
        string hotelUnitCode, DateOnly day, ComplianceExportFormat format, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<TouristTaxTariffResponse>>> GetTariffsAsync(
        bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<TouristTaxTariffResponse>> CreateTariffAsync(
        CreateTouristTaxTariffRequest request, OperationContext actor, CancellationToken ct);

    LegalTouristTaxScaleResponse GetLegalScale();

    /// <summary>Bareme d'une unite cree depuis son classement et le bareme legal.</summary>
    Task<ApplicationResult<TouristTaxTariffResponse>> CreateLegalTariffAsync(
        CreateLegalTouristTaxTariffRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Liquide la taxe de sejour d'un sejour et la pose sur la note. Idempotent : rejouer rend la
    /// liquidation deja faite au lieu de facturer une seconde fois.
    /// </summary>
    Task<ApplicationResult<TouristTaxAssessmentResponse>> AssessTouristTaxAsync(
        Guid reservationId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<TouristTaxAssessmentResponse>>> GetAssessmentsAsync(
        DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Etat recapitulatif de la taxe collectee par unite et par mois, pour la declaration.</summary>
    Task<ApplicationResult<TouristTaxDeclarationResponse>> GetTouristTaxDeclarationAsync(
        DateOnly from, DateOnly to, string? hotelUnitCode, CancellationToken ct);

    /// <summary>Le meme etat, en CSV. Aucune donnee d'identite : des comptes et des montants.</summary>
    Task<ApplicationResult<ComplianceFile>> ExportTouristTaxDeclarationAsync(
        DateOnly from, DateOnly to, string? hotelUnitCode, OperationContext actor, CancellationToken ct);

    /// <summary>Frequentation par nationalite sur une periode, lue dans le registre.</summary>
    Task<ApplicationResult<IReadOnlyList<NationalityFrequencyRow>>> GetNationalityFrequencyAsync(
        DateOnly from, DateOnly to, CancellationToken ct);
}
