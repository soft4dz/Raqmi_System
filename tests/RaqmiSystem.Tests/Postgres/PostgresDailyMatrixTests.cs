using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Pilotage;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// La matrice jour x unite lue sur PostgreSQL : ses deux lectures (recettes validees, encaissements
/// confirmes, projetees puis additionnees en memoire) se traduisent par Npgsql, ne comptent ni le
/// brouillon ni la recette soumise, et restent dans le perimetre du compte.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresDailyMatrixTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task La_matrice_jour_unite_se_lit_sur_PostgreSQL_dans_le_perimetre_du_compte()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var unitCode = $"M{suffix}";
        var otherCode = $"N{suffix}";
        var from = new DateOnly(2026, 3, 1);
        var to = new DateOnly(2026, 3, 5);
        var utcNow = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Hotel matrice PG", HotelUnitType.Hotel));
            dbContext.HotelUnits.Add(new HotelUnit(otherCode, "Hotel hors perimetre", HotelUnitType.Hotel));

            var validated = new DailyRevenue(from.AddDays(1), unitCode, 800m, 200m, 0m, 0m);
            validated.Submit("tests", utcNow.AddDays(-5));
            validated.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(validated);

            var submitted = new DailyRevenue(from.AddDays(2), unitCode, 300m, 0m, 0m, 0m);
            submitted.Submit("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(submitted);

            var receipt = new CashReceipt(from.AddDays(1), unitCode, PaymentMethod.Cash, 450m);
            receipt.Confirm("tests", utcNow.AddDays(-4));
            dbContext.Set<CashReceipt>().Add(receipt);
            var second = new CashReceipt(from.AddDays(1), unitCode, PaymentMethod.Cash, 50m);
            second.Confirm("tests", utcNow.AddDays(-4));
            dbContext.Set<CashReceipt>().Add(second);
            dbContext.Set<CashReceipt>().Add(new CashReceipt(from.AddDays(1), unitCode, PaymentMethod.Cash, 9999m));

            var other = new DailyRevenue(from.AddDays(1), otherCode, 99999m, 0m, 0m, 0m);
            other.Submit("tests", utcNow.AddDays(-5));
            other.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(other);

            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();
        var result = await new DailyMatrixService(reader).GetMatrixAsync(from, to, null, UnitScope.Restricted([unitCode]), CancellationToken.None);

        Assert.True(result.Succeeded);
        var matrix = result.Value!;
        Assert.Equal(unitCode, Assert.Single(matrix.Units).Code);
        Assert.Equal(5, matrix.Rows.Count);

        var day = matrix.Rows.Single(row => row.Date == from.AddDays(1));
        Assert.Equal(1000m, day.Cells[0].Revenue);
        Assert.Equal(500m, day.Cells[0].Receipts);
        Assert.Null(matrix.Rows.Single(row => row.Date == from.AddDays(2)).Cells[0].Revenue);
        Assert.Equal(1000m, matrix.Totals.RevenueTotal);
        Assert.Equal(500m, matrix.Totals.ReceiptsTotal);

        var outside = await new DailyMatrixService(reader).GetMatrixAsync(from, to, otherCode, UnitScope.Restricted([unitCode]), CancellationToken.None);
        Assert.False(outside.Succeeded);
    }
}
