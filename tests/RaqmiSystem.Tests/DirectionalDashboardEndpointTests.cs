using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Revenue;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les routes du tableau directionnel (module 24) de bout en bout, sur SQLite : permission
/// dashboard.read, PERIMETRE D'UNITES (un compte restreint ne voit jamais les unites des autres,
/// ni par la liste, ni par le filtre, ni par le detail, ni par l'export, ni par la route historique
/// revenue/daily/dashboard), parametres refuses en 400, fichiers d'export.
/// </summary>
public sealed class DirectionalDashboardEndpointTests : IClassFixture<RaqmiApiFactory>, IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-42!";
    private const string UnitA = "DIRA";
    private const string UnitB = "DIRB";
    private const string DashboardRead = "dashboard.read";

    private static readonly DateOnly Date = new(2026, 5, 13);

    private readonly RaqmiApiFactory _factory;

    public DirectionalDashboardEndpointTests(RaqmiApiFactory factory)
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

        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitA, "Hôtel directionnel A", Domain.Organization.HotelUnitType.Hotel));
        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitB, "Hôtel directionnel B", Domain.Organization.HotelUnitType.Hotel));
        await dbContext.SaveChangesAsync();

        var utcNow = DateTimeOffset.UtcNow;

        // A : recette validee a la date et a J-7, une chambre occupee sur deux.
        var validated = new DailyRevenue(Date, UnitA, 800m, 200m, 0m, 0m);
        validated.Submit("tests", utcNow.AddDays(-2));
        validated.Validate("tests", utcNow.AddDays(-1));
        dbContext.Set<DailyRevenue>().Add(validated);

        var weekBefore = new DailyRevenue(Date.AddDays(-7), UnitA, 400m, 100m, 0m, 0m);
        weekBefore.Submit("tests", utcNow.AddDays(-9));
        weekBefore.Validate("tests", utcNow.AddDays(-8));
        dbContext.Set<DailyRevenue>().Add(weekBefore);

        dbContext.Set<Domain.Billing.Customer>().Add(new Domain.Billing.Customer("DIR-CLI", "Client directionnel", Domain.Billing.CustomerType.Company));
        dbContext.Set<RoomType>().Add(new RoomType(UnitA, "STD", "Standard", 2));
        var room = new Room(UnitA, "101", "STD");
        dbContext.Set<Room>().Add(room);
        dbContext.Set<Room>().Add(new Room(UnitA, "102", "STD"));
        dbContext.Set<Reservation>().Add(
            TestReservations.Create(UnitA, room.Id, "DIR-CLI", Date, Date.AddDays(1), 2, 100m, "STD-PLAN", "STD"));

        // B : une recette secrete pour un compte limite a A.
        var secret = new DailyRevenue(Date, UnitB, 77777m, 0m, 0m, 0m);
        secret.Submit("tests", utcNow.AddDays(-2));
        secret.Validate("tests", utcNow.AddDays(-1));
        dbContext.Set<DailyRevenue>().Add(secret);

        await dbContext.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_global_account_reads_tiles_rows_alerts_and_series_of_every_unit()
    {
        using var client = await CreateClientAsync("dir.global", units: []);

        var dashboard = await GetDashboardAsync(client, $"date={Date:yyyy-MM-dd}");

        Assert.Equal(Date, dashboard.BusinessDate);
        Assert.Equal(DirectionalPeriod.Day, dashboard.Period);
        Assert.Equal("J-7", dashboard.ComparisonLabel);
        Assert.Equal(6, dashboard.Tiles.Count);
        Assert.Contains(dashboard.Units, row => row.HotelUnitCode == UnitA);
        Assert.Contains(dashboard.Units, row => row.HotelUnitCode == UnitB);
        Assert.Equal(30, dashboard.GroupSeries.Count);

        var rowA = Assert.Single(dashboard.Units, row => row.HotelUnitCode == UnitA);
        Assert.Equal(DirectionalEntryState.Validated, rowA.EntryState);
        Assert.Equal(1000m, rowA.ValidatedRevenue);
        Assert.Equal(500m, rowA.ComparisonValidatedRevenue);
        Assert.Equal(100m, rowA.ComparisonVariancePercent);
        Assert.Equal(50m, rowA.OccupancyRatePercent);
        Assert.Equal(800m, rowA.Adr);
        Assert.Equal(400m, rowA.RevPar);
        Assert.Equal(30, rowA.Sparkline.Count);
    }

    [Fact]
    public async Task A_restricted_account_only_sees_its_own_units_and_totals()
    {
        using var client = await CreateClientAsync("dir.restricted", units: [UnitA]);

        var dashboard = await GetDashboardAsync(client, $"date={Date:yyyy-MM-dd}");

        var row = Assert.Single(dashboard.Units);
        Assert.Equal(UnitA, row.HotelUnitCode);
        Assert.Equal(1, dashboard.UnitCount);
        Assert.DoesNotContain(dashboard.Alerts, alert => alert.HotelUnitCode != UnitA);

        // La recette de B (77 777) n'entre dans aucun total.
        Assert.Equal(1000m, Assert.Single(dashboard.Tiles, tile => tile.Code == DirectionalTileCodes.Revenue).Value);
        Assert.All(dashboard.GroupSeries, point => Assert.True((point.ValidatedRevenue ?? 0m) < 77777m));
    }

    [Fact]
    public async Task A_restricted_account_cannot_filter_detail_or_export_another_unit()
    {
        using var client = await CreateClientAsync("dir.intruder", units: [UnitA]);

        var filtered = await client.GetAsync($"/api/v1/pilotage/directional-dashboard?date={Date:yyyy-MM-dd}&hotelUnitCode={UnitB}");
        Assert.Equal(HttpStatusCode.Forbidden, filtered.StatusCode);

        var detail = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/units/{UnitB}?date={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);

        var export = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/export?format=xlsx&date={Date:yyyy-MM-dd}&hotelUnitCode={UnitB.ToLowerInvariant()}");
        Assert.Equal(HttpStatusCode.Forbidden, export.StatusCode);

        // Son unite, elle, se filtre et se detaille.
        var own = await GetDashboardAsync(client, $"date={Date:yyyy-MM-dd}&hotelUnitCode={UnitA}");
        Assert.Equal(UnitA, own.HotelUnitCode);

        var ownDetail = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/units/{UnitA}?date={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, ownDetail.StatusCode);
    }

    [Fact]
    public async Task The_historical_unit_dashboard_route_is_restricted_to_the_scope_too()
    {
        using var client = await CreateClientAsync("dir.legacy", units: [UnitA]);

        var response = await client.GetAsync($"/api/v1/revenue/daily/dashboard?date={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var dashboard = await response.Content.ReadFromJsonAsync<UnitDashboardResponse>(RaqmiApiFactory.JsonOptions);
        var row = Assert.Single(dashboard!.Units);
        Assert.Equal(UnitA, row.HotelUnitCode);
        Assert.Equal(1000m, dashboard.ValidatedTotal);
    }

    [Fact]
    public async Task Unit_detail_breaks_the_day_down_by_category_with_thirty_days_of_series()
    {
        using var client = await CreateClientAsync("dir.detail", units: []);

        var response = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/units/{UnitA.ToLowerInvariant()}?date={Date:yyyy-MM-dd}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var detail = await response.Content.ReadFromJsonAsync<DirectionalUnitDetailResponse>(RaqmiApiFactory.JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(UnitA, detail!.HotelUnitCode);
        Assert.Equal(DirectionalEntryState.Validated, detail.EntryState);
        Assert.Equal(1000m, detail.EntryTotal);
        Assert.Equal(1000m, detail.Categories.Sum(category => category.Amount));
        Assert.Equal(30, detail.Series.Count);
        Assert.Equal(50m, detail.OccupancyRatePercent);
    }

    [Fact]
    public async Task An_unknown_unit_detail_is_not_found()
    {
        using var client = await CreateClientAsync("dir.unknown", units: []);

        var response = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/units/NOPE?date={Date:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("date=2026-13-45")]
    [InlineData("period=week")]
    public async Task Bad_parameters_are_refused(string query)
    {
        using var client = await CreateClientAsync("dir.bad." + Guid.NewGuid().ToString("N")[..7], units: []);

        var response = await client.GetAsync("/api/v1/pilotage/directional-dashboard?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Without_dashboard_read_the_routes_are_forbidden()
    {
        await CreateRoleAsync("dir.norole.role", "revenue.read");
        await _factory.CreateUserAsync("dir.norole", "dir.norole@example.com", "Dir No Role", Password, "dir.norole.role");
        using var client = await _factory.CreateAuthenticatedClientAsync("dir.norole", Password);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/pilotage/directional-dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/pilotage/directional-dashboard/units/{UnitA}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/pilotage/directional-dashboard/export?format=pdf")).StatusCode);
    }

    [Fact]
    public async Task The_default_date_is_yesterday_in_algiers_and_month_to_date_is_accepted()
    {
        using var client = await CreateClientAsync("dir.default", units: []);

        var dashboard = await GetDashboardAsync(client, "period=mtd");

        Assert.Equal(Application.Common.BusinessClock.Today().AddDays(-1), dashboard.BusinessDate);
        Assert.Equal(DirectionalPeriod.MonthToDate, dashboard.Period);
        Assert.Equal(1, dashboard.From.Day);
    }

    [Fact]
    public async Task Excel_export_is_an_xlsx_workbook()
    {
        using var client = await CreateClientAsync("dir.xlsx", units: []);

        var response = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/export?format=xlsx&date={Date:yyyy-MM-dd}&period=ytd");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".xlsx", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);

        using var reader = new StreamReader(sheet!.Open());
        var xml = await reader.ReadToEndAsync();
        Assert.Contains("CA validé", xml);
        Assert.Contains(UnitA, xml);
        Assert.Contains("Alertes du jour", xml);
    }

    [Fact]
    public async Task Pdf_export_is_a_pdf_and_an_unknown_format_is_refused()
    {
        using var client = await CreateClientAsync("dir.pdf", units: [UnitA]);

        var response = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/export?format=pdf&date={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));

        var refused = await client.GetAsync($"/api/v1/pilotage/directional-dashboard/export?format=csv&date={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    private static async Task<DirectionalDashboardResponse> GetDashboardAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync("/api/v1/pilotage/directional-dashboard?" + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        var dashboard = await response.Content.ReadFromJsonAsync<DirectionalDashboardResponse>(RaqmiApiFactory.JsonOptions);
        Assert.NotNull(dashboard);
        return dashboard!;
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
            role = new Role(roleName, roleName, "Directional dashboard integration test role.");
            dbContext.Roles.Add(role);
        }

        foreach (var permissionKey in permissionKeys)
        {
            var permission = await dbContext.Permissions
                .SingleOrDefaultAsync(currentPermission => currentPermission.Key == permissionKey);

            if (permission is null)
            {
                permission = new Permission(permissionKey, permissionKey, "reporting", "Directional dashboard test permission.");
                dbContext.Permissions.Add(permission);
            }

            role.GrantPermission(permission, DateTimeOffset.UtcNow);
        }

        await dbContext.SaveChangesAsync();
    }
}
