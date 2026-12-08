using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Assets;
using RaqmiSystem.Domain.Assets;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Registre des immobilisations, joue en HTTP de bout en bout.
///
/// LE PLAN D'AMORTISSEMENT EST CE QUE CES TESTS FIXENT. Il est CALCULE a chaque lecture : la
/// premiere annee est au prorata de la mise en service, la derniere absorbe l'arrondi, et le
/// cumul tombe EXACTEMENT sur la valeur d'acquisition - un plan qui laisse un centime non amorti
/// ne se solde jamais.
///
/// Le second point est la sortie du bien : elle ARRETE le plan a sa date, et c'est cette date qui
/// fixe la valeur nette comptable a comparer au prix de cession.
/// </summary>
public sealed class FixedAssetTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Immobilisations-2026!";

    [Fact]
    public async Task Le_plan_est_au_prorata_la_premiere_annee_et_se_solde_exactement()
    {
        using var client = await ClientAsync();

        // 120 000 sur 3 ans, mis en service au 1er juillet : la premiere annee ne porte que six
        // mois d'usage, donc la moitie de l'annuite.
        var asset = await CreateAsync(
            client, await UnitAsync(), "VEH-001", 120_000m, 3,
            commissionedOn: new DateOnly(2026, 7, 1));

        Assert.Equal(40_000m, asset.AnnualDepreciation);
        Assert.Equal(new DateOnly(2029, 7, 1), asset.EndsOn);

        var schedule = await Read<DepreciationInstalmentResponse[]>(
            await client.GetAsync($"/api/v1/fixed-assets/{asset.Id}/schedule"));

        Assert.Equal(4, schedule.Length);
        Assert.Equal(20_000m, schedule[0].Amount);
        Assert.Equal(40_000m, schedule[1].Amount);
        Assert.Equal(40_000m, schedule[2].Amount);
        Assert.Equal(20_000m, schedule[3].Amount);

        // LE CUMUL TOMBE PILE, et la derniere valeur nette comptable est nulle.
        Assert.Equal(120_000m, schedule.Sum(line => line.Amount));
        Assert.Equal(120_000m, schedule[^1].Cumulated);
        Assert.Equal(0m, schedule[^1].NetBookValue);
    }

    [Fact]
    public async Task Une_cession_arrete_le_plan_a_sa_date_et_fixe_la_valeur_nette_comptable()
    {
        using var client = await ClientAsync();

        // 120 000 sur 4 ans depuis le 1er janvier 2024 : 30 000 par an.
        var asset = await CreateAsync(
            client, await UnitAsync(), "MOB-010", 120_000m, 4,
            commissionedOn: new DateOnly(2024, 1, 1));

        // Rebut et cession ne se saisissent pas pareil : un rebut ne rapporte rien.
        var contradictory = await client.PostAsJsonAsync(
            $"/api/v1/fixed-assets/{asset.Id}/disposal",
            new DisposeFixedAssetRequest(new DateOnly(2025, 7, 1), "Mise au rebut", true, 5_000m),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, contradictory.StatusCode);

        var sold = await Read<FixedAssetResponse>(await client.PostAsJsonAsync(
            $"/api/v1/fixed-assets/{asset.Id}/disposal",
            new DisposeFixedAssetRequest(new DateOnly(2025, 7, 1), "Vendu au personnel", false, 60_000m),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(FixedAssetStatus.Cedee, sold.Status);

        // Dix-huit mois d'usage sur quarante-huit : 45 000 amortis, 75 000 de valeur nette.
        Assert.Equal(45_000m, sold.CumulatedDepreciation);
        Assert.Equal(75_000m, sold.NetBookValue);

        var schedule = await Read<DepreciationInstalmentResponse[]>(
            await client.GetAsync($"/api/v1/fixed-assets/{asset.Id}/schedule"));

        // Le plan s'arrete a la cession : deux exercices, pas quatre.
        Assert.Equal(2, schedule.Length);
        Assert.Equal(45_000m, schedule.Sum(line => line.Amount));

        // Et un bien deja sorti ne sort pas deux fois.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/fixed-assets/{asset.Id}/disposal",
                new DisposeFixedAssetRequest(new DateOnly(2025, 8, 1), "Encore", false, 1_000m),
                RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task La_duree_est_bornee_la_mise_en_service_suit_l_acquisition_et_le_code_est_unique()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // Zero an n'est pas « pas d'amortissement », c'est l'absence de decision.
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, unit, "DUR-0", 10_000m, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, unit, "DUR-99", 10_000m, 99)).StatusCode);

        // Un bien pose avant d'avoir ete achete n'existe pas.
        var backwards = await client.PostAsJsonAsync(
            "/api/v1/fixed-assets",
            new CreateFixedAssetRequest(
                unit, "INV-1", "Incohérent", "Mobilier",
                new DateOnly(2026, 6, 1), new DateOnly(2026, 1, 1), 10_000m, 5),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);

        await Succeeds(await Post(client, unit, "UNI-1", 10_000m, 5));

        // Le code identifie le bien DANS son unite.
        Assert.Equal(HttpStatusCode.Conflict, (await Post(client, unit, "UNI-1", 20_000m, 5)).StatusCode);

        // Mais une autre unite peut numeroter son premier bien pareil.
        await Succeeds(await Post(client, await UnitAsync(), "UNI-1", 20_000m, 5));
    }

    // ------------------------------------------------------------------ Outils

    private static Task<HttpResponseMessage> Post(
        HttpClient client,
        string unit,
        string code,
        decimal value,
        int years,
        DateOnly? commissionedOn = null)
    {
        var start = commissionedOn ?? new DateOnly(2026, 1, 1);

        return client.PostAsJsonAsync(
            "/api/v1/fixed-assets",
            new CreateFixedAssetRequest(unit, code, "Bien " + code, "Mobilier", start, start, value, years),
            RaqmiApiFactory.JsonOptions);
    }

    private static Task<FixedAssetResponse> CreateAsync(
        HttpClient client,
        string unit,
        string code,
        decimal value,
        int years,
        DateOnly commissionedOn) =>
        Read<FixedAssetResponse>(Post(client, unit, code, value, years, commissionedOn));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "immo" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("F" + Guid.NewGuid().ToString("N")[..10], "Unité immobilisations");

    private static async Task<T> Read<T>(Task<HttpResponseMessage> pending) => await Read<T>(await pending);

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    /// <summary>Le corps du refus est joint a l'echec : un 400 nu ne dit pas ce qui a ete refuse.</summary>
    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
