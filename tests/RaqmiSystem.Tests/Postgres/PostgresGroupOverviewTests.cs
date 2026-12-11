using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Pilotage;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Le tableau du PDG lu sur PostgreSQL : il charge les faits COMPLETS du moteur KPI (paie, stocks,
/// ecritures, satisfaction...), les recettes soumises (dont l'horodatage SubmittedAt est relu), les
/// clotures et le seuil DSO de la bibliotheque. Ce test prouve que ces requetes se traduisent par
/// Npgsql et rendent, dans le perimetre du compte, les memes chiffres que la suite SQLite ; et que
/// l'ancienne route group-dashboard, filtree au perimetre, s'y lit aussi.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresGroupOverviewTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task Le_tableau_du_PDG_se_lit_sur_PostgreSQL_dans_le_perimetre_du_compte()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var unitCode = $"P{suffix}";
        var otherCode = $"Q{suffix}";
        var from = new DateOnly(2026, 2, 1);
        var to = new DateOnly(2026, 2, 28);
        var utcNow = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Hotel PDG PG", HotelUnitType.Hotel));
            dbContext.HotelUnits.Add(new HotelUnit(otherCode, "Hotel hors perimetre", HotelUnitType.Hotel));

            var validated = new DailyRevenue(from.AddDays(3), unitCode, 800m, 200m, 0m, 0m);
            validated.Submit("tests", utcNow.AddDays(-5));
            validated.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(validated);

            var submitted = new DailyRevenue(from.AddDays(4), unitCode, 300m, 0m, 0m, 0m);
            submitted.Submit("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(submitted);

            var receipt = new CashReceipt(from.AddDays(3), unitCode, PaymentMethod.Cash, 450m);
            receipt.Confirm("tests", utcNow.AddDays(-4));
            dbContext.Set<CashReceipt>().Add(receipt);

            var other = new DailyRevenue(from.AddDays(3), otherCode, 99999m, 0m, 0m, 0m);
            other.Submit("tests", utcNow.AddDays(-5));
            other.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(other);

            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();
        var service = new GroupOverviewService(reader, new KpiFactLoader(reader));
        var scope = UnitScope.Restricted([unitCode]);

        var result = await service.GetOverviewAsync(from, to, null, scope, CancellationToken.None);

        Assert.True(result.Succeeded);
        var overview = result.Value!;
        Assert.False(overview.IsGroupWide);
        Assert.Equal(unitCode, Assert.Single(overview.Units).HotelUnitCode);

        var activity = Assert.Single(overview.Sections, section => section.Code == GroupSectionCodes.Activity);
        Assert.Equal(1000m, Assert.Single(activity.Indicators, indicator => indicator.Code == KpiCodes.RevenueTotal).Value);
        Assert.Equal(300m, Assert.Single(activity.Indicators, indicator => indicator.Code == GroupOverviewCalculator.SubmittedRevenueCode).Value);

        var cash = Assert.Single(overview.Sections, section => section.Code == GroupSectionCodes.Cash);
        Assert.Equal(450m, Assert.Single(cash.Indicators, indicator => indicator.Code == KpiCodes.CashIn).Value);

        Assert.Contains(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.PendingValidation && alert.HotelUnitCode == unitCode);
        Assert.Equal(12, overview.Charts.Months.Count);
        Assert.Equal(1000m, overview.Charts.Months.Single(month => month.Month == 2).ValidatedRevenue);

        var filtered = await service.GetOverviewAsync(from, to, unitCode.ToLowerInvariant(), scope, CancellationToken.None);
        Assert.Equal(unitCode, filtered.Value!.HotelUnitCode);

        var outside = await service.GetOverviewAsync(from, to, otherCode, scope, CancellationToken.None);
        Assert.False(outside.Succeeded);

        var legacy = await new GroupDashboardService(reader).GetGroupDashboardAsync(from, to, scope, CancellationToken.None);
        Assert.True(legacy.Succeeded);
        Assert.Equal(unitCode, Assert.Single(legacy.Value!.Units).HotelUnitCode);
        Assert.Equal(1000m, legacy.Value.Kpis.ValidatedRevenue);
    }
}
