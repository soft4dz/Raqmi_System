using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Budgeting;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les routes du cockpit du PDG (<c>pilotage/group-dashboard/v2/cockpit</c> et sa note du comite)
/// de bout en bout, sur SQLite : permission dashboard.read, PERIMETRE D'UNITES (ni les unites ni
/// les totaux des autres, ni par la reponse, ni par le filtre, ni par la note), chiffres de
/// tresorerie, de comptabilite et de creances retenus sans le droit, parametres refuses en 400,
/// note PDF d'une seule page.
/// </summary>
public sealed class GroupCockpitEndpointTests : IClassFixture<RaqmiApiFactory>, IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-42!";
    private const string UnitA = "CKPA";
    private const string UnitB = "CKPB";
    private const string DashboardRead = "dashboard.read";
    private const string Query = "period=month&date=2026-02-10";

    private static readonly DateOnly February = new(2026, 2, 1);

    private readonly RaqmiApiFactory _factory;

    public GroupCockpitEndpointTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        if (await dbContext.HotelUnits.AnyAsync(unit => unit.Code == UnitA))
        {
            return;
        }

        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitA, "Hôtel cockpit A", Domain.Organization.HotelUnitType.Hotel));
        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitB, "Hôtel cockpit B", Domain.Organization.HotelUnitType.Hotel));
        await dbContext.SaveChangesAsync();

        var utcNow = DateTimeOffset.UtcNow;

        foreach (var (unit, amount) in new[] { (UnitA, 1000m), (UnitB, 88888m) })
        {
            var revenue = new DailyRevenue(February.AddDays(2), unit, amount, 0m, 0m, 0m);
            revenue.Submit("tests", utcNow.AddDays(-5));
            revenue.Validate("tests", utcNow.AddDays(-4));
            dbContext.Set<DailyRevenue>().Add(revenue);

            var plan = new BudgetPlan(2026, unit, "Budget cockpit " + unit);
            plan.SetLine(2, "ACCOMMODATION", 2800m);
            plan.Approve("tests", utcNow.AddDays(-30));
            dbContext.Set<BudgetPlan>().Add(plan);
        }

        dbContext.Set<BudgetPlan>().Add(new BudgetPlan(2027, UnitB, "Brouillon secret"));

        dbContext.Set<Domain.Billing.Customer>().Add(new Domain.Billing.Customer("CKP-CLI", "Client cockpit", Domain.Billing.CustomerType.Company));
        dbContext.Set<RoomType>().Add(new RoomType(UnitA, "STD", "Standard", 2));
        var room = new Room(UnitA, "101", "STD");
        dbContext.Set<Room>().Add(room);
        var reservation = TestReservations.Create(UnitA, room.Id, "CKP-CLI", February.AddDays(2), February.AddDays(4), 2, 500m, "STD-PLAN", "STD");
        reservation.SetCommercialContext("LEISURE", "BOOKING", null, null, null, null);
        dbContext.Set<Reservation>().Add(reservation);

        dbContext.Set<BankAccount>().Add(new BankAccount("CKP-BQ", "Banque cockpit", "Banque", "000111222"));
        dbContext.Set<PaymentOrder>().Add(new PaymentOrder(February, "Fournisseur cockpit", 3_000_000m, February.AddDays(30), "CKP-BQ"));

        await dbContext.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_global_account_reads_every_block_of_the_cockpit()
    {
        using var client = await CreateClientAsync("ckp.global", units: [], DashboardRead, "treasury.read", "receivables.read", "finance.accounting.read", "budget.read", "approvals.read");

        var cockpit = await GetCockpitAsync(client, Query);

        Assert.Equal(CockpitPeriodKind.Month, cockpit.Period);
        Assert.Equal(February, cockpit.From);
        Assert.Equal(new DateOnly(2026, 2, 28), cockpit.To);
        Assert.False(cockpit.InProgress);
        Assert.True(cockpit.IsGroupWide);
        Assert.Equal(4, cockpit.Headlines.Count);
        Assert.Contains(cockpit.Heatmap, row => row.HotelUnitCode == UnitA);
        Assert.Contains(cockpit.Heatmap, row => row.HotelUnitCode == UnitB);

        var revenue = Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.Revenue);
        Assert.True(revenue.Value >= 89888m);
        Assert.True(revenue.Target >= 5600m);
        Assert.Equal(revenue.Value, cockpit.Landing.Landing);

        Assert.Contains(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.PaymentOrders && decision.Amount >= 3_000_000m);
        Assert.Contains(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.BudgetPlans && decision.Label.Contains(UnitB, StringComparison.Ordinal));

        var channel = Assert.Single(cockpit.Mix.Channels, row => row.Code == "BOOKING");
        Assert.True(channel.IsOta);
        Assert.Equal(2, channel.RoomNights);
    }

    [Fact]
    public async Task A_restricted_account_only_sees_its_unit_and_never_group_only_figures()
    {
        using var client = await CreateClientAsync("ckp.restricted", units: [UnitA], DashboardRead, "treasury.read", "receivables.read", "finance.accounting.read", "budget.read");

        var cockpit = await GetCockpitAsync(client, Query);

        Assert.False(cockpit.IsGroupWide);
        Assert.Equal(UnitA, Assert.Single(cockpit.Heatmap).HotelUnitCode);
        Assert.Equal(1000m, Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.Revenue).Value);
        Assert.Null(Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.CashDays).Value);
        Assert.Null(Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.GopPar).Value);
        Assert.DoesNotContain(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.PaymentOrders);
        Assert.DoesNotContain(cockpit.Decisions, decision => decision.Label.Contains(UnitB, StringComparison.Ordinal));
        Assert.All(cockpit.Highlights, highlight => Assert.DoesNotContain(UnitB, highlight.Text, StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit?{Query}&hotelUnitCode={UnitB}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit/note?{Query}&hotelUnitCode={UnitB}")).StatusCode);

        var own = await GetCockpitAsync(client, $"{Query}&hotelUnitCode={UnitA.ToLowerInvariant()}");
        Assert.Equal(UnitA, own.HotelUnitCode);
    }

    [Fact]
    public async Task Without_source_rights_the_cockpit_withholds_gop_cash_dso_and_the_matching_decisions()
    {
        using var client = await CreateClientAsync("ckp.blind", units: [], DashboardRead);

        var cockpit = await GetCockpitAsync(client, Query);

        var cash = Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.CashDays);
        Assert.True(cash.Withheld);
        Assert.Null(cash.Value);
        Assert.True(Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.GopPar).Withheld);
        Assert.All(cockpit.Heatmap, row => Assert.Null(row.Cash.Value));
        Assert.DoesNotContain(cockpit.Decisions, decision => decision.Kind is CockpitDecisionKinds.PaymentOrders or CockpitDecisionKinds.BudgetPlans or CockpitDecisionKinds.Approvals);
        Assert.DoesNotContain(cockpit.Highlights, highlight => highlight.Source == GroupFigureSource.Receivables);

        // L'exploitation reste lisible sous dashboard.read.
        Assert.NotNull(Assert.Single(cockpit.Headlines, headline => headline.Code == CockpitHeadlineCodes.Revenue).Value);
    }

    [Theory]
    [InlineData("period=week")]
    [InlineData("period=month&date=2026-13-01")]
    [InlineData("period=month&date=demain")]
    public async Task Bad_queries_are_refused(string query)
    {
        using var client = await CreateClientAsync("ckp.bad." + Guid.NewGuid().ToString("N")[..7], units: [], DashboardRead);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/pilotage/group-dashboard/v2/cockpit?" + query)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/pilotage/group-dashboard/v2/cockpit/note?" + query)).StatusCode);
    }

    [Fact]
    public async Task The_period_defaults_to_the_month_and_an_unknown_unit_is_not_found()
    {
        using var client = await CreateClientAsync("ckp.defaults", units: [], DashboardRead);

        var cockpit = await GetCockpitAsync(client, string.Empty);
        Assert.Equal(CockpitPeriodKind.Month, cockpit.Period);
        Assert.Equal(1, cockpit.From.Day);

        var quarter = await GetCockpitAsync(client, "period=trimestre&date=2026-02-10");
        Assert.Equal(new DateOnly(2026, 1, 1), quarter.From);
        Assert.Equal(new DateOnly(2026, 3, 31), quarter.To);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit?{Query}&hotelUnitCode=NOPE")).StatusCode);
    }

    [Fact]
    public async Task Without_dashboard_read_the_routes_are_forbidden()
    {
        using var client = await CreateClientAsync("ckp.norole", units: [], "revenue.read");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit?{Query}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit/note?{Query}")).StatusCode);
    }

    [Fact]
    public async Task The_committee_note_is_a_single_page_pdf_with_the_cockpit_blocks()
    {
        using var client = await CreateClientAsync("ckp.note", units: [], DashboardRead, "treasury.read", "receivables.read", "finance.accounting.read", "budget.read");

        var response = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit/note?{Query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".pdf", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var document = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.Equal(1, document.NumberOfPages);

        var text = document.GetPage(1).Text;
        Assert.Contains("Note du comité", text, StringComparison.Ordinal);
        // Les ligatures (tt, ti) sont extraites comme un seul glyphe : on cherche des fragments sans elles.
        Assert.Contains("du mois — où", text, StringComparison.Ordinal);
        Assert.Contains("Carte des unités", text, StringComparison.Ordinal);
        Assert.Contains("Faits marquants", text, StringComparison.Ordinal);
        Assert.Contains("Décisions en", text, StringComparison.Ordinal);
        Assert.Contains(UnitA, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_restricted_note_never_names_another_unit()
    {
        using var client = await CreateClientAsync("ckp.note.restricted", units: [UnitA], DashboardRead, "treasury.read", "receivables.read", "budget.read");

        var response = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/cockpit/note?{Query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var document = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.Equal(1, document.NumberOfPages);
        Assert.DoesNotContain(UnitB, document.GetPage(1).Text, StringComparison.Ordinal);
    }

    private static async Task<GroupCockpitResponse> GetCockpitAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync("/api/v1/pilotage/group-dashboard/v2/cockpit" + (query.Length == 0 ? string.Empty : "?" + query));
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        var cockpit = await response.Content.ReadFromJsonAsync<GroupCockpitResponse>(RaqmiApiFactory.JsonOptions);
        Assert.NotNull(cockpit);
        return cockpit!;
    }

    private async Task<HttpClient> CreateClientAsync(string userName, string[] units, params string[] permissions)
    {
        var roleName = userName + ".role";
        await CreateRoleAsync(roleName, permissions);
        var userId = await _factory.CreateUserAsync(userName, userName + "@example.com", userName, Password, roleName);

        if (units.Length > 0)
        {
            await _factory.SetUserUnitsAsync(userId, null, units);
        }

        return await _factory.CreateAuthenticatedClientAsync(userName, Password);
    }

    private async Task CreateRoleAsync(string roleName, params string[] permissionKeys)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        var role = await dbContext.Roles
            .Include(currentRole => currentRole.Permissions)
            .SingleOrDefaultAsync(currentRole => currentRole.Name == roleName);

        if (role is null)
        {
            role = new Role(roleName, roleName, "Cockpit integration test role.");
            dbContext.Roles.Add(role);
        }

        foreach (var permissionKey in permissionKeys)
        {
            var permission = await dbContext.Permissions
                .SingleOrDefaultAsync(currentPermission => currentPermission.Key == permissionKey);

            if (permission is null)
            {
                permission = new Permission(permissionKey, permissionKey, "reporting", "Cockpit test permission.");
                dbContext.Permissions.Add(permission);
            }

            role.GrantPermission(permission, DateTimeOffset.UtcNow);
        }

        await dbContext.SaveChangesAsync();
    }
}
