using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// La matrice jour x unite et le rapport quotidien J-1 de bout en bout, sur SQLite : permission
/// dashboard.read, perimetre d'unites (403 pour une unite d'autrui, jamais ses chiffres dans un
/// fichier), encaissements retenus sans treasury.read, 400 au-dela de 366 jours, types de contenu
/// et rapport d'une seule page.
/// </summary>
public sealed class DailyPilotageEndpointTests : IClassFixture<RaqmiApiFactory>, IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-42!";
    private const string UnitA = "DAYA";
    private const string UnitB = "DAYB";
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly DateOnly Date = new(2026, 6, 10);

    private readonly RaqmiApiFactory _factory;

    public DailyPilotageEndpointTests(RaqmiApiFactory factory)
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

        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitA, "Hôtel quotidien A", Domain.Organization.HotelUnitType.Hotel));
        dbContext.HotelUnits.Add(new Domain.Organization.HotelUnit(UnitB, "Hôtel quotidien secret", Domain.Organization.HotelUnitType.Hotel));
        await dbContext.SaveChangesAsync();

        var utcNow = DateTimeOffset.UtcNow;

        var revenueA = new DailyRevenue(Date, UnitA, 1200m, 300m, 0m, 0m);
        revenueA.Submit("tests", utcNow.AddDays(-2));
        revenueA.Validate("tests", utcNow.AddDays(-1));
        dbContext.Set<DailyRevenue>().Add(revenueA);

        var receiptA = new CashReceipt(Date, UnitA, PaymentMethod.Cash, 600m);
        receiptA.Confirm("tests", utcNow.AddDays(-1));
        dbContext.Set<CashReceipt>().Add(receiptA);

        var secret = new DailyRevenue(Date, UnitB, 76543m, 0m, 0m, 0m);
        secret.Submit("tests", utcNow.AddDays(-2));
        secret.Validate("tests", utcNow.AddDays(-1));
        dbContext.Set<DailyRevenue>().Add(secret);

        await dbContext.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_matrix_exports_validated_revenue_and_confirmed_receipts_per_day_and_unit()
    {
        using var client = await CreateClientAsync("day.global", [], "dashboard.read", "treasury.read");

        var response = await client.GetAsync($"/api/v1/pilotage/daily-matrix/export?format=xlsx&from={Date.AddDays(-1):yyyy-MM-dd}&to={Date:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(XlsxType, response.Content.Headers.ContentType?.MediaType);
        var xml = Sheet(await response.Content.ReadAsByteArrayAsync());
        Assert.Contains(UnitA, xml);
        Assert.Contains("1500", xml);
        Assert.Contains("600", xml);
        Assert.Contains(">Encaissements<", xml);
        Assert.Contains("TOTAL", xml);

        var pdf = await client.GetAsync($"/api/v1/pilotage/daily-matrix/export?format=pdf&from={Date:yyyy-MM-dd}&to={Date:yyyy-MM-dd}&hotelUnitCode={UnitA}");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_restricted_account_never_sees_another_unit_in_the_matrix()
    {
        using var client = await CreateClientAsync("day.restricted", [UnitA], "dashboard.read", "treasury.read");

        var response = await client.GetAsync($"/api/v1/pilotage/daily-matrix/export?format=xlsx&from={Date:yyyy-MM-dd}&to={Date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var xml = Sheet(await response.Content.ReadAsByteArrayAsync());
        Assert.Contains(UnitA, xml);
        Assert.DoesNotContain(UnitB, xml);
        Assert.DoesNotContain("76543", xml);

        var other = await client.GetAsync($"/api/v1/pilotage/daily-matrix/export?format=xlsx&hotelUnitCode={UnitB}");
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
    }

    [Fact]
    public async Task Without_treasury_read_the_matrix_has_no_receipts()
    {
        using var client = await CreateClientAsync("day.notreasury", [], "dashboard.read");

        var response = await client.GetAsync($"/api/v1/pilotage/daily-matrix/export?format=xlsx&from={Date:yyyy-MM-dd}&to={Date:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var xml = Sheet(await response.Content.ReadAsByteArrayAsync());
        Assert.DoesNotContain(">Encaissements<", xml);
        Assert.Contains("trésorerie", xml);
    }

    [Theory]
    [InlineData("format=csv")]
    [InlineData("format=xlsx&from=2025-01-01&to=2026-01-02")]
    [InlineData("format=xlsx&from=2026-02-01&to=2026-01-01")]
    [InlineData("format=xlsx&from=2026-01-01")]
    [InlineData("format=xlsx&from=nope&to=2026-01-01")]
    public async Task Bad_matrix_parameters_are_refused(string query)
    {
        using var client = await CreateClientAsync("day.bad." + Guid.NewGuid().ToString("N")[..7], [], "dashboard.read");

        var response = await client.GetAsync("/api/v1/pilotage/daily-matrix/export?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_daily_report_is_a_one_page_pdf_of_the_scope()
    {
        using var client = await CreateClientAsync("day.report", [UnitA], "dashboard.read", "treasury.read");

        var response = await client.GetAsync($"/api/v1/pilotage/daily-report?date={Date:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"rapport-quotidien-{Date:yyyy-MM-dd}.pdf", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        using var document = UglyToad.PdfPig.PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, document.NumberOfPages);
        var text = document.GetPage(1).Text;
        Assert.Contains("des performances", text); // ligature « ti » illisible par PdfPig
        Assert.Contains(UnitA, text);
        Assert.DoesNotContain(UnitB, text);
        Assert.DoesNotContain("secret", text);

        var other = await client.GetAsync($"/api/v1/pilotage/daily-report?date={Date:yyyy-MM-dd}&hotelUnitCode={UnitB}");
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);

        var bad = await client.GetAsync("/api/v1/pilotage/daily-report?date=hier");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Without_dashboard_read_the_daily_routes_are_forbidden()
    {
        using var client = await CreateClientAsync("day.norole", [], "revenue.read");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/pilotage/daily-matrix/export?format=pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/pilotage/daily-report")).StatusCode);
    }

    private static string Sheet(byte[] bytes)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        return reader.ReadToEnd();
    }

    private async Task<HttpClient> CreateClientAsync(string userName, string[] units, params string[] permissions)
    {
        var roleName = userName + ".role";

        using (var scope = _factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var role = await dbContext.Roles.Include(current => current.Permissions).SingleOrDefaultAsync(current => current.Name == roleName);

            if (role is null)
            {
                role = new Role(roleName, roleName, "Daily pilotage integration test role.");
                dbContext.Roles.Add(role);
            }

            foreach (var key in permissions)
            {
                var permission = await dbContext.Permissions.SingleOrDefaultAsync(current => current.Key == key)
                    ?? dbContext.Permissions.Add(new Permission(key, key, "reporting", "Daily pilotage test permission.")).Entity;
                role.GrantPermission(permission, DateTimeOffset.UtcNow);
            }

            await dbContext.SaveChangesAsync();
        }

        var userId = await _factory.CreateUserAsync(userName, userName + "@example.com", userName, Password, roleName);

        if (units.Length > 0)
        {
            await _factory.SetUserUnitsAsync(userId, null, units);
        }

        return await _factory.CreateAuthenticatedClientAsync(userName, Password);
    }
}
