using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Directives;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Decisions et instructions de direction, jouees en HTTP de bout en bout.
///
/// CE QUE CES TESTS FIXENT EST DE MEME NATURE QU'UNE FACTURE EMISE : une fois diffusee, une
/// instruction ne se reecrit plus. Si le texte pouvait changer apres diffusion, les accuses de
/// reception porteraient sur un texte qui n'existe plus - ils ne prouveraient rien.
///
/// Les deux autres regles en decoulent : on n'accuse reception qu'UNE fois, et une instruction
/// diffusee ne s'annule pas - elle se cloture avec un compte rendu, parce que des gens l'ont
/// deja lue et appliquee.
/// </summary>
public sealed class DirectiveTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Instructions-Direction-2026!";

    [Fact]
    public async Task Le_texte_se_revise_en_brouillon_et_se_fige_a_la_diffusion()
    {
        using var client = await ClientAsync();
        var draft = await DraftAsync(client, "Fermeture du bar à minuit");

        Assert.Equal(InstructionStatus.Draft, draft.Status);

        var revised = await Read<DirectionInstructionResponse>(await client.PutAsJsonAsync(
            $"/api/v1/instructions/{draft.Id}",
            new ReviseInstructionRequest(
                "Fermeture du bar à 1 h",
                "Le bar ferme à 1 h du matin à compter de lundi.",
                InstructionPriority.Important,
                Today.AddDays(7)),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal("Fermeture du bar à 1 h", revised.Title);
        Assert.Equal(InstructionPriority.Important, revised.Priority);

        var issued = await Read<DirectionInstructionResponse>(
            await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/issue", new { }));

        Assert.Equal(InstructionStatus.Issued, issued.Status);
        Assert.NotNull(issued.IssuedAt);
        Assert.False(string.IsNullOrWhiteSpace(issued.IssuedBy));

        // APRES DIFFUSION, LE TEXTE EST FIGE. C'est la regle qui porte tout le module : sans
        // elle, un accuse de reception ne prouverait rien.
        var late = await client.PutAsJsonAsync(
            $"/api/v1/instructions/{draft.Id}",
            new ReviseInstructionRequest("Autre chose", "Tout autre texte.", InstructionPriority.Urgent, null),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);

        // Et le texte diffuse est bien reste celui qui a ete diffuse.
        var reread = await Read<DirectionInstructionResponse[]>(await client.GetAsync("/api/v1/instructions"));
        Assert.Equal("Fermeture du bar à 1 h", reread.Single(current => current.Id == draft.Id).Title);

        // On ne diffuse pas deux fois : la date de diffusion serait reecrite.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/issue", new { })).StatusCode);
    }

    [Fact]
    public async Task On_accuse_reception_une_seule_fois_et_jamais_d_un_brouillon()
    {
        using var client = await ClientAsync();
        var draft = await DraftAsync(client, "Nouvelle procédure de caisse");

        // Un brouillon n'attend aucun accuse de reception : personne n'est cense l'avoir lu.
        var premature = await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/acknowledge", new { });
        Assert.Equal(HttpStatusCode.BadRequest, premature.StatusCode);

        await Succeeds(await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/issue", new { }));

        var acknowledged = await Read<DirectionInstructionResponse>(
            await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/acknowledge", new { }));

        Assert.Equal(1, acknowledged.AcknowledgementCount);
        Assert.True(acknowledged.AcknowledgedByMe);
        Assert.Single(acknowledged.Acknowledgements);

        // Deux fois par la meme personne gonflerait le compteur de lecteurs sans qu'un lecteur de
        // plus ait lu. Refuse, et garanti aussi par un index unique en base.
        var twice = await client.PostAsJsonAsync($"/api/v1/instructions/{draft.Id}/acknowledge", new { });
        Assert.False(twice.IsSuccessStatusCode);

        var stable = await Read<DirectionInstructionResponse[]>(await client.GetAsync("/api/v1/instructions"));
        Assert.Equal(1, stable.Single(current => current.Id == draft.Id).AcknowledgementCount);
    }

    [Fact]
    public async Task Un_brouillon_s_annule_mais_une_instruction_diffusee_se_cloture()
    {
        using var client = await ClientAsync();

        var abandoned = await DraftAsync(client, "Note jamais partie");
        var cancelled = await Read<DirectionInstructionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/instructions/{abandoned.Id}/cancel",
            new CancelInstructionRequest("Sujet traité en réunion, note sans objet."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(InstructionStatus.Cancelled, cancelled.Status);

        var live = await DraftAsync(client, "Consigne de sécurité piscine");
        await Succeeds(await client.PostAsJsonAsync($"/api/v1/instructions/{live.Id}/issue", new { }));

        // DES GENS L'ONT LUE ET APPLIQUEE : elle ne s'efface pas.
        var refused = await client.PostAsJsonAsync(
            $"/api/v1/instructions/{live.Id}/cancel",
            new CancelInstructionRequest("On revient dessus."),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("cloturez", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Le compte rendu est obligatoire : cloturer sans dire ce qui a ete decide reviendrait a
        // faire disparaitre l'instruction.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/instructions/{live.Id}/close",
                new CloseInstructionRequest("  "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var closed = await Read<DirectionInstructionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/instructions/{live.Id}/close",
            new CloseInstructionRequest("Consigne intégrée au règlement intérieur du 3 juin."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(InstructionStatus.Closed, closed.Status);
        Assert.Contains("règlement intérieur", closed.ClosureNote);
        Assert.NotNull(closed.ClosedAt);

        // Close, elle sort de la liste courante sans etre effacee.
        var current = await Read<DirectionInstructionResponse[]>(await client.GetAsync("/api/v1/instructions"));
        Assert.DoesNotContain(current, one => one.Id == live.Id);

        var all = await Read<DirectionInstructionResponse[]>(
            await client.GetAsync("/api/v1/instructions?includeClosed=true"));
        Assert.Contains(all, one => one.Id == live.Id);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<DirectionInstructionResponse> DraftAsync(HttpClient client, string title) =>
        Read<DirectionInstructionResponse>(client.PostAsJsonAsync(
            "/api/v1/instructions",
            new CreateInstructionRequest(title, "Texte de l'instruction adressée aux équipes.", InstructionPriority.Normal),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "directive" + Guid.NewGuid().ToString("N");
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
