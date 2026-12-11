using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Crm;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Pipeline de prospection, joue en HTTP de bout en bout.
///
/// PERDU EXIGE UN MOTIF, ET C'EST LA SEULE CHOSE QUI REND UN ENTONNOIR UTILE. Un pipeline qui
/// n'enregistre que les affaires gagnees dit ce qu'on a fait ; celui qui enregistre pourquoi on a
/// perdu dit ce qu'il faut changer - le prix, le delai et la concurrence ne se corrigent pas au
/// meme endroit.
///
/// GAGNE ET PERDU SONT TERMINAUX. Rouvrir une affaire close falsifierait le taux de conversion de
/// la periode ou elle a ete comptee ; une affaire qui repart est une NOUVELLE affaire.
/// </summary>
public sealed class OpportunityTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Prospection-Pipeline-2026!";

    [Fact]
    public async Task Perdre_exige_un_motif_et_ferme_definitivement_l_affaire()
    {
        using var client = await ClientAsync();
        var opportunity = await CreateAsync(client, "Séminaire Sonatrach");

        Assert.Equal(OpportunityStage.Nouveau, opportunity.Stage);
        Assert.StartsWith("OPP-", opportunity.Reference, StringComparison.Ordinal);

        var moved = await Read<OpportunityResponse>(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{opportunity.Id}/stage",
            new MoveOpportunityRequest(OpportunityStage.Proposition),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(OpportunityStage.Proposition, moved.Stage);

        // Sans motif, la perte n'apprend rien : elle est refusee.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/opportunities/{opportunity.Id}/loss",
                new LoseOpportunityRequest("   "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var lost = await Read<OpportunityResponse>(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{opportunity.Id}/loss",
            new LoseOpportunityRequest("Prix supérieur de 12 % au concurrent retenu."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(OpportunityStage.Perdu, lost.Stage);
        Assert.Contains("12 %", lost.LostReason);
        Assert.NotNull(lost.ClosedAt);

        // TERMINAL : ni reouverture par changement d'etape, ni requalification en gagnee.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/opportunities/{opportunity.Id}/stage",
                new MoveOpportunityRequest(OpportunityStage.Negociation),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/v1/opportunities/{opportunity.Id}/win", new { })).StatusCode);
    }

    [Fact]
    public async Task On_ne_peut_pas_clore_une_affaire_par_un_simple_changement_d_etape()
    {
        using var client = await ClientAsync();
        var opportunity = await CreateAsync(client, "Contrat corporate Air Algérie");

        // Passer « Perdu » par la route d'etape contournerait le motif obligatoire : refuse.
        var sneaky = await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{opportunity.Id}/stage",
            new MoveOpportunityRequest(OpportunityStage.Perdu),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, sneaky.StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/opportunities/{opportunity.Id}/stage",
                new MoveOpportunityRequest(OpportunityStage.Gagne),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Reculer dans l'entonnoir est en revanche permis : une negociation qui retombe en
        // proposition est un fait commercial courant, et l'interdire pousserait a fermer
        // l'affaire pour en rouvrir une autre - ce qui fausserait tout.
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{opportunity.Id}/stage",
            new MoveOpportunityRequest(OpportunityStage.Negociation),
            RaqmiApiFactory.JsonOptions));

        var back = await Read<OpportunityResponse>(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{opportunity.Id}/stage",
            new MoveOpportunityRequest(OpportunityStage.Proposition),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(OpportunityStage.Proposition, back.Stage);

        var won = await Read<OpportunityResponse>(
            await client.PostAsJsonAsync($"/api/v1/opportunities/{opportunity.Id}/win", new { }));

        Assert.Equal(OpportunityStage.Gagne, won.Stage);
        Assert.NotNull(won.ClosedAt);
        Assert.Null(won.LostReason);

        // Gagner ne cree AUCUNE fiche client ni reservation : la suite reste un geste humain.
        var open = await Read<OpportunityResponse[]>(await client.GetAsync("/api/v1/opportunities"));
        Assert.DoesNotContain(open, current => current.Id == opportunity.Id);
    }

    [Fact]
    public async Task Une_affaire_sans_relance_prevue_ou_depassee_est_signalee_comme_dormante()
    {
        using var client = await ClientAsync();

        // Une affaire neuve n'a aucune relance prevue : elle est dormante des la premiere lecture,
        // et c'est voulu - une affaire que personne ne relance meurt sans qu'on le voie.
        var fresh = await CreateAsync(client, "Agence réceptive Tassili");
        Assert.True(fresh.IsStale);

        var planned = await Read<OpportunityResponse>(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{fresh.Id}/next-action",
            new PlanNextActionRequest("Rappeler après le comité", Today.AddDays(7)),
            RaqmiApiFactory.JsonOptions));

        Assert.False(planned.IsStale);
        Assert.Equal(Today.AddDays(7), planned.NextActionOn);

        var overdue = await Read<OpportunityResponse>(await client.PostAsJsonAsync(
            $"/api/v1/opportunities/{fresh.Id}/next-action",
            new PlanNextActionRequest("Relance restée sans réponse", Today.AddDays(-2)),
            RaqmiApiFactory.JsonOptions));

        Assert.True(overdue.IsStale);

        // Gagner efface la relance : une affaire close n'attend plus rien.
        var won = await Read<OpportunityResponse>(
            await client.PostAsJsonAsync($"/api/v1/opportunities/{fresh.Id}/win", new { }));

        Assert.Null(won.NextActionOn);
        Assert.False(won.IsStale);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<OpportunityResponse> CreateAsync(HttpClient client, string title) =>
        Read<OpportunityResponse>(client.PostAsJsonAsync(
            "/api/v1/opportunities",
            new CreateOpportunityRequest(title, "Prospect " + title, "Directeur commercial"),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "pipeline" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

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
