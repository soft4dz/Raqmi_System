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
    string? AmendedBy);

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
    bool IsPrimary = false);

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
    DateOnly? DepartedOn = null);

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
    bool IsActive);

public sealed record CreateTouristTaxTariffRequest(
    string Label,
    decimal AmountPerPersonPerNight,
    bool TaxesChildren,
    DateOnly EffectiveFrom,
    string? HotelUnitCode = null,
    DateOnly? EffectiveTo = null);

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
    string AssessedBy);

/// <summary>Nuitees et arrivees d'une nationalite sur une periode.</summary>
public sealed record NationalityFrequencyRow(string Nationality, int Arrivals, int Nights);

/// <summary>
/// Conformite hoteliere : le registre des voyageurs, la taxe de sejour et la frequentation.
///
/// LE REGISTRE EST UNE OBLIGATION LEGALE. C'est l'exemple meme que porte le module 23.2 : une
/// fiche de police se traite au titre d'une obligation legale et JAMAIS du consentement - le
/// client ne peut pas la refuser, et lui demander son accord serait lui mentir.
///
/// LA TAXE DE SEJOUR TOUCHE LA NOTE D'UN CLIENT, et c'est le seul module de ce lot qui ecrit dans
/// un autre. Elle passe par <c>ILodgingService.PostModuleFolioChargeAsync</c> avec une cle
/// d'idempotence decidee par le serveur, en <c>ChargeKind.Tax</c> - une nature que le folio
/// portait deja, dont le commentaire nomme litteralement la taxe de sejour. Une seule liquidation
/// par sejour, garantie en base : faire payer deux fois la taxe a un client est la faute la moins
/// pardonnable du module.
///
/// LA FREQUENTATION PAR NATIONALITE EST UNE LECTURE du registre, pas une seconde saisie : la
/// nationalite exigee par la police est celle que le tourisme demande.
///
/// LIMITES DITES : aucune transmission automatique aux services de police - il n'existe aucun
/// canal dans le produit - et aucun formulaire de declaration au ministere du Tourisme. Le module
/// tient le registre et rend les chiffres ; l'envoi reste manuel.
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

    Task<ApplicationResult<IReadOnlyList<TouristTaxTariffResponse>>> GetTariffsAsync(
        bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<TouristTaxTariffResponse>> CreateTariffAsync(
        CreateTouristTaxTariffRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Liquide la taxe de sejour d'un sejour et la pose sur la note. Idempotent : rejouer rend la
    /// liquidation deja faite au lieu de facturer une seconde fois.
    /// </summary>
    Task<ApplicationResult<TouristTaxAssessmentResponse>> AssessTouristTaxAsync(
        Guid reservationId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<TouristTaxAssessmentResponse>>> GetAssessmentsAsync(
        DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Frequentation par nationalite sur une periode, lue dans le registre.</summary>
    Task<ApplicationResult<IReadOnlyList<NationalityFrequencyRow>>> GetNationalityFrequencyAsync(
        DateOnly from, DateOnly to, CancellationToken ct);
}
