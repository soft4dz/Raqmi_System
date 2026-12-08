using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Pos;

namespace RaqmiSystem.Application.Pos;

public sealed record PosOutletResponse(
    Guid Id,
    string HotelUnitCode,
    string Name,
    string? WarehouseCode,
    int TableCount);

/// <summary>
/// Une table du plan de salle, avec ce qui s'y passe : le ticket ouvert et son montant courant.
/// Les trois derniers champs sont nuls quand la table est libre - c'est ce qui permet a l'ecran
/// de peindre la salle sans une requete par table.
/// </summary>
public sealed record PosTableResponse(
    Guid Id,
    int Number,
    string Label,
    int Seats,
    int Row,
    int Column,
    bool IsActive,
    Guid? OpenOrderId,
    string? OpenTicketNumber,
    decimal OpenAmount);

public sealed record PosProductResponse(
    Guid Id,
    string Name,
    decimal Price,
    PosStation Station,
    decimal VatRate,
    string? ArticleCode,
    bool IsActive);

public sealed record PosLineResponse(
    Guid Id,
    string Name,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    PosStation Station,
    string? Notes,
    PosLineStatus Status);

public sealed record PosPaymentResponse(
    Guid Id,
    PosPaymentKind Kind,
    decimal Amount,
    DateTimeOffset RecordedAt,
    string RecordedBy,
    Guid? CashReceiptId,
    Guid? ReservationId);

public sealed record PosOrderResponse(
    Guid Id,
    string TicketNumber,
    int TableNumber,
    DateOnly BusinessDate,
    DateTimeOffset CreatedAt,
    Guid Version,
    PosOrderStatus Status,
    decimal Total,
    decimal AmountPaid,
    decimal Balance,
    IReadOnlyList<PosLineResponse> Lines,
    IReadOnlyList<PosPaymentResponse> Payments);

/// <summary>
/// L'etat d'une session de caisse. Avant la cloture, <paramref name="ExpectedCash"/> dit ce que
/// le tiroir devrait contenir ; apres, <paramref name="CountedCash"/> et
/// <paramref name="Variance"/> disent ce qu'il contenait vraiment et de combien il s'en ecarte.
/// </summary>
public sealed record PosCashSessionResponse(
    Guid Id,
    Guid OutletId,
    DateOnly BusinessDate,
    decimal OpeningFloat,
    DateTimeOffset OpenedAt,
    string OpenedBy,
    PosCashSessionStatus Status,
    decimal CashCollected,
    decimal CardCollected,
    decimal ExpectedCash,
    decimal? CountedCash,
    decimal? Variance,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    string? ClosingNotes);

public sealed record CreatePosOutletRequest(
    string HotelUnitCode,
    string Name,
    int TableCount,
    string? WarehouseCode = null);

public sealed record UpsertPosTableRequest(int Number, string Label, int Seats, int Row, int Column);

public sealed record CreatePosProductRequest(
    string Name,
    decimal Price,
    PosStation Station,
    decimal VatRate,
    string? ArticleCode = null);

public sealed record OpenPosOrderRequest(int TableNumber);

public sealed record AddPosLineRequest(Guid ProductId, int Quantity, string? Notes, Guid Version);

public sealed record PosLineTransitionRequest(Guid Version, PosLineStatus Status);

public sealed record ServePosOrderRequest(Guid Version);

public sealed record CancelPosOrderRequest(Guid Version, string Reason);

/// <summary>
/// Un reglement pose sur un ticket. PARTIEL par nature : le ticket se solde quand la somme des
/// reglements atteint son total, ce qui couvre l'addition partagee sans contrat particulier.
///
/// <paramref name="ReservationId"/> n'est lu que pour un transfert chambre, et il est alors
/// obligatoire ; <paramref name="BankAccountCode"/> et <paramref name="Reference"/> sont
/// transmis tels quels au module Tresorerie, dont les regles de piece justificative valent ici
/// comme au guichet.
/// </summary>
public sealed record SettlePosOrderRequest(
    Guid Version,
    PosPaymentKind Kind,
    decimal Amount,
    Guid? ReservationId = null,
    Guid? FolioId = null,
    string? Reference = null,
    string? BankAccountCode = null,
    DateOnly? ReceiptDate = null);

public sealed record OpenPosCashSessionRequest(decimal OpeningFloat);

public sealed record ClosePosCashSessionRequest(decimal CountedCash, string? Notes = null);

/// <summary>
/// Le point de vente : carte, plan de salle, tickets, reglements et caisse.
///
/// CE MODULE NE REIMPLEMENTE RIEN DE CE QUE D'AUTRES PORTENT DEJA. Un ticket regle en especes ou
/// par carte cree son encaissement via <c>ITreasuryService</c> ; un ticket transfere sur une
/// chambre pose sa ligne via <c>ILodgingService.PostModuleFolioChargeAsync</c> ; un ticket solde
/// sort sa marchandise via <c>IStockOperationService</c> ; la date metier vient de
/// <c>ILodgingOperationsService</c>. Chacun de ces refus est rendu tel quel a l'ecran : le point
/// de vente n'a pas le droit de passer outre une regle de tresorerie ou de stock.
/// </summary>
public interface IPosService
{
    Task<ApplicationResult<IReadOnlyList<PosOutletResponse>>> GetOutletsAsync(CancellationToken ct);

    Task<ApplicationResult<PosOutletResponse>> CreateOutletAsync(
        CreatePosOutletRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Le plan de salle du point de vente, avec l'occupation de chaque table.</summary>
    Task<ApplicationResult<IReadOnlyList<PosTableResponse>>> GetTablesAsync(Guid outletId, CancellationToken ct);

    /// <summary>Cree la table quand le numero est libre, la met a jour quand il existe deja.</summary>
    Task<ApplicationResult<PosTableResponse>> UpsertTableAsync(
        Guid outletId, UpsertPosTableRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<PosProductResponse>>> GetProductsAsync(
        Guid outletId, bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<PosProductResponse>> CreateProductAsync(
        Guid outletId, CreatePosProductRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<PosOrderResponse>>> GetOrdersAsync(Guid outletId, CancellationToken ct);

    Task<ApplicationResult<PosOrderResponse>> OpenOrderAsync(
        Guid outletId, OpenPosOrderRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<PosOrderResponse>> AddLineAsync(
        Guid orderId, AddPosLineRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Envoie en preparation toutes les lignes encore en brouillon du ticket.</summary>
    Task<ApplicationResult<PosOrderResponse>> SendLinesAsync(
        Guid orderId, ServePosOrderRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<PosOrderResponse>> AdvanceLineAsync(
        Guid orderId, Guid lineId, PosLineTransitionRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Arrete l'addition : plus aucune ligne ne s'ajoute, le ticket attend son reglement.</summary>
    Task<ApplicationResult<PosOrderResponse>> ServeOrderAsync(
        Guid orderId, ServePosOrderRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Encaisse tout ou partie d'un ticket. Le dernier reglement solde le ticket ET declenche la
    /// sortie de stock des articles suivis, dans la meme transaction.
    /// </summary>
    Task<ApplicationResult<PosOrderResponse>> SettleOrderAsync(
        Guid orderId, SettlePosOrderRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<PosOrderResponse>> CancelOrderAsync(
        Guid orderId, CancelPosOrderRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>La session de caisse ouverte du point de vente, ou null quand la caisse est fermee.</summary>
    Task<ApplicationResult<PosCashSessionResponse?>> GetOpenSessionAsync(Guid outletId, CancellationToken ct);

    Task<ApplicationResult<PosCashSessionResponse>> OpenSessionAsync(
        Guid outletId, OpenPosCashSessionRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Cloture Z. Refusee tant qu'un ticket du point de vente attend son reglement.</summary>
    Task<ApplicationResult<PosCashSessionResponse>> CloseSessionAsync(
        Guid outletId, ClosePosCashSessionRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Les sessions closes du point de vente, de la plus recente a la plus ancienne.</summary>
    Task<ApplicationResult<IReadOnlyList<PosCashSessionResponse>>> GetSessionHistoryAsync(
        Guid outletId, CancellationToken ct);
}
