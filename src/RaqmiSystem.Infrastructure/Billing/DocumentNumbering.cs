using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Billing;

/// <summary>
/// Numérotation légale des pièces de vente, PAR ÉTABLISSEMENT ET PAR ANNÉE D'ÉMISSION.
///
/// Chaque établissement (<see cref="HotelUnit"/>) tient deux séries par année, l'une pour ses
/// factures (<c>FAC-{préfixe}-{année}-{séquence}</c>), l'autre pour ses avoirs
/// (<c>AV-{préfixe}-{année}-{séquence}</c>). La séquence suivante est « max + 1 » sur la série :
/// rien n'est réservé d'avance, une émission abandonnée ne consomme donc aucun numéro et la série
/// reste sans trou. Le doublon, lui, est interdit en base par les index uniques
/// <c>ux_invoices_unit_year_sequence</c> et <c>ux_credit_notes_unit_year_sequence</c> : deux
/// émissions concurrentes qui calculent le même numéro se heurtent à l'index et l'une recommence.
///
/// Les pièces émises avant cette numérotation (préfixe nul, ancien format <c>FAC-{année}-…</c>)
/// gardent leur numéro et restent hors des séries par établissement : elles ne comptent pas dans
/// le « max », et leur ancienne unicité par année est conservée par un index filtré. La série d'un
/// établissement commence donc à 000001 sous son préfixe, quelle que soit l'année du basculement.
/// </summary>
internal static class DocumentNumbering
{
    /// <summary>
    /// Le préfixe sous lequel l'établissement numérote, ou le refus à rendre. Refuse quand un autre
    /// établissement numérote sous le même préfixe : les deux séries produiraient les mêmes
    /// numéros, que l'index unique du numéro refuserait à chaque émission.
    /// </summary>
    public static async Task<(string? Prefix, string? Failure)> ResolvePrefixAsync(
        RaqmiDbContext dbContext,
        string hotelUnitCode,
        CancellationToken cancellationToken)
    {
        var units = await dbContext.HotelUnits
            .AsNoTracking()
            .Select(unit => new { unit.Code, unit.DocumentPrefix })
            .ToArrayAsync(cancellationToken);

        var own = units.SingleOrDefault(unit => unit.Code == hotelUnitCode);

        if (own is null)
        {
            return (null, $"L'etablissement {hotelUnitCode} de la piece est introuvable : elle ne peut pas etre numerotee.");
        }

        var prefix = own.DocumentPrefix ?? HotelUnit.DeriveDocumentPrefix(own.Code);

        var sharedWith = units
            .Where(unit => unit.Code != own.Code)
            .FirstOrDefault(unit => (unit.DocumentPrefix ?? HotelUnit.DeriveDocumentPrefix(unit.Code)) == prefix);

        if (sharedWith is not null)
        {
            return (null,
                $"Le prefixe de numerotation {prefix} est aussi celui de l'etablissement {sharedWith.Code} : " +
                $"choisissez un prefixe distinct pour l'etablissement {own.Code} avant d'emettre.");
        }

        return (prefix, null);
    }

    /// <summary>Séquence suivante de la série des factures de l'établissement pour l'année.</summary>
    public static async Task<int> NextInvoiceSequenceAsync(
        RaqmiDbContext dbContext,
        string hotelUnitCode,
        int year,
        CancellationToken cancellationToken)
    {
        var maxSequence = await dbContext.Set<Invoice>()
            .Where(invoice => invoice.HotelUnitCode == hotelUnitCode
                && invoice.IssuedYear == year
                && invoice.NumberPrefix != null)
            .MaxAsync(invoice => invoice.IssuedSequence, cancellationToken);

        return (maxSequence ?? 0) + 1;
    }

    /// <summary>Séquence suivante de la série des avoirs de l'établissement pour l'année.</summary>
    public static async Task<int> NextCreditNoteSequenceAsync(
        RaqmiDbContext dbContext,
        string hotelUnitCode,
        int year,
        CancellationToken cancellationToken)
    {
        var maxSequence = await dbContext.Set<CreditNote>()
            .Where(note => note.HotelUnitCode == hotelUnitCode
                && note.IssuedYear == year
                && note.NumberPrefix != null)
            .MaxAsync(note => (int?)note.IssuedSequence, cancellationToken);

        return (maxSequence ?? 0) + 1;
    }

    /// <summary>
    /// Vrai quand l'établissement a déjà numéroté une pièce dans sa série : son préfixe est alors
    /// figé, faute de quoi une même série porterait deux préfixes et un préfixe abandonné pourrait
    /// être repris par un autre établissement, avec des numéros en double.
    /// </summary>
    public static async Task<bool> HasNumberedDocumentsAsync(
        RaqmiDbContext dbContext,
        string hotelUnitCode,
        CancellationToken cancellationToken)
    {
        return await dbContext.Set<Invoice>().AnyAsync(
                invoice => invoice.HotelUnitCode == hotelUnitCode && invoice.NumberPrefix != null,
                cancellationToken)
            || await dbContext.Set<CreditNote>().AnyAsync(
                note => note.HotelUnitCode == hotelUnitCode && note.NumberPrefix != null,
                cancellationToken);
    }
}
