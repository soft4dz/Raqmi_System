using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Accounting;

public sealed record SalesPostingSchemeResponse(
    Guid Id,
    string? HotelUnitCode,
    string JournalCode,
    string CustomerAccountCode,
    string? RevenueAccountVat0,
    string? RevenueAccountVat9,
    string? RevenueAccountVat19,
    string? VatAccountVat9,
    string? VatAccountVat19,
    bool IsActive);

public sealed record SaveSalesPostingSchemeRequest(
    string JournalCode,
    string CustomerAccountCode,
    string? HotelUnitCode = null,
    string? RevenueAccountVat0 = null,
    string? RevenueAccountVat9 = null,
    string? RevenueAccountVat19 = null,
    string? VatAccountVat9 = null,
    string? VatAccountVat19 = null);

/// <summary>Une ligne de l'ecriture telle qu'elle sera - ou a ete - portee.</summary>
public sealed record PostingLinePreview(
    string AccountCode,
    string Label,
    decimal Debit,
    decimal Credit);

/// <summary>
/// Ce qu'une centralisation produirait pour une journee, SANS rien ecrire.
///
/// <paramref name="Blocking"/> porte ce qui empeche de comptabiliser - un compte absent du schema,
/// une periode close. Tant qu'il n'est pas vide, l'ecran montre l'ecriture mais le bouton reste
/// eteint : voir ce qui serait poste est utile meme quand ca ne peut pas l'etre, c'est justement
/// comme ca qu'on repare le schema.
/// </summary>
public sealed record SalesCentralisationPreview(
    string HotelUnitCode,
    DateOnly BusinessDate,
    int InvoiceCount,
    decimal TotalExclVat,
    decimal TotalVat,
    decimal TotalInclVat,
    IReadOnlyList<PostingLinePreview> Lines,
    IReadOnlyList<string> Blocking,
    Guid? AlreadyCentralisedEntryId);

public sealed record SalesCentralisationResponse(
    Guid Id,
    string HotelUnitCode,
    DateOnly BusinessDate,
    Guid JournalEntryId,
    string? JournalEntryNumber,
    int InvoiceCount,
    decimal TotalExclVat,
    decimal TotalVat,
    decimal TotalInclVat,
    DateTimeOffset CentralisedAt,
    string CentralisedBy);

/// <summary>
/// Alimentation comptable : porte en comptabilite ce que l'exploitation a produit.
///
/// LE MANQUE QU'IL COMBLE. Jusqu'ici AUCUN module n'ecrivait en comptabilite :
/// <c>IAccountingService</c> n'etait reference que par ses propres routes, et un exploitant qui
/// encaissait au bar devait ressaisir l'ecriture a la main le lendemain. La comptabilite SCF
/// existait ; elle vivait a cote de l'exploitation, pas dessous.
///
/// TROIS DECISIONS PORTENT CE MODULE.
///
/// 1. IL PRODUIT DES BROUILLONS, JAMAIS DES ECRITURES COMPTABILISEES. Le cycle brouillon puis
///    comptabilisation existe deja dans <c>JournalEntry</c> ; l'alimentation s'arrete au premier.
///    Rien n'entre au livre sans qu'un humain l'ait regarde - c'est ce qu'un comptable exige, et
///    c'est aussi ce qui rend une erreur de schema rattrapable : un brouillon s'annule.
///
/// 2. IL CENTRALISE PAR JOURNEE, il ne poste pas a chaque facture. Une ecriture par facture
///    noierait le journal des ventes ; c'est aussi ce que fait un night audit, et la journee
///    metier existe deja dans le produit.
///
/// 3. IL REFUSE PLUTOT QUE DE DEVINER. Un taux de TVA sans compte configure arrete la
///    centralisation et NOMME le compte manquant. Poster le chiffre d'affaires en oubliant sa TVA
///    produirait une ecriture fausse et equilibree - la pire des deux.
///
/// PERIMETRE DE CE LOT : les FACTURES DE VENTE emises. Les encaissements de tresorerie, les
/// tickets de point de vente et la paie ne sont PAS centralises ; ils suivront, sur le meme
/// mecanisme. Voir docs/modules/alimentation-comptable.md.
/// </summary>
public interface IAccountingFeedService
{
    Task<ApplicationResult<IReadOnlyList<SalesPostingSchemeResponse>>> GetSchemesAsync(CancellationToken ct);

    /// <summary>Cree ou remplace le schema d'une unite - ou celui du groupe quand l'unite est nulle.</summary>
    Task<ApplicationResult<SalesPostingSchemeResponse>> SaveSchemeAsync(
        SaveSalesPostingSchemeRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Ce qui serait poste pour cette journee. N'ecrit rien.</summary>
    Task<ApplicationResult<SalesCentralisationPreview>> PreviewAsync(
        string hotelUnitCode, DateOnly businessDate, CancellationToken ct);

    /// <summary>
    /// Porte la journee en comptabilite, sous forme de brouillon. Idempotent : rejouer rend la
    /// centralisation deja faite au lieu d'en creer une seconde.
    /// </summary>
    Task<ApplicationResult<SalesCentralisationResponse>> CentraliseAsync(
        string hotelUnitCode, DateOnly businessDate, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<SalesCentralisationResponse>>> GetCentralisationsAsync(
        DateOnly from, DateOnly to, CancellationToken ct);
}
