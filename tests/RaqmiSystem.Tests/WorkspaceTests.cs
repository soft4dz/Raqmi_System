using System.Net.Http.Json;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Tests;

/// <summary>
/// Mon espace (module 1.5), joue en HTTP de bout en bout.
///
/// TROIS GARANTIES, ET LA PREMIERE EST LA RAISON D'ETRE DU MODULE.
///
/// 1. CE QUI M'EST AFFECTE ARRIVE CHEZ MOI, depuis PLUSIEURS modules a la fois, regroupe par
///    personne alors que le produit range par objet. Sans ca, un porteur doit ouvrir quatre ecrans
///    pour savoir ce qu'on attend de lui.
/// 2. CE QUI EST AFFECTE A QUELQU'UN D'AUTRE N'Y ARRIVE PAS. C'est un ecran personnel, pas un
///    outil de surveillance : la route ne prend aucun parametre, et le regroupement se fait sur
///    l'appelant.
/// 3. LE FILTRE DE DROIT EST CELUI DES ALERTES. Quatre sources derriere une route : une source
///    dont l'appelant n'a pas la cle de lecture est retiree - lui montrer une tache qu'il ne peut
///    pas ouvrir serait pire que de ne rien montrer.
/// </summary>
public sealed class WorkspaceTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Mon-Espace-2026!";

    [Fact]
    public async Task Ce_qui_m_est_affecte_dans_deux_modules_arrive_dans_un_seul_ecran()
    {
        var porter = "porteur" + Guid.NewGuid().ToString("N")[..10];

        using var chief = await ClientAsync();
        using var mine = await ClientAsync(name: porter);
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await chief.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Extincteur périmé", "À remplacer avant le contrôle.",
                AnomalySource.Controle, AnomalySeverity.Majeure,
                DueOn: DateOnly.FromDateTime(DateTime.UtcNow.Date).AddDays(-2)),
            RaqmiApiFactory.JsonOptions));

        var complaint = await Read<ComplaintResponse>(await chief.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit, "Wifi inutilisable", "Le client ne parvient pas à se connecter depuis son arrivée.",
                ComplaintSource.Reception, ComplaintCategory.Equipement),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/assignment",
            new AssignAnomalyRequest(porter), RaqmiApiFactory.JsonOptions));

        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/assignment",
            new AssignComplaintRequest(porter), RaqmiApiFactory.JsonOptions));

        var workspace = await Workspace(mine);

        // DEUX MODULES, UN SEUL ECRAN. C'est tout ce que ce module apporte, et c'est suffisant.
        Assert.Contains(workspace.Tasks, task =>
            task.Kind == WorkspaceTaskKind.Anomaly && task.Reference == anomaly.Reference);
        Assert.Contains(workspace.Tasks, task =>
            task.Kind == WorkspaceTaskKind.Complaint && task.Reference == complaint.Reference);

        // L'ANOMALIE EST EN RETARD (échéance avant-hier) et passe en tête : c'est l'ordre dans
        // lequel on attaque une journée, pas l'ordre des modules.
        Assert.Equal(
            WorkspaceTaskKind.Anomaly,
            workspace.Tasks.First(task => task.Reference == anomaly.Reference).Kind);
        Assert.True(workspace.Tasks[0].IsLate);
        Assert.True(workspace.LateTaskCount >= 1);

        // La réclamation sans première réponse est signalée urgente SANS avoir d'échéance : ce
        // module n'en a pas, et l'attente EST l'urgence.
        var waiting = workspace.Tasks.Single(task => task.Reference == complaint.Reference);
        Assert.Null(waiting.DueOn);
        Assert.True(waiting.IsLate);

        // Chaque tâche mène à son écran d'origine : cet écran regroupe, il ne remplace pas.
        Assert.Equal(40, workspace.Tasks.Single(task => task.Reference == anomaly.Reference).TabIndex);
        Assert.Equal(46, waiting.TabIndex);

        // Et le profil dit qui je suis et ce que je peux voir — un exploitant qui ne comprend pas
        // pourquoi une chambre lui échappe doit pouvoir lire son périmètre quelque part.
        Assert.Equal(porter, workspace.Profile.UserName);
        Assert.NotEmpty(workspace.Profile.Roles);
        Assert.False(string.IsNullOrWhiteSpace(workspace.Profile.UnitScope));
    }

    [Fact]
    public async Task Ce_qui_est_affecte_a_quelqu_un_d_autre_n_arrive_pas_chez_moi()
    {
        var porter = "porteur" + Guid.NewGuid().ToString("N")[..10];

        using var chief = await ClientAsync();
        using var stranger = await ClientAsync();
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await chief.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Porte coupe-feu bloquée", "Elle ne se referme plus seule.",
                AnomalySource.Controle, AnomalySeverity.Critique),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/assignment",
            new AssignAnomalyRequest(porter), RaqmiApiFactory.JsonOptions));

        // LA ROUTE NE PREND AUCUN PARAMETRE : on ne peut pas demander l'espace d'un autre. Et celui
        // qui a affecté ne la voit pas non plus dans SES tâches - elle n'est pas à lui.
        Assert.DoesNotContain((await Workspace(stranger)).Tasks, task => task.Reference == anomaly.Reference);
        Assert.DoesNotContain((await Workspace(chief)).Tasks, task => task.Reference == anomaly.Reference);
    }

    [Fact]
    public async Task Une_source_dont_je_n_ai_pas_la_cle_de_lecture_est_retiree()
    {
        var porter = "lecteur" + Guid.NewGuid().ToString("N")[..10];

        using var chief = await ClientAsync();
        using var reader = await ClientAsync(RoleCatalog.Reader, porter);
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await chief.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Éclairage de secours", "Deux blocs hors service.",
                AnomalySource.Controle, AnomalySeverity.Majeure),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/assignment",
            new AssignAnomalyRequest(porter), RaqmiApiFactory.JsonOptions));

        // L'ANOMALIE LUI EST BIEN AFFECTEE, mais le profil « lecture seule » n'a pas
        // quality.anomaly.read : la source entière est retirée. Lui montrer une tâche qu'il ne peut
        // pas ouvrir serait pire que de ne rien lui montrer — il la verrait sans jamais pouvoir agir.
        var workspace = await Workspace(reader);

        Assert.DoesNotContain(workspace.Tasks, task => task.Reference == anomaly.Reference);
        Assert.DoesNotContain(workspace.Tasks, task => task.Kind == WorkspaceTaskKind.Anomaly);

        // Son espace lui répond quand même : le profil et l'activité ne dépendent d'aucun module.
        Assert.Equal(porter, workspace.Profile.UserName);
    }

    // ------------------------------------------------------------------ Outils

    private static async Task<MyWorkspaceResponse> Workspace(HttpClient client) =>
        await Read<MyWorkspaceResponse>(await client.GetAsync("/api/v1/workspace/me"));

    private async Task<HttpClient> ClientAsync(string role = RoleCatalog.SystemAdministrator, string? name = null)
    {
        var login = name ?? "espace" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(login, login + "@example.com", login, Password, role);

        return await factory.CreateAuthenticatedClientAsync(login, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("E" + Guid.NewGuid().ToString("N")[..10], "Unité espace");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
