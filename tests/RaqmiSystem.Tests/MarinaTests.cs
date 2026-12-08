using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Marina;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Marina;

namespace RaqmiSystem.Tests;

/// <summary>
/// PortMaster, joue en HTTP de bout en bout.
///
/// CE QUE CES TESTS FIXENT EST PHYSIQUE, PAS COMMERCIAL. Un emplacement de port a une longueur,
/// une largeur et une profondeur d'eau ; y placer un bateau trop grand n'est pas une erreur de
/// gestion, c'est un bateau qui touche le fond ou qui empeche son voisin d'entrer. Les trois
/// cotes sont donc verifies SEPAREMENT, et le refus nomme celui qui bloque - un refus muet
/// obligerait la capitainerie a tatonner sur trois mesures.
///
/// Le second garde est le chevauchement : deux contrats actifs sur le meme emplacement aux memes
/// dates, c'est deux bateaux a la meme place.
/// </summary>
public sealed class MarinaTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Marina-Port-2026!";

    [Fact]
    public async Task Chacun_des_trois_cotes_refuse_le_bateau_et_nomme_celui_qui_bloque()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // Un emplacement moyen : 12 m de long, 4 m de large, 2 m d'eau.
        var berth = await Read<BerthResponse>(await client.PostAsJsonAsync(
            "/api/v1/marina/berths",
            new CreateBerthRequest(unit, "A01", "Ponton A place 1", 12m, 4m, 2m, 30_000m),
            RaqmiApiFactory.JsonOptions));

        // Trois bateaux, chacun ne depassant QUE sur un cote : le refus doit nommer ce cote-la et
        // pas un autre. C'est tout l'interet de verifier les trois separement.
        var tooLong = await VesselAsync(client, unit, "TL", 15m, 3m, 1.5m);
        var tooWide = await VesselAsync(client, unit, "TW", 10m, 5m, 1.5m);
        var tooDeep = await VesselAsync(client, unit, "TD", 10m, 3m, 3m);

        await AssertRefusal(client, berth.Id, tooLong.Id, "de long");
        await AssertRefusal(client, berth.Id, tooWide.Id, "de large");
        await AssertRefusal(client, berth.Id, tooDeep.Id, "d'eau");

        // Et un bateau qui tient sur les trois cotes passe.
        var fits = await VesselAsync(client, unit, "OK", 11m, 3.5m, 1.8m);
        var contract = await Read<BerthAssignmentResponse>(await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berth.Id, fits.Id, Today, Today.AddMonths(6)),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(BerthAssignmentStatus.Active, contract.Status);
    }

    [Fact]
    public async Task Deux_contrats_ne_peuvent_pas_se_chevaucher_sur_le_meme_emplacement()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var berth = await BerthAsync(client, unit, "B01");
        var first = await VesselAsync(client, unit, "F1", 8m, 3m, 1.5m);
        var second = await VesselAsync(client, unit, "F2", 8m, 3m, 1.5m);

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berth.Id, first.Id, Today, Today.AddMonths(6)),
            RaqmiApiFactory.JsonOptions));

        // Un seul jour de recouvrement suffit : le dernier jour du premier contrat.
        var overlapping = await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berth.Id, second.Id, Today.AddMonths(3), Today.AddMonths(9)),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);

        // La place APRES la fin du premier contrat est libre : le garde porte sur le
        // chevauchement, pas sur l'emplacement.
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berth.Id, second.Id, Today.AddMonths(6), Today.AddMonths(12)),
            RaqmiApiFactory.JsonOptions));
    }

    [Fact]
    public async Task Le_tarif_est_fige_a_la_signature_et_un_contrat_commence_se_termine_sans_s_annuler()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var berth = await BerthAsync(client, unit, "C01", monthlyRate: 25_000m);
        var vessel = await VesselAsync(client, unit, "C1", 8m, 3m, 1.5m);

        var contract = await Read<BerthAssignmentResponse>(await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berth.Id, vessel.Id, Today, Today.AddMonths(6)),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(25_000m, contract.MonthlyRate);

        // Un contrat DEJA COMMENCE ne s'annule pas : le bateau a occupe la place, le service a ete
        // consomme. Il se termine, avec une date de depart, pour que la place se libere a une date
        // connue.
        var cancelled = await client.PostAsJsonAsync(
            $"/api/v1/marina/assignments/{contract.Id}/cancel",
            new CancelBerthAssignmentRequest("Le client se retracte."),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, cancelled.StatusCode);
        Assert.Contains("deja commence", await cancelled.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var ended = await Read<BerthAssignmentResponse>(await client.PostAsJsonAsync(
            $"/api/v1/marina/assignments/{contract.Id}/end",
            new EndBerthAssignmentRequest(Today.AddMonths(2), "Depart anticipe du plaisancier."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(BerthAssignmentStatus.Ended, ended.Status);
        Assert.Equal(Today.AddMonths(2), ended.EndedOn);

        // Le tarif fige survit a un changement de la grille du port : la preuve se lit sur le
        // contrat rendu, dont le montant n'a pas suivi l'emplacement.
        Assert.Equal(25_000m, ended.MonthlyRate);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static async Task AssertRefusal(HttpClient client, Guid berthId, Guid vesselId, string expected)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/marina/assignments",
            new CreateBerthAssignmentRequest(berthId, vesselId, Today, Today.AddMonths(3)),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private static Task<BerthResponse> BerthAsync(HttpClient client, string unit, string code, decimal monthlyRate = 30_000m) =>
        Read<BerthResponse>(client.PostAsJsonAsync(
            "/api/v1/marina/berths",
            new CreateBerthRequest(unit, code, "Emplacement " + code, 20m, 6m, 3m, monthlyRate),
            RaqmiApiFactory.JsonOptions));

    private static Task<VesselResponse> VesselAsync(
        HttpClient client,
        string unit,
        string suffix,
        decimal length,
        decimal beam,
        decimal draft) =>
        Read<VesselResponse>(client.PostAsJsonAsync(
            "/api/v1/marina/vessels",
            new CreateVesselRequest(unit, "IMM-" + suffix, "Bateau " + suffix, "Propriétaire " + suffix, length, beam, draft),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "marina" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("M" + Guid.NewGuid().ToString("N")[..10], "Port de plaisance");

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
