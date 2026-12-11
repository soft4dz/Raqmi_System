using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Budgeting;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Pilotage;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Le cockpit du PDG lu sur PostgreSQL : lignes de budget figees (jointure plate), budgets en
/// brouillon, reservations des deux periodes (chevauchement de dates, tarifs figes, segment et
/// canal), recettes du rythme, position de tresorerie (comptes 5 et 6 par prefixe, ecritures
/// comptabilisees), ordres de paiement en brouillon, demandes de validation et seuils de la
/// bibliotheque KPI. Ce test prouve que ces requetes se traduisent par Npgsql (aucun horodatage
/// n'y est compare) et rendent, dans le perimetre du compte, les chiffres attendus.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresGroupCockpitTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task Le_cockpit_du_PDG_se_lit_sur_PostgreSQL_dans_le_perimetre_du_compte()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var unitCode = $"K{suffix}";
        var otherCode = $"L{suffix}";
        var journalCode = $"J{suffix}";
        // Prefixes fixes : un tirage en 58 (virements internes) ou 68 (dotations) serait exclu du calcul.
        var bankAccount = $"512{Random.Shared.Next(100, 1_000)}";
        var chargeAccount = $"606{Random.Shared.Next(100, 1_000)}";
        var february = new DateOnly(2026, 2, 1);
        var utcNow = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Hotel cockpit PG", HotelUnitType.Hotel));
            dbContext.HotelUnits.Add(new HotelUnit(otherCode, "Hotel hors perimetre", HotelUnitType.Hotel));

            var validated = new DailyRevenue(february.AddDays(3), unitCode, 1200m, 200m, 0m, 0m);
            validated.Submit("tests", utcNow.AddDays(-5));
            validated.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(validated);

            var other = new DailyRevenue(february.AddDays(3), otherCode, 99999m, 0m, 0m, 0m);
            other.Submit("tests", utcNow.AddDays(-5));
            other.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(other);

            var plan = new BudgetPlan(2026, unitCode, "Budget cockpit PG");
            plan.SetLine(2, "ACCOMMODATION", 2800m);
            plan.SetLine(2, "FOOD", 1400m);
            plan.Approve("tests", utcNow.AddDays(-30));
            dbContext.Set<BudgetPlan>().Add(plan);
            dbContext.Set<BudgetPlan>().Add(new BudgetPlan(2027, unitCode, "Brouillon cockpit PG"));

            var customer = $"C{suffix}";
            dbContext.Set<Customer>().Add(new Customer(customer, "Client cockpit PG", CustomerType.Company));
            dbContext.Set<RoomType>().Add(new RoomType(unitCode, "STD", "Standard", 2));
            var room = new Room(unitCode, "101", "STD");
            dbContext.Set<Room>().Add(room);
            var reservation = TestReservations.Create(unitCode, room.Id, customer, february.AddDays(3), february.AddDays(5), 2, 600m, "STD-PLAN", "STD");
            reservation.SetCommercialContext("CORPORATE", "OTA", null, null, null, null);
            dbContext.Set<Reservation>().Add(reservation);

            dbContext.AccountingJournals.Add(new AccountingJournal(journalCode, "Journal cockpit PG"));
            dbContext.ChartAccounts.Add(new ChartAccount(bankAccount, "Banque cockpit PG", AccountKind.Asset));
            dbContext.ChartAccounts.Add(new ChartAccount(chargeAccount, "Charge cockpit PG", AccountKind.Expense));

            var entry = new JournalEntry(february.AddDays(2), journalCode, "Charge reglee par banque");
            entry.ReplaceLines(
            [
                new JournalEntryLine(chargeAccount, "Charge", 900m, 0m),
                new JournalEntryLine(bankAccount, "Banque", 0m, 900m)
            ]);
            entry.Post("tests", utcNow.AddDays(-3));
            dbContext.JournalEntries.Add(entry);

            var bank = $"B{suffix}";
            dbContext.Set<BankAccount>().Add(new BankAccount(bank, "Banque PG", "Banque", "0001"));
            dbContext.Set<PaymentOrder>().Add(new PaymentOrder(february, "Fournisseur PG", 7_777_777m, february.AddDays(10), bank));

            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();
        var service = new GroupCockpitService(reader, new KpiFactLoader(reader), GroupCockpitOptions.Default);

        var restricted = await service.GetCockpitAsync(CockpitPeriodKind.Month, february.AddDays(9), null, UnitScope.Restricted([unitCode]), CancellationToken.None);

        Assert.True(restricted.Succeeded);
        var cockpit = restricted.Value!;
        Assert.False(cockpit.IsGroupWide);
        Assert.Equal(unitCode, Assert.Single(cockpit.Heatmap).HotelUnitCode);

        var revenue = Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.Revenue);
        Assert.Equal(1400m, revenue.Value);
        Assert.Equal(4200m, revenue.Target);
        Assert.Equal(1400m, cockpit.Landing.Landing);

        var channel = Assert.Single(cockpit.Mix.Channels);
        Assert.Equal("OTA", channel.Code);
        Assert.Equal(2, channel.RoomNights);
        Assert.Equal(1200m, channel.RoomRevenue);
        Assert.True(channel.IsOta);

        Assert.Contains(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.BudgetPlans && decision.HotelUnitCode == unitCode);
        Assert.DoesNotContain(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.PaymentOrders);

        // Compte global : la position de tresorerie et les ordres de paiement se lisent aussi.
        var global = await service.GetCockpitAsync(CockpitPeriodKind.Quarter, february.AddDays(9), null, UnitScope.Global, CancellationToken.None);

        Assert.True(global.Succeeded);
        Assert.True(global.Value!.IsGroupWide);
        Assert.Contains(global.Value.Decisions, decision => decision.Kind == CockpitDecisionKinds.PaymentOrders && decision.Amount >= 7_777_777m);
        Assert.NotNull(Assert.Single(global.Value.Headlines, headline => headline.Code == CockpitHeadlineCodes.CashDays).Value);

        var outside = await service.GetCockpitAsync(CockpitPeriodKind.Month, february, otherCode, UnitScope.Restricted([unitCode]), CancellationToken.None);
        Assert.False(outside.Succeeded);
    }
}
