using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Application.Purchasing;

public sealed record SupplierContractResponse(
    Guid Id,
    Guid SupplierId,
    string SupplierName,
    string? HotelUnitCode,
    string Reference,
    string Subject,
    DateOnly StartDate,
    DateOnly EndDate,
    ContractRenewal Renewal,
    int NoticeDays,
    DateOnly? NoticeDeadline,
    int? DaysToNotice,
    bool IsNoticeDue,
    decimal? AnnualAmount,
    SupplierContractStatus Status,
    DateOnly? TerminatedOn,
    string? ClosureReason,
    string? Note);

public sealed record CreateSupplierContractRequest(
    Guid SupplierId,
    string Reference,
    string Subject,
    DateOnly StartDate,
    DateOnly EndDate,
    ContractRenewal Renewal,
    int NoticeDays,
    string? HotelUnitCode = null,
    decimal? AnnualAmount = null,
    string? Note = null);

public sealed record CloseSupplierContractRequest(DateOnly Date, string Reason);

/// <summary>
/// Contrats fournisseurs : blanchisserie, maintenance, denrees, securite, telecoms.
///
/// LE PREAVIS DE DENONCIATION EST LA RAISON D'ETRE DU MODULE. Un contrat a reconduction tacite
/// qu'on oublie de denoncer repart pour un an. La date limite et le nombre de jours restants sont
/// CALCULES a la lecture ; l'ecran en fait son indicateur d'alerte.
///
/// LE REFERENTIEL FOURNISSEUR EST LU, JAMAIS ECRIT. Ce module ne cree aucun fournisseur, n'en
/// modifie aucun et n'emet aucun bon de commande : il vit a cote du module 12, pas dedans.
///
/// LIMITE DITE : ni facturation, ni rapprochement des factures au contrat, ni suivi des
/// engagements consommes. Le montant annuel sert a trier, pas a comptabiliser.
/// </summary>
public interface ISupplierContractService
{
    Task<ApplicationResult<IReadOnlyList<SupplierContractResponse>>> GetAsync(bool includeClosed, CancellationToken ct);

    Task<ApplicationResult<SupplierContractResponse>> CreateAsync(
        CreateSupplierContractRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<SupplierContractResponse>> ActivateAsync(
        Guid contractId, OperationContext actor, CancellationToken ct);

    /// <summary>Le contrat est alle a son terme.</summary>
    Task<ApplicationResult<SupplierContractResponse>> EndAsync(
        Guid contractId, CloseSupplierContractRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Rupture avant le terme, avec motif obligatoire.</summary>
    Task<ApplicationResult<SupplierContractResponse>> TerminateAsync(
        Guid contractId, CloseSupplierContractRequest request, OperationContext actor, CancellationToken ct);
}
