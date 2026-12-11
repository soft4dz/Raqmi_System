using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Accounting;

/// <summary>
/// Schema de comptabilisation des ventes : quels comptes recoivent quoi, pour une unite.
///
/// POURQUOI CE N'EST PAS DU CODE MAIS UNE DONNEE. Le plan de comptes d'un exploitant est le sien :
/// deux hotels du meme groupe peuvent ventiler leur chiffre d'affaires differemment, et l'ecriture
/// en dur d'un 706100 dans le produit serait fausse pour le premier client qui l'ouvre. Le schema
/// est donc saisi, verifie contre le plan de comptes reel, et c'est un comptable qui le remplit.
///
/// LES TAUX SONT TROIS CHAMPS ET NON UNE TABLE CLE-VALEUR. Le domaine de facturation n'admet que
/// 0, 9 et 19 % (<c>InvoiceLine.AllowedVatRates</c>) : trois champs nommes se relisent, une table
/// generique se remplit de travers et ne se relit pas. Le jour ou un taux s'ajoute, le compilateur
/// et cet ecran posent la question au lieu de laisser passer une ligne sans compte.
///
/// UN COMPTE MANQUANT N'EST PAS UN DEFAUT A ZERO : c'est un refus. Une centralisation qui posterait
/// le chiffre d'affaires en oubliant sa TVA produirait une ecriture desequilibree - ou pire,
/// equilibree sur le mauvais compte.
/// </summary>
public sealed class SalesPostingScheme : AuditableEntity
{
    public const int AccountCodeMaxLength = 20;

    private SalesPostingScheme()
    {
    }

    public SalesPostingScheme(
        string? hotelUnitCode,
        string journalCode,
        string customerAccountCode,
        string? revenueAccountVat0,
        string? revenueAccountVat9,
        string? revenueAccountVat19,
        string? vatAccountVat9,
        string? vatAccountVat19)
    {
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        JournalCode = DomainText.RequireCode(journalCode, nameof(journalCode), 10);
        CustomerAccountCode = DomainText.RequireCode(customerAccountCode, nameof(customerAccountCode), AccountCodeMaxLength);
        RevenueAccountVat0 = DomainText.OptionalCode(revenueAccountVat0, nameof(revenueAccountVat0), AccountCodeMaxLength);
        RevenueAccountVat9 = DomainText.OptionalCode(revenueAccountVat9, nameof(revenueAccountVat9), AccountCodeMaxLength);
        RevenueAccountVat19 = DomainText.OptionalCode(revenueAccountVat19, nameof(revenueAccountVat19), AccountCodeMaxLength);
        VatAccountVat9 = DomainText.OptionalCode(vatAccountVat9, nameof(vatAccountVat9), AccountCodeMaxLength);
        VatAccountVat19 = DomainText.OptionalCode(vatAccountVat19, nameof(vatAccountVat19), AccountCodeMaxLength);
    }

    /// <summary>Unite concernee, ou nul : le schema par defaut du groupe, utilise faute de mieux.</summary>
    public string? HotelUnitCode { get; private set; }

    /// <summary>Journal des ventes qui recevra l'ecriture de centralisation.</summary>
    public string JournalCode { get; private set; } = string.Empty;

    /// <summary>Compte de tiers debite du toutes taxes comprises (classe 41 en SCF).</summary>
    public string CustomerAccountCode { get; private set; } = string.Empty;

    public string? RevenueAccountVat0 { get; private set; }

    public string? RevenueAccountVat9 { get; private set; }

    public string? RevenueAccountVat19 { get; private set; }

    public string? VatAccountVat9 { get; private set; }

    public string? VatAccountVat19 { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Compte de produit du taux, ou nul quand l'exploitant ne l'a pas renseigne.</summary>
    public string? RevenueAccountFor(decimal vatRate) => vatRate switch
    {
        0m => RevenueAccountVat0,
        9m => RevenueAccountVat9,
        19m => RevenueAccountVat19,
        _ => null
    };

    /// <summary>
    /// Compte de TVA collectee du taux. Nul pour le taux zero, ET C'EST NORMAL : une vente
    /// exoneree ne porte pas de TVA, il n'y a rien a crediter.
    /// </summary>
    public string? VatAccountFor(decimal vatRate) => vatRate switch
    {
        9m => VatAccountVat9,
        19m => VatAccountVat19,
        _ => null
    };

    /// <summary>
    /// Ce qui manque pour comptabiliser les taux demandes. Rend des phrases destinees a l'ecran :
    /// une centralisation refusee doit dire QUEL compte manque, pas « schema incomplet ».
    /// </summary>
    public IReadOnlyList<string> MissingAccountsFor(IEnumerable<decimal> vatRates)
    {
        var missing = new List<string>();

        foreach (var rate in vatRates.Distinct().OrderBy(rate => rate))
        {
            if (string.IsNullOrWhiteSpace(RevenueAccountFor(rate)))
            {
                missing.Add($"compte de produit du taux {rate:0.##} %");
            }

            // Le taux zero ne porte pas de TVA : ne rien exiger de lui.
            if (rate > 0m && string.IsNullOrWhiteSpace(VatAccountFor(rate)))
            {
                missing.Add($"compte de TVA collectee du taux {rate:0.##} %");
            }
        }

        return missing;
    }

    public void Update(
        string journalCode,
        string customerAccountCode,
        string? revenueAccountVat0,
        string? revenueAccountVat9,
        string? revenueAccountVat19,
        string? vatAccountVat9,
        string? vatAccountVat19)
    {
        JournalCode = DomainText.RequireCode(journalCode, nameof(journalCode), 10);
        CustomerAccountCode = DomainText.RequireCode(customerAccountCode, nameof(customerAccountCode), AccountCodeMaxLength);
        RevenueAccountVat0 = DomainText.OptionalCode(revenueAccountVat0, nameof(revenueAccountVat0), AccountCodeMaxLength);
        RevenueAccountVat9 = DomainText.OptionalCode(revenueAccountVat9, nameof(revenueAccountVat9), AccountCodeMaxLength);
        RevenueAccountVat19 = DomainText.OptionalCode(revenueAccountVat19, nameof(revenueAccountVat19), AccountCodeMaxLength);
        VatAccountVat9 = DomainText.OptionalCode(vatAccountVat9, nameof(vatAccountVat9), AccountCodeMaxLength);
        VatAccountVat19 = DomainText.OptionalCode(vatAccountVat19, nameof(vatAccountVat19), AccountCodeMaxLength);
    }

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;
}

/// <summary>
/// Trace d'une centralisation des ventes : une journee d'une unite, portee en comptabilite.
///
/// C'EST LA CLE D'IDEMPOTENCE DU MODULE. Rejouer une centralisation - reseau coupe, double clic,
/// reprise apres incident - ne doit pas produire une seconde ecriture pour le meme jour : le
/// chiffre d'affaires serait compte deux fois. Le couple (unite, journee) est unique en base, et
/// un rejeu rend simplement la centralisation deja faite.
///
/// ELLE NE PORTE PAS LES MONTANTS POUR LES RECALCULER, mais pour les CONFRONTER : le jour ou
/// quelqu'un demande pourquoi le compte 411 ne tombe pas sur le journal des ventes, la trace dit
/// combien de factures ont ete prises et pour quel total, sans avoir a rejouer la requete de
/// l'epoque.
/// </summary>
public sealed class SalesCentralisation : AuditableEntity
{
    private SalesCentralisation()
    {
    }

    public SalesCentralisation(
        string hotelUnitCode,
        DateOnly businessDate,
        Guid journalEntryId,
        int invoiceCount,
        decimal totalExclVat,
        decimal totalVat,
        DateTimeOffset now,
        string actor)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        BusinessDate = businessDate;
        JournalEntryId = journalEntryId;
        InvoiceCount = invoiceCount;
        TotalExclVat = totalExclVat;
        TotalVat = totalVat;
        CentralisedAt = now;
        CentralisedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public DateOnly BusinessDate { get; private set; }

    /// <summary>L'ecriture produite - un BROUILLON : rien n'entre au livre sans geste humain.</summary>
    public Guid JournalEntryId { get; private set; }

    public int InvoiceCount { get; private set; }

    public decimal TotalExclVat { get; private set; }

    public decimal TotalVat { get; private set; }

    public decimal TotalInclVat => TotalExclVat + TotalVat;

    public DateTimeOffset CentralisedAt { get; private set; }

    public string CentralisedBy { get; private set; } = string.Empty;
}
