using RaqmiSystem.Application.Revenue;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Tests;

public sealed class UnitDashboardTests
{
    private static readonly DateOnly BusinessDate = new(2026, 8, 28);

    [Fact]
    public void Build_counts_missing_draft_submitted_and_validated_units()
    {
        var calculator = new UnitDashboardCalculator();

        var missingUnit = new HotelUnit("EL-MANAR", "Hotel El Manar", HotelUnitType.Hotel, 1);
        var draftUnit = new HotelUnit("EL-MARSA", "Hotel El Marsa", HotelUnitType.Hotel, 2);
        var submittedUnit = new HotelUnit("EL-RIADH", "Hotel El Riadh", HotelUnitType.Hotel, 3);
        var validatedUnit = new HotelUnit("EL-YASMINE", "Hotel El Yasmine", HotelUnitType.Hotel, 4);

        var draftRevenue = new DailyRevenue(BusinessDate, draftUnit.Code, 100m, 20m, 10m, 5m);

        var submittedRevenue = new DailyRevenue(BusinessDate, submittedUnit.Code, 200m, 40m, 15m, 10m);
        submittedRevenue.Submit("controller", DateTimeOffset.UtcNow);

        var validatedRevenue = new DailyRevenue(BusinessDate, validatedUnit.Code, 300m, 60m, 20m, 15m);
        validatedRevenue.Submit("controller", DateTimeOffset.UtcNow);
        validatedRevenue.Validate("director", DateTimeOffset.UtcNow);

        var result = calculator.Build(
            BusinessDate,
            [missingUnit, draftUnit, submittedUnit, validatedUnit],
            [draftRevenue, submittedRevenue, validatedRevenue]);

        Assert.Equal(4, result.TotalUnits);
        Assert.Equal(3, result.UnitsWithEntry);
        Assert.Equal(1, result.UnitsMissing);
        Assert.Equal(1, result.UnitsPendingValidation);
        Assert.Equal(draftRevenue.Total + submittedRevenue.Total + validatedRevenue.Total, result.GrandTotal);

        // Seules les validées sont du réalisé ; les soumises sont du provisoire ; le brouillon
        // n'entre dans aucun des deux.
        Assert.Equal(validatedRevenue.Total, result.ValidatedTotal);
        Assert.Equal(submittedRevenue.Total, result.SubmittedTotal);
        Assert.Equal(4, result.Units.Count);

        var missingRow = result.Units.Single(row => row.HotelUnitCode == missingUnit.Code);
        Assert.False(missingRow.HasEntry);
        Assert.Null(missingRow.Status);
        Assert.Null(missingRow.Total);
        Assert.Null(missingRow.SubmittedAt);
        Assert.Null(missingRow.ValidatedAt);

        var submittedRow = result.Units.Single(row => row.HotelUnitCode == submittedUnit.Code);
        Assert.True(submittedRow.HasEntry);
        Assert.Equal(DailyRevenueStatus.Submitted, submittedRow.Status);
        Assert.NotNull(submittedRow.SubmittedAt);
        Assert.Null(submittedRow.ValidatedAt);

        var validatedRow = result.Units.Single(row => row.HotelUnitCode == validatedUnit.Code);
        Assert.Equal(DailyRevenueStatus.Validated, validatedRow.Status);
        Assert.NotNull(validatedRow.ValidatedAt);
    }

    [Fact]
    public void A_rejected_entry_stays_in_the_entered_volume_but_is_neither_realised_nor_provisional()
    {
        var calculator = new UnitDashboardCalculator();

        var rejectedUnit = new HotelUnit("EL-MANAR", "Hotel El Manar", HotelUnitType.Hotel, 1);
        var validatedUnit = new HotelUnit("EL-MARSA", "Hotel El Marsa", HotelUnitType.Hotel, 2);

        var rejected = new DailyRevenue(BusinessDate, rejectedUnit.Code, 500m, 0m, 0m, 0m);
        rejected.Submit("controller", DateTimeOffset.UtcNow);
        rejected.Reject("Montant hébergement à revoir.", "director", DateTimeOffset.UtcNow);

        var validated = new DailyRevenue(BusinessDate, validatedUnit.Code, 300m, 0m, 0m, 0m);
        validated.Submit("controller", DateTimeOffset.UtcNow);
        validated.Validate("director", DateTimeOffset.UtcNow);

        var result = calculator.Build(BusinessDate, [rejectedUnit, validatedUnit], [rejected, validated]);

        Assert.Equal(rejected.Total + validated.Total, result.GrandTotal);
        Assert.Equal(validated.Total, result.ValidatedTotal);
        Assert.Equal(0m, result.SubmittedTotal);
    }

    [Fact]
    public void Build_reports_all_units_missing_when_no_entries_exist()
    {
        var calculator = new UnitDashboardCalculator();

        var unitA = new HotelUnit("EL-MANAR", "Hotel El Manar", HotelUnitType.Hotel, 1);
        var unitB = new HotelUnit("EL-MARSA", "Hotel El Marsa", HotelUnitType.Hotel, 2);

        var result = calculator.Build(BusinessDate, [unitA, unitB], []);

        Assert.Equal(2, result.TotalUnits);
        Assert.Equal(0, result.UnitsWithEntry);
        Assert.Equal(2, result.UnitsMissing);
        Assert.Equal(0, result.UnitsPendingValidation);
        Assert.Equal(0m, result.GrandTotal);
        Assert.All(result.Units, row => Assert.False(row.HasEntry));
    }

    /// <summary>
    /// Le tableau de bord ne lit que le total : une unité qui vend des marchandises et des
    /// services y figure exactement comme un hôtel, sans que l'écran ait à connaître les catégories.
    /// </summary>
    [Fact]
    public void Build_totals_entries_whatever_their_categories()
    {
        var calculator = new UnitDashboardCalculator();

        var hotel = new HotelUnit("EL-MANAR", "Hotel El Manar", HotelUnitType.Hotel, 1);
        var shop = new HotelUnit("SHOP", "Boutique", HotelUnitType.Other, 2);

        var hotelRevenue = new DailyRevenue(BusinessDate, hotel.Code, 100m, 20m, 10m, 5m);

        var shopRevenue = new DailyRevenue(
            BusinessDate,
            shop.Code,
            [
                new DailyRevenueLine(RevenueCategoryCodes.Merchandise, 200m),
                new DailyRevenueLine(RevenueCategoryCodes.Services, 50m)
            ]);

        var result = calculator.Build(BusinessDate, [hotel, shop], [hotelRevenue, shopRevenue]);

        Assert.Equal(2, result.UnitsWithEntry);
        Assert.Equal(385m, result.GrandTotal);
        Assert.Equal(250m, result.Units.Single(row => row.HotelUnitCode == shop.Code).Total);
    }

    [Fact]
    public void Build_orders_rows_by_display_order_then_name()
    {
        var calculator = new UnitDashboardCalculator();

        var second = new HotelUnit("EL-MARSA", "Hotel El Marsa", HotelUnitType.Hotel, 2);
        var first = new HotelUnit("EL-MANAR", "Hotel El Manar", HotelUnitType.Hotel, 1);

        var result = calculator.Build(BusinessDate, [second, first], []);

        Assert.Equal(["EL-MANAR", "EL-MARSA"], result.Units.Select(row => row.HotelUnitCode));
    }
}
