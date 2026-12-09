using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Infrastructure.Compliance;

namespace RaqmiSystem.Infrastructure.Lodging;

/// <summary>
/// LA TAXE DE SEJOUR SE POSE D'OFFICE AU DEPART.
///
/// Laissee a un geste de la reception, elle s'oublie - et une taxe oubliee est une taxe que
/// l'hotel reverse de sa poche, puisque la recette des impots la calcule sur les nuitees. La
/// preparation du depart la liquide donc, dans la meme transaction que le rattrapage des nuitees :
/// le client voit sa note COMPLETE avant de payer, et le depart refuse un solde non nul comme pour
/// toute autre ligne.
///
/// POURQUOI LA, ET PAS A L'ARRIVEE OU AU NIGHT AUDIT. Au depart, le sejour est connu pour de bon :
/// les prolongations sont faites, les fiches de police - qui portent les exonerations - sont
/// saisies. Liquider a l'arrivee figerait un sejour qui peut encore changer. Et la taxe est
/// COLLECTEE au depart : c'est le mois du depart que la declaration vise (art. 266 septies).
///
/// MEME CALCUL ET MEME CLE QUE LE GESTE MANUEL (<see cref="TouristTaxLiquidation"/>). Une taxe deja
/// liquidee a la main n'est pas reposee ; une unite sans bareme applicable n'a rien a poser - le
/// depart n'est jamais bloque par l'absence de bareme, qui est une decision de la direction.
/// </summary>
public sealed partial class LodgingService
{
    private async Task<TouristTaxAssessment?> ApplyTouristTaxAsync(
        Reservation reservation,
        IReadOnlyList<Folio> folios,
        Folio guestFolio,
        DateOnly businessDate,
        OperationContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var source = TouristTaxLiquidation.SourceReference(reservation.Number);

        // La cle se cherche sur TOUS les folios du sejour : une taxe transferee sur le folio de la
        // societe reste une taxe posee.
        if (folios.Any(folio => folio.HasCharge(source))
            || await dbContext.Set<TouristTaxAssessment>()
                .AnyAsync(assessment => assessment.ReservationId == reservation.Id, cancellationToken))
        {
            return null;
        }

        var tariff = await TouristTaxLiquidation.ResolveTariffAsync(
            dbContext, reservation.HotelUnitCode, reservation.ArrivalDate, cancellationToken);

        if (tariff is null)
        {
            return null;
        }

        var target = guestFolio.IsOpen ? guestFolio : folios.FirstOrDefault(folio => folio.IsOpen);

        if (target is null)
        {
            return null;
        }

        var exempt = await TouristTaxLiquidation.CountExemptAsync(dbContext, reservation.Id, cancellationToken);
        var (assessment, _) = TouristTaxLiquidation.Build(
            reservation, tariff, exempt, automatic: true, now, context.UserName);

        // Rien a liquider (toutes les personnes exonerees, reduction de 100 %) : rien a poser.
        if (assessment is null)
        {
            return null;
        }

        dbContext.Add(assessment);

        target.AddCharge(new FolioCharge(
            reservation.DepartureDate,
            TouristTaxLiquidation.FolioLabel(assessment),
            assessment.Amount,
            ChargeKind.Tax,
            reference: reservation.Number,
            sourceReference: source,
            businessDate: businessDate));

        AddJournalEntry(
            reservation,
            ReservationEventKind.FolioCharged,
            $"Taxe de sejour liquidee d'office au depart : {assessment.Amount:0.00}.",
            context,
            now,
            businessDate);

        // Comme pour la liquidation manuelle : des comptes et un montant, aucune identite.
        await WriteAuditAsync(
            "compliance.tourist_tax.assessed",
            "hotel_compliance",
            assessment.Id,
            context,
            new
            {
                reservation.Number,
                reservation.HotelUnitCode,
                assessment.TaxablePersons,
                assessment.ExemptPersons,
                assessment.Nights,
                assessment.ReductionPercent,
                assessment.Amount,
                Automatic = true
            },
            cancellationToken);

        return assessment;
    }
}
