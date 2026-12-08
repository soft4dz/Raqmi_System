namespace RaqmiSystem.Application.Billing;

/// <summary>
/// Demande d'emission d'une facture d'avoir contre une facture emise. <see cref="Lines"/> nul ou
/// vide : avoir TOTAL (tout ce qui reste a crediter). Sinon avoir PARTIEL : pour chaque ligne de la
/// facture designee par son numero, la quantite a crediter. Le motif est obligatoire.
/// </summary>
public sealed record IssueCreditNoteRequest(
    string Reason,
    IReadOnlyCollection<CreditNoteLineRequest>? Lines = null);

public sealed record CreditNoteLineRequest(int InvoiceLineNumber, decimal Quantity);

public sealed record CreditNoteLineResponse(
    Guid Id,
    int LineNumber,
    int OriginalLineNumber,
    string Designation,
    string? ArticleCode,
    decimal Quantity,
    decimal UnitPrice,
    decimal VatRate,
    decimal LineTotalExclVat,
    decimal VatAmount,
    decimal LineTotalInclVat);

public sealed record CreditNoteResponse(
    Guid Id,
    string Number,
    Guid OriginalInvoiceId,
    string OriginalInvoiceNumber,
    DateOnly OriginalInvoiceDate,
    string CustomerCode,
    string CustomerName,
    string HotelUnitCode,
    DateOnly CreditNoteDate,
    string Reason,
    bool FullyCreditsInvoice,
    decimal TotalExclVat,
    decimal TotalVat,
    decimal TotalInclVat,
    IReadOnlyCollection<CreditNoteLineResponse> Lines,
    DateTimeOffset IssuedAt,
    string IssuedBy,
    string? CustomerNif,
    string? CustomerRc,
    string? CustomerAi,
    string? CustomerNis,
    string? CustomerAddress,
    string? IssuerName,
    string? IssuerNif,
    string? IssuerRc,
    string? IssuerAi,
    string? IssuerNis,
    string? IssuerAddress,
    decimal StampDutyAmount = 0m)
{
    /// <summary>Total de l'avoir : TTC + droit de timbre contre-passe (hors TVA).</summary>
    public decimal TotalToRefund => TotalInclVat + StampDutyAmount;
}
