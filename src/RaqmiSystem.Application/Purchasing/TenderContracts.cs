using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Application.Purchasing;

/// <summary>Une consultation dans la liste : ce qu'il faut pour la retrouver et savoir où elle en est.</summary>
public sealed record TenderResponse(
    Guid Id,
    string Reference,
    string Title,
    string? HotelUnitCode,
    DateOnly SubmissionDeadline,
    TenderStatus Status,
    int LotCount,
    int BidCount,
    int SettledLotCount,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? OpenedAt,
    string? OpenedBy,
    DateTimeOffset? ClosedAt);

public sealed record TenderLotResponse(
    Guid Id,
    int LotNumber,
    string Label,
    decimal Quantity,
    string Unit,
    decimal? EstimatedAmount,
    TenderLotOutcome Outcome,
    string? AwardedSupplierCode,
    decimal? AwardedAmount,
    string? Reason,
    bool AwardedToLowest,
    DateTimeOffset? SettledAt);

/// <summary>
/// Un pli tel que l'écran a le droit de le voir.
///
/// <paramref name="Total"/> et <paramref name="Lines"/> sont <c>null</c> tant que la consultation
/// n'a pas été ouverte — pas vides, <b>null</b>. La différence porte l'information : une liste vide
/// dirait « ce pli ne chiffre rien », un null dit « ce pli n'est pas encore ouvrable ». L'écran
/// affiche « scellé » sur l'un et « aucun lot chiffré » sur l'autre, et ce ne sont pas les mêmes
/// nouvelles.
/// </summary>
public sealed record TenderBidResponse(
    Guid Id,
    string SupplierCode,
    DateOnly SubmittedOn,
    string? Note,
    DateTimeOffset RecordedAt,
    string RecordedBy,
    int QuotedLotCount,
    decimal? Total,
    IReadOnlyCollection<TenderBidLineResponse>? Lines);

public sealed record TenderBidLineResponse(
    Guid TenderLotId,
    int LotNumber,
    string LotLabel,
    decimal Amount,
    int? DeliveryDays,
    /// <summary>Vrai si c'est la meilleure offre reçue sur ce lot : calculé, jamais stocké.</summary>
    bool IsLowest);

/// <summary>Le détail d'une consultation : ses lots, ses plis, et ce que l'ouverture autorise à lire.</summary>
public sealed record TenderDetailResponse(
    TenderResponse Tender,
    string? Description,
    bool BidsAreReadable,
    IReadOnlyCollection<TenderLotResponse> Lots,
    IReadOnlyCollection<TenderBidResponse> Bids);

public sealed record CreateTenderRequest(
    string Reference,
    string Title,
    string? Description,
    string? HotelUnitCode,
    DateOnly SubmissionDeadline);

public sealed record AmendTenderRequest(
    string Title,
    string? Description,
    DateOnly SubmissionDeadline);

public sealed record AddTenderLotRequest(
    int LotNumber,
    string Label,
    decimal Quantity,
    string Unit,
    decimal? EstimatedAmount);

public sealed record SubmitTenderBidRequest(
    string SupplierCode,
    DateOnly SubmittedOn,
    string? Note,
    IReadOnlyCollection<TenderBidQuoteRequest> Quotes);

public sealed record TenderBidQuoteRequest(
    Guid TenderLotId,
    decimal Amount,
    int? DeliveryDays);

public sealed record AwardTenderLotRequest(
    string SupplierCode,
    string? Reason);

public sealed record DeclareLotUnsuccessfulRequest(string Reason);

public sealed record CancelTenderRequest(string Reason);
