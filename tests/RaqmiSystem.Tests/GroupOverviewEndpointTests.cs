using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les routes du tableau du PDG (module 24.2, <c>pilotage/group-dashboard/v2</c>) de bout en bout,
/// sur SQLite : permission dashboard.read, PERIMETRE D'UNITES (un compte restreint ne voit ni les
/// unites ni les totaux des autres, ni par la liste, ni par le filtre, ni par le detail, ni par
/// l'export, ni par l'ancienne route group-dashboard), chiffres de tresorerie et de creances
/// retenus sans le droit, parametres refuses en 400, fichiers d'export.
/// </summary>
public sealed class GroupOverviewEndpointTests : IClassFixture<RaqmiApiFactory>, IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-42!";
    private const string UnitA = "PDGA";
    private const string UnitB = "PDGB";
    private const string DashboardRead = "dashboard.read";

    private static readonly DateOnly From = new(2026, 2, 1);
    private static readonly DateOnly To = new(2026, 2, 28);

    private readonly RaqmiApiFactory _factory;

    public GroupOverviewEndpointTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    private static string Period => $"from={From:yyyy-MM-dd}&to={To:yyyy-MM-dd}";

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        if (await dbContext.HotelUnits.AnyAsync(unit => unit.Code == UnitA))
        {
            return;
        }

        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitA, "Hôtel PDG A", Domain.Organization.HotelUnitType.Hotel));
        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitB, "Hôtel PDG B", Domain.Organization.HotelUnitType.Hotel));
        await dbContext.SaveChangesAsync();

        var utcNow = DateTimeOffset.UtcNow;

        // A : 1 000 valides le 2 fevrier (800 hebergement), une nuit occupee sur une chambre.
        var validated = new DailyRevenue(From.AddDays(1), UnitA, 800m, 200m, 0m, 0m);
        validated.Submit("tests", utcNow.AddDays(-5));
        validated.Validate("tests", utcNow.AddDays(-4));
        dbContext.Set<DailyRevenue>().Add(validated);

        // A : une recette soumise depuis 4 jours (alerte 48 h, provisoire).
        var submitted = new DailyRevenue(From.AddDays(2), UnitA, 300m, 0m, 0m, 0m);
        submitted.Submit("tests", utcNow.AddDays(-4));
        dbContext.Set<DailyRevenue>().Add(submitted);

        var receipt = new CashReceipt(From.AddDays(1), UnitA, PaymentMethod.Cash, 620m);
        receipt.Confirm("tests", utcNow.AddDays(-4));
        dbContext.Set<CashReceipt>().Add(receipt);

        dbContext.Set<Domain.Billing.Customer>().Add(new Domain.Billing.Customer("PDG-CLI", "Client PDG", Domain.Billing.CustomerType.Company));
        dbContext.Set<RoomType>().Add(new RoomType(UnitA, "STD", "Standard", 2));
        var room = new Room(UnitA, "101", "STD");
        dbContext.Set<Room>().Add(room);
        dbContext.Set<Reservation>().Add(
            TestReservations.Create(UnitA, room.Id, "PDG-CLI", From.AddDays(1), From.AddDays(2), 2, 800m, "STD-PLAN", "STD"));

        // B : des chiffres secrets pour un compte limite a A.
        var secret = new DailyRevenue(From.AddDays(1), UnitB, 77777m, 0m, 0m, 0m);
        secret.Submit("tests", utcNow.AddDays(-5));
        secret.Validate("tests", utcNow.AddDays(-4));
        dbContext.Set<DailyRevenue>().Add(secret);

        var secretReceipt = new CashReceipt(From.AddDays(1), UnitB, PaymentMethod.Cash, 55555m);
        secretReceipt.Confirm("tests", utcNow.AddDays(-4));
        dbContext.Set<CashReceipt>().Add(secretReceipt);

        await dbContext.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_global_account_reads_every_section_unit_month_and_alert()
    {
        using var client = await CreateClientAsync("pdg.global", units: []);

        var overview = await GetOverviewAsync(client, Period);

        Assert.Equal(From, overview.From);
        Assert.Equal(To, overview.To);
        Assert.False(overview.InProgress);
        Assert.True(overview.IsGroupWide);
        Assert.Equal(6, overview.Sections.Count);
        Assert.Equal(12, overview.Charts.Months.Count);
        Assert.Contains(overview.Units, row => row.HotelUnitCode == UnitA);
        Assert.Contains(overview.Units, row => row.HotelUnitCode == UnitB);

        var revenue = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal);
        Assert.Equal(78777m, revenue.Value);

        var rowA = Assert.Single(overview.Units, row => row.HotelUnitCode == UnitA);
        Assert.Equal(1000m, rowA.ValidatedRevenue);
        Assert.Equal(620m, rowA.ConfirmedReceipts);
        Assert.Equal(800m, rowA.Adr);
        Assert.Equal(KpiMath.Percent(1m, 28m), rowA.OccupancyRatePercent);
        Assert.Equal(28, rowA.UnclosedDayCount);

        Assert.Contains(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.PendingValidation && alert.HotelUnitCode == UnitA);
        Assert.Contains(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.UnclosedDays && alert.HotelUnitCode == UnitA);

        Assert.Equal(300m, Indicator(overview, GroupSectionCodes.Activity, Application.Pilotage.GroupOverviewCalculator.SubmittedRevenueCode).Value);
    }

    [Fact]
    public async Task A_restricted_account_only_sees_its_units_and_never_group_only_figures()
    {
        using var client = await CreateClientAsync("pdg.restricted", units: [UnitA]);

        var overview = await GetOverviewAsync(client, Period);

        Assert.False(overview.IsGroupWide);
        var row = Assert.Single(overview.Units);
        Assert.Equal(UnitA, row.HotelUnitCode);
        Assert.Equal(1, overview.UnitCount);
        Assert.All(overview.Alerts, alert => Assert.True(alert.HotelUnitCode is null or UnitA));

        // Ni la recette (77 777) ni l'encaissement (55 555) de B n'entrent dans un total.
        Assert.Equal(1000m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);
        Assert.Equal(620m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CashIn).Value);
        Assert.All(overview.Charts.Months, month => Assert.True((month.ValidatedRevenue ?? 0m) < 77777m));

        var cashOut = Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CashOut);
        Assert.Null(cashOut.Value);
        Assert.Equal(KpiQuality.NotApplicable, cashOut.Quality);
    }

    [Fact]
    public async Task A_restricted_account_cannot_filter_detail_or_export_another_unit()
    {
        using var client = await CreateClientAsync("pdg.intruder", units: [UnitA]);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2?{Period}&hotelUnitCode={UnitB}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/units/{UnitB}?{Period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=pdf&{Period}&hotelUnitCode={UnitB.ToLowerInvariant()}")).StatusCode);

        var own = await GetOverviewAsync(client, $"{Period}&hotelUnitCode={UnitA}");
        Assert.Equal(UnitA, own.HotelUnitCode);

        var detail = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/units/{UnitA}?{Period}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var unit = await detail.Content.ReadFromJsonAsync<GroupOverviewResponse>(RaqmiApiFactory.JsonOptions);
        Assert.Equal(UnitA, unit!.HotelUnitCode);
        Assert.Equal(1000m, Indicator(unit, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);
    }

    [Fact]
    public async Task The_legacy_group_dashboard_route_is_restricted_to_the_scope_too()
    {
        using var client = await CreateClientAsync("pdg.legacy", units: [UnitA]);

        var response = await client.GetAsync($"/api/v1/pilotage/group-dashboard?{Period}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var dashboard = await response.Content.ReadFromJsonAsync<GroupDashboardResponse>(RaqmiApiFactory.JsonOptions);
        var row = Assert.Single(dashboard!.Units);
        Assert.Equal(UnitA, row.HotelUnitCode);
        Assert.Equal(1000m, dashboard.Kpis.ValidatedRevenue);
        Assert.Equal(620m, dashboard.Kpis.ConfirmedReceipts);
    }

    [Fact]
    public async Task Without_treasury_and_receivables_rights_their_figures_are_withheld()
    {
        await CreateRoleAsync("pdg.blind.role", DashboardRead);
        await _factory.CreateUserAsync("pdg.blind", "pdg.blind@example.com", "Pdg Blind", Password, "pdg.blind.role");
        using var client = await _factory.CreateAuthenticatedClientAsync("pdg.blind", Password);

        var overview = await GetOverviewAsync(client, Period);

        var cash = Assert.Single(overview.Sections, section => section.Code == GroupSectionCodes.Cash);
        Assert.True(cash.Withheld);
        Assert.All(cash.Indicators, indicator => Assert.Null(indicator.Value));
        Assert.All(overview.Units, row => Assert.Null(row.ConfirmedReceipts));
        Assert.True(Assert.Single(overview.Sections, section => section.Code == GroupSectionCodes.Workforce).Withheld);
        Assert.DoesNotContain(overview.Alerts, alert => alert.Type is GroupOverviewAlertType.OverdueInvoices or GroupOverviewAlertType.DsoAboveThreshold);

        // L'exploitation, elle, reste lisible sous dashboard.read.
        Assert.NotNull(Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);

        // L'export retient les memes chiffres : la section n'y figure pas.
        var export = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=xlsx&{Period}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var xml = await ReadSheetAsync(export);
        Assert.DoesNotContain("Trésorerie et créances", xml);
        Assert.Contains("Activité et chiffre d&apos;affaires", xml);
    }

    [Theory]
    [InlineData("from=2026-02-01")]
    [InlineData("from=2026-13-01&to=2026-12-31")]
    [InlineData("from=2026-03-01&to=2026-02-01")]
    [InlineData("from=2025-01-01&to=2026-02-28")]
    public async Task Bad_periods_are_refused(string query)
    {
        using var client = await CreateClientAsync("pdg.bad." + Guid.NewGuid().ToString("N")[..7], units: []);

        var response = await client.GetAsync("/api/v1/pilotage/group-dashboard/v2?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_unit_detail_is_not_found_and_an_unknown_export_format_is_refused()
    {
        using var client = await CreateClientAsync("pdg.unknown", units: []);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/units/NOPE?{Period}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=csv&{Period}")).StatusCode);
    }

    [Fact]
    public async Task Without_dashboard_read_the_routes_are_forbidden()
    {
        await CreateRoleAsync("pdg.norole.role", "revenue.read");
        await _factory.CreateUserAsync("pdg.norole", "pdg.norole@example.com", "Pdg No Role", Password, "pdg.norole.role");
        using var client = await _factory.CreateAuthenticatedClientAsync("pdg.norole", Password);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2?{Period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/units/{UnitA}?{Period}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=pdf&{Period}")).StatusCode);
    }

    [Fact]
    public async Task Excel_export_is_an_xlsx_workbook_with_sections_units_alerts_and_months()
    {
        using var client = await CreateClientAsync("pdg.xlsx", units: []);

        var response = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=xlsx&{Period}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".xlsx", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);

        var xml = await ReadSheetAsync(response);
        Assert.Contains("Tableau de bord PDG", xml);
        Assert.Contains("Hébergement", xml);
        Assert.Contains("Trésorerie et créances", xml);
        Assert.Contains("Classement des unités", xml);
        Assert.Contains("Alertes de direction", xml);
        Assert.Contains(UnitA, xml);
    }

    [Fact]
    public async Task Pdf_export_is_a_pdf()
    {
        using var client = await CreateClientAsync("pdg.pdf", units: [UnitA]);

        var response = await client.GetAsync($"/api/v1/pilotage/group-dashboard/v2/export?format=pdf&{Period}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    private static GroupIndicator Indicator(GroupOverviewResponse overview, string section, string code) =>
        Assert.Single(Assert.Single(overview.Sections, item => item.Code == section).Indicators, indicator => indicator.Code == code);

    private static async Task<string> ReadSheetAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);

        using var reader = new StreamReader(sheet!.Open());
        return await reader.ReadToEndAsync();
    }

    private static async Task<GroupOverviewResponse> GetOverviewAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync("/api/v1/pilotage/group-dashboard/v2?" + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        var overview = await response.Content.ReadFromJsonAsync<GroupOverviewResponse>(RaqmiApiFactory.JsonOptions);
        Assert.NotNull(overview);
        return overview!;
    }

    private async Task<HttpClient> CreateClientAsync(string userName, string[] units)
    {
        var roleName = userName + ".role";
        await CreateRoleAsync(roleName, DashboardRead, "treasury.read", "receivables.read");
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
            role = new Role(roleName, roleName, "PDG dashboard integration test role.");
            dbContext.Roles.Add(role);
        }

        foreach (var permissionKey in permissionKeys)
        {
            var permission = await dbContext.Permissions
                .SingleOrDefaultAsync(currentPermission => currentPermission.Key == permissionKey);

            if (permission is null)
            {
                permission = new Permission(permissionKey, permissionKey, "reporting", "PDG dashboard test permission.");
                dbContext.Permissions.Add(permission);
            }

            role.GrantPermission(permission, DateTimeOffset.UtcNow);
        }

        await dbContext.SaveChangesAsync();
    }
}
