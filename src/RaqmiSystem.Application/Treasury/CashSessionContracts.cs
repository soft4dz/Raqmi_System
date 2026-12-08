using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Application.Treasury;

// ---------------------------------------------------------------- caisses

public sealed record CashRegisterResponse(
    Guid Id,
    string HotelUnitCode,
    string? HotelUnitName,
    string Code,
    string Label,
    decimal VarianceThreshold,
    bool IsActive,
    Guid? OpenSessionId,
    string? OpenSessionCashier);

public sealed record CreateCashRegisterRequest(
    string HotelUnitCode,
    string Code,
    string Label,
    decimal VarianceThreshold);

public sealed record UpdateCashRegisterRequest(
    string Label,
    decimal VarianceThreshold,
    bool IsActive);

// ---------------------------------------------------------------- sessions

public sealed record OpenCashSessionRequest(Guid CashRegisterId, decimal OpeningFloat);

public sealed record CashCountRequest(PaymentMethod Method, decimal Counted);

public sealed record CloseCashSessionRequest(IReadOnlyList<CashCountRequest> Counts, string? Justification = null);

public sealed record ValidateCashSessionRequest(string? Notes = null);

/// <summary>Une session, telle qu'on la liste.</summary>
public sealed record CashSessionResponse(
    Guid Id,
    Guid CashRegisterId,
    string CashRegisterCode,
    string CashRegisterLabel,
    string HotelUnitCode,
    string CashierUserName,
    DateOnly BusinessDate,
    decimal OpeningFloat,
    DateTimeOffset OpenedAt,
    CashSessionStatus Status,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    decimal? VarianceThreshold,
    decimal? TotalVariance,
    string? Justification,
    DateTimeOffset? ValidatedAt,
    string? ValidatedBy,
    string? ValidationNotes);

/// <summary>
/// Une ligne de l'etat de caisse. Pour une session ouverte, <see cref="Counted"/> et
/// <see cref="Variance"/> sont nuls et les autres montants sont le theorique A L'INSTANT ; pour
/// une session close, ce sont les montants figes a la cloture.
/// </summary>
public sealed record CashSessionLineResponse(
    PaymentMethod Method,
    decimal Collected,
    decimal Expected,
    decimal? Counted,
    decimal? Variance);

public sealed record CashSessionReceiptResponse(
    Guid Id,
    DateOnly ReceiptDate,
    PaymentMethod Method,
    decimal Amount,
    ReceiptStatus Status,
    string? Reference,
    string? Notes,
    DateTimeOffset CreatedAt);

/// <summary>L'etat de caisse : la session, ses lignes par mode et ses encaissements.</summary>
public sealed record CashSessionDetailResponse(
    CashSessionResponse Session,
    string? HotelUnitName,
    IReadOnlyList<CashSessionLineResponse> Lines,
    IReadOnlyList<CashSessionReceiptResponse> Receipts,
    int DraftReceiptCount);

/// <summary>
/// Sessions de caisse (P1-13) : ouverture par un caissier sur une caisse avec un fond declare,
/// cloture avec comptage par mode de paiement, validation par un responsable.
/// </summary>
public interface ICashSessionService
{
    Task<IReadOnlyList<CashRegisterResponse>> ListRegistersAsync(
        string? hotelUnitCode,
        bool includeInactive,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CashRegisterResponse>> CreateRegisterAsync(
        CreateCashRegisterRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CashRegisterResponse>> UpdateRegisterAsync(
        Guid id,
        UpdateCashRegisterRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Les sessions visibles : toutes celles du perimetre pour un responsable
    /// (<paramref name="canSeeAll"/>), sinon les seules sessions de l'appelant.
    /// </summary>
    Task<ApplicationResult<IReadOnlyList<CashSessionResponse>>> ListSessionsAsync(
        DateOnly? from,
        DateOnly? to,
        string? hotelUnitCode,
        CashSessionStatus? status,
        bool canSeeAll,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>La session ouverte de l'appelant, ou null.</summary>
    Task<CashSessionDetailResponse?> GetCurrentAsync(OperationContext context, CancellationToken cancellationToken);

    Task<ApplicationResult<CashSessionDetailResponse>> GetAsync(
        Guid id,
        bool canSeeAll,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CashSessionDetailResponse>> OpenAsync(
        OpenCashSessionRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Cloture. Le caissier clot sa session ; un responsable (<paramref name="canCloseForOthers"/>)
    /// peut clore celle d'un autre - une caisse abandonnee en fin de service ne doit pas bloquer
    /// la cloture de la journee.
    /// </summary>
    Task<ApplicationResult<CashSessionDetailResponse>> CloseAsync(
        Guid id,
        CloseCashSessionRequest request,
        bool canCloseForOthers,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CashSessionDetailResponse>> ValidateAsync(
        Guid id,
        ValidateCashSessionRequest request,
        OperationContext context,
        CancellationToken cancellationToken);
}
