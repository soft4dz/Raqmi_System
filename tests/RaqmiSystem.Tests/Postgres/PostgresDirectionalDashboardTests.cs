using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Pilotage;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Le tableau de bord directionnel lu sur PostgreSQL : ses requetes ne comparent que des
/// DateOnly (recettes, clotures, faits KPI), mais elles passent par Npgsql et non par SQLite —
/// ce test prouve qu'elles se traduisent et rendent les memes chiffres que la suite SQLite.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresDirectionalDashboardTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task Le_tableau_directionnel_se_lit_sur_PostgreSQL_dans_le_perimetre_du_compte()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var unitCode = $"D{suffix}";
        var otherCode = $"E{suffix}";
        var date = new DateOnly(2026, 5, 13);
        var utcNow = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Hotel directionnel PG", HotelUnitType.Hotel));
            dbContext.HotelUnits.Add(new HotelUnit(otherCode, "Hotel hors perimetre", HotelUnitType.Hotel));

            var validated = new DailyRevenue(date, unitCode, 800m, 200m, 0m, 0m);
            validated.Submit("tests", utcNow.AddDays(-2));
            validated.Validate("tests", utcNow.AddDays(-1));
            dbContext.Set<DailyRevenue>().Add(validated);

            var weekBefore = new DailyRevenue(date.AddDays(-7), unitCode, 400m, 100m, 0m, 0m);
            weekBefore.Submit("tests", utcNow.AddDays(-9));
            weekBefore.Validate("tests", utcNow.AddDays(-8));
            dbContext.Set<DailyRevenue>().Add(weekBefore);

            var other = new DailyRevenue(date, otherCode, 99999m, 0m, 0m, 0m);
            other.Submit("tests", utcNow.AddDays(-2));
            other.Validate("tests", utcNow.AddDays(-1));
            dbContext.Set<DailyRevenue>().Add(other);

            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();

        // Le service de recettes ne sert qu'au detail d'unite, que ce test n'appelle pas.
        var service = new DirectionalDashboardService(reader, new KpiFactLoader(reader), dailyRevenueService: null!);

        foreach (var period in new[] { DirectionalPeriod.Day, DirectionalPeriod.MonthToDate, DirectionalPeriod.YearToDate })
        {
            var result = await service.GetDashboardAsync(date, period, null, UnitScope.Restricted([unitCode]), CancellationToken.None);

            Assert.True(result.Succeeded);
            var dashboard = result.Value!;
            var unit = Assert.Single(dashboard.Units);
            Assert.Equal(unitCode, unit.HotelUnitCode);
            Assert.Equal(DirectionalEntryState.Validated, unit.EntryState);
            Assert.Equal(period == DirectionalPeriod.Day ? 1000m : 1500m, dashboard.Tiles.Single(tile => tile.Code == DirectionalTileCodes.Revenue).Value);
            Assert.Equal(30, dashboard.GroupSeries.Count);
        }

        var day = (await service.GetDashboardAsync(date, DirectionalPeriod.Day, unitCode, UnitScope.Restricted([unitCode]), CancellationToken.None)).Value!;
        var tile = day.Tiles.Single(item => item.Code == DirectionalTileCodes.Revenue);
        Assert.Equal(500m, tile.ComparisonValue);
        Assert.Equal(100m, tile.ComparisonVariancePercent);
    }
}
