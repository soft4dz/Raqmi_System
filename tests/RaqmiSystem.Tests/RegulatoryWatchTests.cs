using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Regulatory;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Regulatory;

namespace RaqmiSystem.Tests;

/// <summary>
/// Veille juridique et reglementaire, jouee en HTTP de bout en bout.
///
/// CE QUE CES TESTS FIXENT EST LA TRACE, PAS LA COLLECTE. Le module ne va chercher aucun texte -
/// c'est un registre - et sa valeur tient a trois choses : qualifier un texte OBLIGE a motiver,
/// y compris pour dire qu'il ne s'applique pas ; une echeance a toujours un porteur nomme ; et
/// « en retard » se calcule a la lecture, jamais stocke.
///
/// Le motif du « non applicable » est le point le plus important du module : c'est la seule
/// trace qui vaudra dans deux ans, quand un controleur demandera pourquoi l'etablissement a
/// decide que ce texte ne le concernait pas.
/// </summary>
public sealed class RegulatoryWatchTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Veille-Juridique-2026!";

    [Fact]
    public async Task Un_texte_se_qualifie_avec_un_motif_et_ne_s_archive_pas_avant()
    {
        using var client = await ClientAsync();
        var text = await TextAsync(client, "JO-2026-014");

        Assert.Equal(RegulatoryImpact.ToAssess, text.Impact);

        // Archiver un texte JAMAIS QUALIFIE ferait disparaitre du registre une decision qui n'a
        // pas ete prise. Le module refuse.
        var premature = await client.PostAsJsonAsync($"/api/v1/regulatory/texts/{text.Id}/archive", new { });
        Assert.Equal(HttpStatusCode.BadRequest, premature.StatusCode);

        // Qualifier sans motif est refuse - « non applicable » compris.
        var unmotivated = await client.PostAsJsonAsync(
            $"/api/v1/regulatory/texts/{text.Id}/assessment",
            new AssessRegulatoryTextRequest(RegulatoryImpact.NotApplicable, "   "),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, unmotivated.StatusCode);

        // « A qualifier » n'est pas une qualification : c'est l'absence de decision.
        var undecided = await client.PostAsJsonAsync(
            $"/api/v1/regulatory/texts/{text.Id}/assessment",
            new AssessRegulatoryTextRequest(RegulatoryImpact.ToAssess, "On verra plus tard."),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, undecided.StatusCode);

        var assessed = await Read<RegulatoryTextResponse>(await client.PostAsJsonAsync(
            $"/api/v1/regulatory/texts/{text.Id}/assessment",
            new AssessRegulatoryTextRequest(
                RegulatoryImpact.NotApplicable,
                "Ne vise que les établissements de plus de 200 chambres."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(RegulatoryImpact.NotApplicable, assessed.Impact);
        Assert.Contains("200 chambres", assessed.ImpactNote);
        Assert.NotNull(assessed.AssessedAt);
        Assert.False(string.IsNullOrWhiteSpace(assessed.AssessedBy));

        // Qualifie, il s'archive - et disparait de la liste par defaut sans etre efface.
        await Succeeds(await client.PostAsJsonAsync($"/api/v1/regulatory/texts/{text.Id}/archive", new { }));

        var visible = await Read<RegulatoryTextResponse[]>(await client.GetAsync("/api/v1/regulatory/texts"));
        Assert.DoesNotContain(visible, current => current.Id == text.Id);

        var all = await Read<RegulatoryTextResponse[]>(
            await client.GetAsync("/api/v1/regulatory/texts?includeArchived=true"));
        Assert.Contains(all, current => current.Id == text.Id && current.IsArchived);
    }

    [Fact]
    public async Task Une_echeance_exige_un_porteur_et_se_declare_en_retard_a_la_lecture()
    {
        using var client = await ClientAsync();
        var text = await TextAsync(client, "JO-2026-021");

        // Sans porteur, c'est une echeance que personne ne tient : refusee a la saisie.
        var ownerless = await client.PostAsJsonAsync(
            "/api/v1/regulatory/deadlines",
            new CreateComplianceDeadlineRequest(text.Id, "Déclarer le nouveau barème", Today.AddDays(30), "  "),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, ownerless.StatusCode);

        // Une echeance DEJA DEPASSEE se declare en retard sans qu'aucune colonne ne le stocke :
        // le calcul se fait contre la date du jour, a la lecture.
        var late = await Read<ComplianceDeadlineResponse>(await client.PostAsJsonAsync(
            "/api/v1/regulatory/deadlines",
            new CreateComplianceDeadlineRequest(text.Id, "Afficher le barème", Today.AddDays(-5), "Directeur d'exploitation"),
            RaqmiApiFactory.JsonOptions));

        Assert.True(late.IsLate);
        Assert.Equal(ComplianceDeadlineStatus.Open, late.Status);
        Assert.Equal("JO-2026-021", late.TextReference);

        var future = await Read<ComplianceDeadlineResponse>(await client.PostAsJsonAsync(
            "/api/v1/regulatory/deadlines",
            new CreateComplianceDeadlineRequest(text.Id, "Former les équipes", Today.AddDays(20), "Responsable RH"),
            RaqmiApiFactory.JsonOptions));

        Assert.False(future.IsLate);

        // Le texte porte le compte de ses echeances : deux ouvertes, une en retard.
        var texts = await Read<RegulatoryTextResponse[]>(await client.GetAsync("/api/v1/regulatory/texts"));
        var carrier = texts.Single(current => current.Id == text.Id);

        Assert.Equal(2, carrier.OpenDeadlines);
        Assert.Equal(1, carrier.LateDeadlines);
    }

    [Fact]
    public async Task Fait_et_ecarte_ferment_tous_deux_l_echeance_mais_restent_comptes_a_part()
    {
        using var client = await ClientAsync();
        var text = await TextAsync(client, "JO-2026-033");

        var done = await DeadlineAsync(client, text.Id, "Déposer le dossier");
        var waived = await DeadlineAsync(client, text.Id, "Renouveler l'agrément");

        // Le compte rendu est obligatoire dans les DEUX cas : fermer une echeance sans dire
        // comment reviendrait a la faire disparaitre.
        var silent = await client.PostAsJsonAsync(
            $"/api/v1/regulatory/deadlines/{done.Id}/settle",
            new SettleComplianceDeadlineRequest(false, Today, ""),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, silent.StatusCode);

        var settled = await Read<ComplianceDeadlineResponse>(await client.PostAsJsonAsync(
            $"/api/v1/regulatory/deadlines/{done.Id}/settle",
            new SettleComplianceDeadlineRequest(false, Today, "Dossier déposé le 12, récépissé au dossier."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(ComplianceDeadlineStatus.Done, settled.Status);

        var dismissed = await Read<ComplianceDeadlineResponse>(await client.PostAsJsonAsync(
            $"/api/v1/regulatory/deadlines/{waived.Id}/settle",
            new SettleComplianceDeadlineRequest(true, Today, "Agrément sans objet depuis la cession du fonds."),
            RaqmiApiFactory.JsonOptions));

        // ECARTEE et non FAITE : les deux ferment la ligne, mais un controleur doit pouvoir
        // compter les echeances ecartees separement.
        Assert.Equal(ComplianceDeadlineStatus.Waived, dismissed.Status);

        // Une echeance soldee ne se solde pas deux fois.
        var again = await client.PostAsJsonAsync(
            $"/api/v1/regulatory/deadlines/{done.Id}/settle",
            new SettleComplianceDeadlineRequest(false, Today, "Encore."),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        var texts = await Read<RegulatoryTextResponse[]>(await client.GetAsync("/api/v1/regulatory/texts"));
        Assert.Equal(0, texts.Single(current => current.Id == text.Id).OpenDeadlines);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<RegulatoryTextResponse> TextAsync(HttpClient client, string reference) =>
        Read<RegulatoryTextResponse>(client.PostAsJsonAsync(
            "/api/v1/regulatory/texts",
            new CreateRegulatoryTextRequest(
                reference,
                "Arrêté relatif au classement des établissements hôteliers",
                "JORADP",
                Today.AddDays(-40)),
            RaqmiApiFactory.JsonOptions));

    private static Task<ComplianceDeadlineResponse> DeadlineAsync(HttpClient client, Guid textId, string label) =>
        Read<ComplianceDeadlineResponse>(client.PostAsJsonAsync(
            "/api/v1/regulatory/deadlines",
            new CreateComplianceDeadlineRequest(textId, label, Today.AddDays(15), "Directeur d'exploitation"),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "veille" + Guid.NewGuid().ToString("N");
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
