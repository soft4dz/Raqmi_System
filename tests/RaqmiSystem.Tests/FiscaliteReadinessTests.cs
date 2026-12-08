using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

public sealed class FiscaliteReadinessTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    [Fact]
    public async Task Sifec_is_authenticated_and_production_connection_is_never_simulated_as_success()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/fiscalite/sifec/hub")).StatusCode);
        const string password = "Fiscal-Test-2026!";
        await factory.CreateUserAsync("fiscal.test", "fiscal.test@example.com", "Test fiscal", password, RoleCatalog.SystemAdministrator);
        using var admin = await factory.CreateAuthenticatedClientAsync("fiscal.test", password);
        var response = await admin.PutAsJsonAsync("/api/v1/fiscalite/sifec/config", new SaveSifecConfigRequest(SifecMode.Production, "https://example.invalid", null, "123456789012345", true), RaqmiApiFactory.JsonOptions);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var tested = await admin.PostAsync("/api/v1/fiscalite/sifec/config/test-connexion", null);
        Assert.Equal(HttpStatusCode.BadRequest, tested.StatusCode);
        Assert.Contains("non implementee", await tested.Content.ReadAsStringAsync());
    }
}
