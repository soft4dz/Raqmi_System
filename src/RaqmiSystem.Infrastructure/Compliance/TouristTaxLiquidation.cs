using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Compliance;

/// <summary>
/// Le calcul d'une liquidation de taxe de sejour, partage par les DEUX chemins qui la posent : le
/// geste de la reception (<see cref="HotelComplianceService.AssessTouristTaxAsync"/>) et la
/// liquidation d'office a la preparation du depart (module Hebergement).
///
/// UN SEUL CALCUL, UNE SEULE CLE. Deux calculs finiraient par diverger - le jour ou l'un apprend
/// l'exoneration et l'autre non, deux clients au meme sejour paient deux montants. Et la cle
/// d'idempotence posee sur le folio est la meme des deux cotes : l'index unique (folio, cle) et
/// l'index unique de la liquidation (sejour) ferment chacun la porte a une double pose.
/// </summary>
internal static class TouristTaxLiquidation
{
    /// <summary>Prefixe de la cle d'idempotence posee sur le folio. Ne change jamais.</summary>
    public const string SourcePrefix = "TAXE-SEJOUR:";

    public static string SourceReference(string reservationNumber) => SourcePrefix + reservationNumber;

    /// <summary>
    /// Bareme de l'unite, sinon celui du groupe, applicable A LA DATE D'ARRIVEE : c'est celle qui
    /// fixe le tarif du sejour, pas la date de liquidation.
    /// </summary>
    public static Task<TouristTaxTariff?> ResolveTariffAsync(
        RaqmiDbContext db,
        string hotelUnitCode,
        DateOnly arrivalDate,
        CancellationToken ct) =>
        db.Set<TouristTaxTariff>()
            .AsNoTracking()
            .Where(current => current.IsActive
                && (current.HotelUnitCode == hotelUnitCode || current.HotelUnitCode == null)
                && current.EffectiveFrom <= arrivalDate
                && (current.EffectiveTo == null || current.EffectiveTo >= arrivalDate))
            .OrderByDescending(current => current.HotelUnitCode)
            .FirstOrDefaultAsync(ct);

    /// <summary>Personnes exonerees sur leur fiche de police vivante.</summary>
    public static Task<int> CountExemptAsync(RaqmiDbContext db, Guid reservationId, CancellationToken ct) =>
        db.Set<PoliceRecord>()
            .AsNoTracking()
            .CountAsync(
                record => record.ReservationId == reservationId
                    && !record.IsCancelled
                    && record.TaxExemptionReason != null,
                ct);

    /// <summary>
    /// Construit la liquidation, ou dit pourquoi il n'y a rien a liquider. Le refus est une phrase
    /// pour la reception ; la liquidation d'office, elle, se contente de ne rien poser.
    /// </summary>
    public static (TouristTaxAssessment? Assessment, string? Refusal) Build(
        Reservation stay,
        TouristTaxTariff tariff,
        int exemptPersons,
        bool automatic,
        DateTimeOffset now,
        string actor)
    {
        var computation = tariff.Compute(stay.Adults, stay.Children, exemptPersons);

        try
        {
            var assessment = new TouristTaxAssessment(
                stay.Id,
                stay.HotelUnitCode,
                stay.Number,
                tariff.Id,
                tariff.AmountPerPersonPerNight,
                computation.TaxablePersons,
                stay.Nights,
                stay.ArrivalDate,
                stay.DepartureDate,
                SourceReference(stay.Number),
                now,
                actor,
                computation.ExemptPersons,
                computation.ReductionPercent,
                tariff.Classification,
                automatic);

            assessment.MarkCreated(actor, now);

            return (assessment, null);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return (null, exception.Message);
        }
    }

    /// <summary>
    /// LIBELLE ACCENTUE, contrairement aux commentaires : il part sur la NOTE D'UN CLIENT, et la
    /// charte est explicite - tout libelle visible est en francais accentue.
    /// </summary>
    public static string FolioLabel(TouristTaxAssessment assessment)
    {
        var label = $"Taxe de séjour — {assessment.TaxablePersons} personne(s) × {assessment.Nights} nuit(s)";

        return assessment.ReductionPercent > 0
            ? $"{label}, réduction familiale {assessment.ReductionPercent} %"
            : label;
    }
}
