using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Pos;
using RaqmiSystem.Domain.TechnicalMaintenance;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests.Postgres;

[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class OperationsV1PostgresTests(PostgresDatabaseFixture fixture)
{
    /// <summary>
    /// L'index unique filtre sur les etats VIVANTS d'un ticket. Un ticket servi mais non regle
    /// tient toujours la table : c'est ce que ce test fixe, en plus de l'unicite elle-meme -
    /// liberer la table au service rendrait la table reouvrable avant d'avoir ete payee.
    /// </summary>
    [PostgresFact]
    public async Task Database_refuses_two_live_orders_for_one_table_but_allows_reuse_after_settlement()
    {
        await using var db = fixture.CreateDbContext();
        var today = BusinessClock.Today();
        var unit = new HotelUnit("POS" + Guid.NewGuid().ToString("N")[..8], "POS test", HotelUnitType.Hotel);
        var outlet = new PosOutlet(unit.Code, "Restaurant", null);
        var product = new PosProduct(outlet.Id, "Café", 100m, PosStation.Bar, 19m, null);
        var first = new PosOrder(outlet.Id, "T-1", 1, today, DateTimeOffset.UtcNow);
        db.AddRange(unit, outlet, product, first);
        await db.SaveChangesAsync();

        await using var other = fixture.CreateDbContext();
        other.Add(new PosOrder(outlet.Id, "T-2", 1, today, DateTimeOffset.UtcNow));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.True(error.IsUniqueViolation());
        other.ChangeTracker.Clear();

        // Servi n'est pas clos : la table est toujours prise.
        var line = first.AddLine(product, 1, null);
        first.SendPendingLines();
        first.AdvanceLine(line.Id, PosLineStatus.InPreparation);
        first.AdvanceLine(line.Id, PosLineStatus.Ready);
        first.MarkServed(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();

        other.Add(new PosOrder(outlet.Id, "T-3", 1, today, DateTimeOffset.UtcNow));
        var stillTaken = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.True(stillTaken.IsUniqueViolation());
        other.ChangeTracker.Clear();

        // Regle : la table se libere.
        first.RegisterPayment(PosPaymentKind.RoomTransfer, first.Total, null, DateTimeOffset.UtcNow, "caissier");
        await db.SaveChangesAsync();

        other.Add(new PosOrder(outlet.Id, "T-4", 1, today, DateTimeOffset.UtcNow));
        await other.SaveChangesAsync();
        Assert.Equal(2, await other.Set<PosOrder>().CountAsync(x => x.OutletId == outlet.Id));
    }

    /// <summary>
    /// Une seule session de caisse ouverte par point de vente, garantie par un index unique
    /// filtre : deux sessions ouvertes en parallele repartiraient les encaissements au hasard des
    /// requetes et aucun des deux Z ne voudrait plus rien dire.
    /// </summary>
    [PostgresFact]
    public async Task Database_refuses_two_open_cash_sessions_for_one_outlet()
    {
        await using var db = fixture.CreateDbContext();
        var today = BusinessClock.Today();
        var unit = new HotelUnit("CSH" + Guid.NewGuid().ToString("N")[..8], "Caisse test", HotelUnitType.Hotel);
        var outlet = new PosOutlet(unit.Code, "Bar", null);
        var session = new PosCashSession(outlet.Id, today, 5000m, DateTimeOffset.UtcNow, "caissier");
        db.AddRange(unit, outlet, session);
        await db.SaveChangesAsync();

        await using var other = fixture.CreateDbContext();
        other.Add(new PosCashSession(outlet.Id, today, 3000m, DateTimeOffset.UtcNow, "autre"));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.True(error.IsUniqueViolation());
        other.ChangeTracker.Clear();

        session.Close(5000m, null, DateTimeOffset.UtcNow, "caissier");
        await db.SaveChangesAsync();

        other.Add(new PosCashSession(outlet.Id, today, 3000m, DateTimeOffset.UtcNow, "autre"));
        await other.SaveChangesAsync();
    }

    [PostgresFact]
    public async Task Database_refuses_duplicate_open_preventive_work_and_detects_stale_work_order()
    {
        await using var db = fixture.CreateDbContext();
        var unit = new HotelUnit("MNT" + Guid.NewGuid().ToString("N")[..8], "Maintenance test", HotelUnitType.Hotel);
        var equipment = new Equipment(unit.Code, "POMPE", "Pompe", "Hall", 30, new(2026, 10, 1));
        var first = new WorkOrder(equipment, "Révision", MaintenancePriority.Normal, true, new(2026, 10, 1));
        db.AddRange(unit, equipment, first); await db.SaveChangesAsync();
        await using var other = fixture.CreateDbContext();
        other.Add(new WorkOrder(equipment, "Doublon", MaintenancePriority.Normal, true, new(2026, 10, 1)));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.True(error.IsUniqueViolation());
        other.ChangeTracker.Clear();
        var stale = await other.Set<WorkOrder>().SingleAsync(x => x.Id == first.Id);
        first.Assign("Premier technicien"); await db.SaveChangesAsync();
        stale.Assign("Autre technicien");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => other.SaveChangesAsync());
    }
}
