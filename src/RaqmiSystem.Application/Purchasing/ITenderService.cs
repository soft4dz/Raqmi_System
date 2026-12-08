using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Application.Purchasing;

/// <summary>
/// Appels d'offres (module 12.5).
///
/// LE SECRET DES PLIS EST LA RAISON D'ÊTRE DE CE SERVICE, et il est tenu ici, pas dans l'écran :
/// <see cref="GetAsync"/> ne compose aucun montant tant que la consultation n'a pas été ouverte.
/// Un écran qui masque une colonne n'arrête personne qui tient un client HTTP — et dans une
/// consultation, celui qui dépouille est précisément celui qui a le plus de raisons de vouloir
/// regarder avant tout le monde.
///
/// Trois autres règles vivent dans le domaine (<see cref="Tender"/>) plutôt qu'ici, parce qu'elles
/// tiennent quel que soit l'appelant : pas de dépôt après la date limite, une seule ouverture, et
/// aucune attribution à un fournisseur qui n'a pas chiffré le lot.
/// </summary>
public interface ITenderService
{
    Task<IReadOnlyCollection<TenderResponse>> ListAsync(
        string? hotelUnitCode,
        TenderStatus? status,
        bool includeClosed,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> GetAsync(
        Guid id,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> CreateAsync(
        CreateTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> AmendAsync(
        Guid id,
        AmendTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> AddLotAsync(
        Guid id,
        AddTenderLotRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> RemoveLotAsync(
        Guid id,
        Guid lotId,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> PublishAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> SubmitBidAsync(
        Guid id,
        SubmitTenderBidRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> WithdrawBidAsync(
        Guid id,
        Guid bidId,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Ouvre les plis. Acte unique et daté : après lui, plus aucun dépôt, et les montants
    /// deviennent lisibles pour tout le monde à la fois.
    /// </summary>
    Task<ApplicationResult<TenderDetailResponse>> OpenAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> AwardLotAsync(
        Guid id,
        Guid lotId,
        AwardTenderLotRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> DeclareLotUnsuccessfulAsync(
        Guid id,
        Guid lotId,
        DeclareLotUnsuccessfulRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<TenderDetailResponse>> CancelAsync(
        Guid id,
        CancelTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken);
}
