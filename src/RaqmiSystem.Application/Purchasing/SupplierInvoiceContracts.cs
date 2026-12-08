using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Application.Purchasing;

/// <summary>Ce que le rapprochement dit d'une ligne.</summary>
public enum MatchLineStatus
{
    /// <summary>Commandé, reçu, facturé : les trois concordent.</summary>
    Conforme = 1,

    /// <summary>On facture plus - ou moins - qu'il n'a été reçu.</summary>
    EcartQuantite = 2,

    /// <summary>Le prix unitaire facturé n'est pas celui commandé.</summary>
    EcartPrix = 3,

    /// <summary>Les deux à la fois.</summary>
    EcartQuantiteEtPrix = 4,

    /// <summary>Ligne sans commande : port, prestation, remise. Ce n'est pas un écart.</summary>
    HorsCommande = 5,

    /// <summary>Ligne de la commande que cette facture ne couvre pas. Pour information.</summary>
    NonFacturee = 6
}

/// <summary>
/// Une ligne du rapprochement à trois voies : commandé, reçu, facturé côte à côte.
/// </summary>
/// <param name="PreviouslyInvoicedQuantity">
/// Ce que les AUTRES factures vivantes ont déjà facturé sur cette même ligne de commande.
/// Sans ce cumul, deux factures pourraient chacune « tenir dans le reçu » et ensemble le
/// dépasser — c'est la façon la plus discrète de payer deux fois la même marchandise.
/// </param>
public sealed record MatchLine(
    int LineNumber,
    string Designation,
    Guid? PurchaseOrderLineId,
    string? ItemCode,
    decimal OrderedQuantity,
    decimal ReceivedQuantity,
    decimal InvoicedQuantity,
    decimal PreviouslyInvoicedQuantity,
    decimal OrderedUnitPrice,
    decimal InvoicedUnitPrice,
    decimal QuantityVariance,
    decimal PriceVariance,
    decimal AmountVariance,
    MatchLineStatus Status,
    string Detail);

/// <summary>
/// Le rapprochement complet d'une facture.
///
/// CALCULÉ, JAMAIS STOCKÉ — même principe que les alertes d'échéance. Une réception saisie en
/// retard corrige alors l'écart de quantité d'elle-même, sans que personne ait à relancer quoi que
/// ce soit. Un écart figé en base resterait faux jusqu'à ce qu'on y repasse.
///
/// Ce qui est figé, c'est ce que quelqu'un a DÉCIDÉ : le motif écrit à l'approbation.
/// </summary>
public sealed record ThreeWayMatch(
    Guid InvoiceId,
    string Reference,
    string SupplierNumber,
    Guid? PurchaseOrderId,
    string? PurchaseOrderNumber,
    bool HasVariance,
    decimal DeclaredTotalExclVat,
    decimal LinesTotalExclVat,
    decimal HeaderVariance,
    decimal TotalAmountVariance,
    IReadOnlyList<MatchLine> Lines,
    // Phrases humaines, pas des codes : ce sont elles que l'opérateur lit avant d'approuver.
    IReadOnlyList<string> Findings);

public sealed record SupplierInvoiceResponse(
    Guid Id,
    string Reference,
    string HotelUnitCode,
    string SupplierCode,
    string SupplierNumber,
    Guid? PurchaseOrderId,
    string? PurchaseOrderNumber,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    int DaysToDue,
    bool IsOverdue,
    decimal DeclaredTotalExclVat,
    decimal DeclaredVatAmount,
    decimal DeclaredTotalInclVat,
    SupplierInvoiceStatus Status,
    DateTimeOffset ReceivedAt,
    string ReceivedBy,
    DateTimeOffset? ApprovedAt,
    string? ApprovedBy,
    bool ApprovedWithVariance,
    string? VarianceJustification,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    string? ClosureReason,
    int LineCount,
    bool HasVariance);

public sealed record SupplierInvoiceLineRequest(
    Guid? PurchaseOrderLineId,
    string Designation,
    decimal Quantity,
    decimal UnitPrice,
    decimal VatRate);

public sealed record RecordSupplierInvoiceRequest(
    string HotelUnitCode,
    string SupplierCode,
    string SupplierNumber,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    decimal DeclaredTotalExclVat,
    decimal DeclaredVatAmount,
    IReadOnlyList<SupplierInvoiceLineRequest> Lines,
    Guid? PurchaseOrderId = null);

public sealed record AmendSupplierInvoiceRequest(
    DateOnly InvoiceDate,
    DateOnly DueDate,
    decimal DeclaredTotalExclVat,
    decimal DeclaredVatAmount,
    IReadOnlyList<SupplierInvoiceLineRequest> Lines);

public sealed record ApproveSupplierInvoiceRequest(string? Justification = null);

public sealed record CloseSupplierInvoiceRequest(string Reason);

/// <summary>
/// Factures fournisseurs et rapprochement à trois voies (module 12).
///
/// LE CHAÎNON QUI MANQUAIT. La commande et la réception existaient ; la facture n'existait nulle
/// part. Son absence bloquait trois sous-modules à elle seule : le rapprochement, les échéances de
/// paiement, et le volet achats de l'alimentation comptable.
///
/// TROIS VOIES, ET LA TROISIÈME EST CUMULATIVE. Commandé et reçu vivent déjà sur la ligne de
/// commande (<c>Quantity</c>, <c>QuantityReceived</c>) ; ce module apporte le facturé. Le
/// rapprochement compare la quantité facturée par CET ENSEMBLE DE FACTURES à ce qui a été reçu —
/// pas seulement par celle-ci, sinon deux factures pourraient chacune tenir dans le reçu et
/// ensemble le dépasser.
///
/// UN ÉCART N'EST PAS UN REFUS. Dans un hôtel, une facture légèrement supérieure à la commande se
/// paie tous les jours : hausse convenue, frais de port, arrondi. Ce qui est inacceptable, c'est de
/// la payer sans que personne ne l'ait dit. Le module oblige donc à ÉCRIRE POURQUOI, et fige ce
/// motif.
///
/// IL NE PAIE RIEN, IL N'ÉCRIT RIEN EN COMPTABILITÉ. Approuver dit « bon à payer » ; le règlement
/// se fait en trésorerie, l'écriture par l'alimentation comptable. Le module dit ce qu'il doit, il
/// ne le fait pas à la place des autres.
/// </summary>
public interface ISupplierInvoiceService
{
    Task<ApplicationResult<IReadOnlyList<SupplierInvoiceResponse>>> GetAsync(
        bool includeClosed, SupplierInvoiceStatus? status, CancellationToken ct);

    Task<ApplicationResult<SupplierInvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken ct);

    /// <summary>Le rapprochement à trois voies, recalculé à chaque appel.</summary>
    Task<ApplicationResult<ThreeWayMatch>> MatchAsync(Guid invoiceId, CancellationToken ct);

    Task<ApplicationResult<SupplierInvoiceResponse>> RecordAsync(
        RecordSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<SupplierInvoiceResponse>> AmendAsync(
        Guid invoiceId, AmendSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Bon à payer. Le service REFAIT le rapprochement avant d'approuver : un motif d'écart saisi
    /// il y a dix minutes ne dit rien de l'état actuel, et la garde doit porter sur ce qui est vrai
    /// au moment de l'engagement.
    /// </summary>
    Task<ApplicationResult<SupplierInvoiceResponse>> ApproveAsync(
        Guid invoiceId, ApproveSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<SupplierInvoiceResponse>> RejectAsync(
        Guid invoiceId, CloseSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<SupplierInvoiceResponse>> CancelAsync(
        Guid invoiceId, CloseSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct);
}
