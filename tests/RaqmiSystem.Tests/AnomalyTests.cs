using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Journal des anomalies, joue en HTTP de bout en bout.
///
/// CE QUE CES TESTS FIXENT EST LA BOUCLE, PAS LA SAISIE. Une anomalie ne vaut que si quelqu'un la
/// corrige et si quelqu'un d'autre constate que la correction tient : corriger et cloturer sont
/// deux gestes, chacun date et nomme, et on ne cloture pas ce qui n'a pas ete corrige.
///
/// LE SECOND POINT EST QU'ELLE NE DISPARAIT JAMAIS. « Sans suite » existe, avec un motif
/// obligatoire ; effacer la ligne effacerait le fait constate, ce qu'un registre sert precisement
/// a empecher.
/// </summary>
public sealed class AnomalyTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Anomalies-Registre-2026!";

    [Fact]
    public async Task Corriger_et_cloturer_sont_deux_gestes_dates_et_nommes()
    {
        using var client = await ClientAsync();
        var anomaly = await DeclareAsync(client, await UnitAsync(), "Porte coupe-feu bloquée");

        Assert.Equal(AnomalyStatus.Declaree, anomaly.Status);
        Assert.False(string.IsNullOrWhiteSpace(anomaly.Reference));

        // CLOTURER AVANT D'AVOIR CORRIGE fermerait la ligne sans que rien n'ait ete fait.
        var premature = await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/closure",
            new CloseAnomalyRequest("C'est bon."),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, premature.StatusCode);

        var assigned = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/assignment",
            new AssignAnomalyRequest("Chef de maintenance"),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(AnomalyStatus.Affectee, assigned.Status);
        Assert.Equal("Chef de maintenance", assigned.Assignee);
        Assert.NotNull(assigned.AssignedAt);

        // « Corrige » sans dire QUOI ne permet ni de verifier, ni de retrouver la cause si le
        // defaut revient : le compte rendu est obligatoire.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/anomalies/{anomaly.Id}/correction",
                new CorrectAnomalyRequest("   "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var corrected = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/correction",
            new CorrectAnomalyRequest("Ferme-porte remplacé, essai de fermeture concluant."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(AnomalyStatus.Corrigee, corrected.Status);
        Assert.NotNull(corrected.CorrectedAt);
        Assert.False(string.IsNullOrWhiteSpace(corrected.CorrectedBy));

        var closed = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/closure",
            new CloseAnomalyRequest("Vérifié sur place le lendemain."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(AnomalyStatus.Cloturee, closed.Status);
        Assert.NotNull(closed.ClosedAt);

        // LES DEUX TRACES COEXISTENT : c'est exactement ce qu'un controleur regarde.
        Assert.Contains("Ferme-porte", closed.CorrectionNote);
        Assert.Contains("lendemain", closed.ClosureNote);
    }

    [Fact]
    public async Task Une_anomalie_ne_se_supprime_pas_elle_se_classe_sans_suite_avec_un_motif()
    {
        using var client = await ClientAsync();
        var anomaly = await DeclareAsync(client, await UnitAsync(), "Bruit signalé en chambre 214");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/anomalies/{anomaly.Id}/dismissal",
                new DismissAnomalyRequest(""),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var dismissed = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/dismissal",
            new DismissAnomalyRequest("Doublon de ANO déjà traitée la veille."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(AnomalyStatus.SansSuite, dismissed.Status);

        // Elle sort de la file courante SANS etre effacee : le fait constate reste lisible.
        var open = await Read<AnomalyReportResponse[]>(await client.GetAsync("/api/v1/anomalies"));
        Assert.DoesNotContain(open, current => current.Id == anomaly.Id);

        var all = await Read<AnomalyReportResponse[]>(
            await client.GetAsync("/api/v1/anomalies?includeClosed=true"));
        var kept = all.Single(current => current.Id == anomaly.Id);

        Assert.Contains("Doublon", kept.ClosureNote);

        // Et une anomalie fermee ne se reprend pas.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/anomalies/{anomaly.Id}/assignment",
                new AssignAnomalyRequest("Quelqu'un"),
                RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task Chaque_anomalie_recoit_un_numero_distinct_et_se_declare_en_retard_a_la_lecture()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var first = await DeclareAsync(client, unit, "Fuite sous l'évier");
        var second = await DeclareAsync(client, unit, "Éclairage de secours HS", dueOn: Today.AddDays(-3));

        // Le numero est ce par quoi on en parle : deux anomalies ne peuvent pas le partager.
        Assert.NotEqual(first.Reference, second.Reference);
        Assert.StartsWith("ANO-", first.Reference, StringComparison.Ordinal);

        // « En retard » se calcule contre la date du jour, jamais stocke.
        Assert.False(first.IsLate);
        Assert.True(second.IsLate);

        // Une echeance depassee sur une anomalie FERMEE n'est plus un retard : elle est traitee.
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{second.Id}/dismissal",
            new DismissAnomalyRequest("Remplacée dans le lot de maintenance du mois."),
            RaqmiApiFactory.JsonOptions));

        var all = await Read<AnomalyReportResponse[]>(
            await client.GetAsync("/api/v1/anomalies?includeClosed=true"));

        Assert.False(all.Single(current => current.Id == second.Id).IsLate);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<AnomalyReportResponse> DeclareAsync(
        HttpClient client,
        string unit,
        string title,
        DateOnly? dueOn = null) =>
        Read<AnomalyReportResponse>(client.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit,
                title,
                "Constaté ce matin lors de la ronde.",
                AnomalySource.Collaborateur,
                AnomalySeverity.Majeure,
                "Étage 2",
                dueOn),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "anomalie" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("A" + Guid.NewGuid().ToString("N")[..10], "Unité anomalies");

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
