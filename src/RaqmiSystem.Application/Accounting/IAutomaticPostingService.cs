using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Accounting;

namespace RaqmiSystem.Application.Accounting;

public sealed record AutomaticPostingSettingsResponse(
    Guid Id,
    string? HotelUnitCode,
    bool IsEnabled,
    DateOnly StartsOn,
    bool PostImmediately,
    string? CashJournalCode,
    string? BankJournalCode,
    string? CashAccountCode,
    string? CardAccountCode,
    string? ChequeAccountCode,
    string? TransferAccountCode,
    string? UnallocatedReceiptAccountCode,
    string? PurchaseJournalCode,
    string? SupplierAccountCode,
    string? PurchaseExpenseAccountCode,
    string? PurchaseVatAccountCode,
    string? StampDutyAccountCode);

public sealed record SaveAutomaticPostingSettingsRequest(
    bool IsEnabled,
    DateOnly StartsOn,
    string? HotelUnitCode = null,
    bool PostImmediately = false,
    string? CashJournalCode = null,
    string? BankJournalCode = null,
    string? CashAccountCode = null,
    string? CardAccountCode = null,
    string? ChequeAccountCode = null,
    string? TransferAccountCode = null,
    string? UnallocatedReceiptAccountCode = null,
    string? PurchaseJournalCode = null,
    string? SupplierAccountCode = null,
    string? PurchaseExpenseAccountCode = null,
    string? PurchaseVatAccountCode = null,
    string? StampDutyAccountCode = null);

/// <summary>
/// Une piece qui attend son ecriture. <paramref name="Blocking"/> vide : elle sera portee au
/// prochain passage ; sinon il dit QUOI reparer (un compte absent, une periode close).
/// </summary>
public sealed record PendingPostingResponse(
    AutomaticPostingSource SourceType,
    Guid SourceId,
    string SourceNumber,
    string HotelUnitCode,
    DateOnly SourceDate,
    decimal Amount,
    string? JournalCode,
    IReadOnlyList<PostingLinePreview> Lines,
    IReadOnlyList<string> Blocking);

/// <summary>Le lien piece -> ecriture, avec ce qu'il est devenu.</summary>
public sealed record AutomaticPostingResponse(
    Guid Id,
    AutomaticPostingSource SourceType,
    Guid SourceId,
    string SourceNumber,
    string HotelUnitCode,
    DateOnly SourceDate,
    decimal Amount,
    Guid JournalEntryId,
    string? JournalEntryNumber,
    string? JournalEntryStatus,
    DateTimeOffset GeneratedAt,
    string GeneratedBy,
    AutomaticPostingClosure? Closure,
    Guid? ReversalEntryId,
    DateTimeOffset? ClosedAt,
    string? ClosedBy);

/// <summary>
/// Bilan d'un passage. Les compteurs disent ce qui a ete fait ; <paramref name="Problems"/> dit,
/// piece par piece, ce qui a ete refuse par la comptabilite (periode close, compte inactif) ou
/// suspendu par les regles.
/// </summary>
public sealed record AutomaticPostingRunResponse(
    int Generated,
    int Posted,
    int DraftsCancelled,
    int Reversed,
    int Abandoned,
    int Pending,
    IReadOnlyList<string> Problems);

/// <summary>
/// Ecritures automatiques : chaque piece d'exploitation produit SON ecriture, une seule fois.
///
/// LE PERIMETRE (v1) : factures de vente emises, avoirs, encaissements confirmes, factures
/// fournisseurs approuvees. Une piece annulee apres generation voit son brouillon annule, ou son
/// ecriture contre-passee si elle etait deja comptabilisee.
///
/// AUTOMATIQUE VEUT DIRE SANS CLIC, PAS SANS CONTROLE. Un passage periodique cote serveur porte
/// les pieces nouvelles ; le meme passage se declenche a la demande. Tout passe par
/// <see cref="IAccountingService"/> : periode close, compte inconnu ou journal inactif refusent
/// exactement comme une saisie manuelle.
///
/// IDEMPOTENT. Le lien piece -> ecriture est unique en base pour une piece vivante : rejouer, meme
/// en parallele, ne double rien.
/// </summary>
public interface IAutomaticPostingService
{
    Task<ApplicationResult<IReadOnlyList<AutomaticPostingSettingsResponse>>> GetSettingsAsync(CancellationToken ct);

    Task<ApplicationResult<AutomaticPostingSettingsResponse>> SaveSettingsAsync(
        SaveAutomaticPostingSettingsRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Les pieces sans ecriture, avec ce qui les retient. N'ecrit rien.</summary>
    Task<ApplicationResult<IReadOnlyList<PendingPostingResponse>>> GetPendingAsync(
        string? hotelUnitCode, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<AutomaticPostingResponse>>> GetPostingsAsync(
        DateOnly from, DateOnly to, string? hotelUnitCode, CancellationToken ct);

    /// <summary>Un passage, dans le perimetre de l'utilisateur.</summary>
    Task<ApplicationResult<AutomaticPostingRunResponse>> RunAsync(
        string? hotelUnitCode, OperationContext actor, CancellationToken ct);

    /// <summary>Le passage periodique : toutes les unites, au nom du systeme.</summary>
    Task<AutomaticPostingRunResponse> RunForAllUnitsAsync(OperationContext actor, CancellationToken ct);
}

/// <summary>Bilan et compte de resultat SCF, sur les ecritures comptabilisees.</summary>
public interface IFinancialStatementService
{
    Task<BalanceSheetResponse> GetBalanceSheetAsync(DateOnly asOf, CancellationToken ct);

    Task<IncomeStatementResponse> GetIncomeStatementAsync(DateOnly? from, DateOnly to, CancellationToken ct);
}
