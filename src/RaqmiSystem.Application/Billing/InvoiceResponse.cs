using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Application.Billing;

public sealed record InvoiceResponse(
    Guid Id,
    string? Number,
    string CustomerCode,
    string? CustomerName,
    string HotelUnitCode,
    DateOnly InvoiceDate,
    InvoiceStatus Status,
    decimal TotalExclVat,
    decimal TotalVat,
    decimal TotalInclVat,
    IReadOnlyCollection<InvoiceLineResponse> Lines,
    bool CanEdit,
    DateTimeOffset? IssuedAt,
    string? IssuedBy,
    DateTimeOffset? PaidAt,
    string? PaidBy,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    string? CancellationReason,
    string? IssuerName,
    string? IssuerNif,
    string? IssuerRc,
    string? IssuerAi,
    string? IssuerNis,
    string? IssuerAddress,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    Guid? CashReceiptId = null,
    decimal CreditedTotalInclVat = 0m,
    decimal AmountDue = 0m,
    PaymentMethod? SettlementMethod = null,
    decimal StampDutyBase = 0m,
    decimal StampDutyAmount = 0m,
    decimal CreditedStampDuty = 0m)
{
    /// <summary>Droit de timbre encore du (determine moins contre-passe par les avoirs).</summary>
    public decimal StampDutyDue => StampDutyAmount - CreditedStampDuty;

    /// <summary>« Net a payer » de la facture : TTC + droit de timbre (hors TVA).</summary>
    public decimal TotalToPay => TotalInclVat + StampDutyAmount;

    /// <summary>Ce que le client doit encore : reste du TTC + droit de timbre encore du.</summary>
    public decimal AmountDueWithStampDuty => AmountDue + StampDutyDue;
}
