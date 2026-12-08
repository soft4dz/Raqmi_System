using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Tests;

/// <summary>
/// Qualite et reclamations clients, joue en HTTP de bout en bout.
///
/// QUATRE GARANTIES, DANS L'ORDRE DE CE QUI COUTE LE PLUS CHER QUAND ON SE TROMPE.
///
/// 1. LES DEUX HORLOGES SONT DISTINCTES. Repondre et regler ne sont pas le meme geste ; le module
///    ne vaut rien s'il les confond, parce que c'est precisement le silence qui fait partir un
///    client, pas le delai de reparation.
/// 2. LA CAUSE EST OBLIGATOIRE POUR TRAITER, et une premiere reponse ne se reecrit pas. Sans la
///    premiere, l'analyse est vide ; sans la seconde, un delai se corrige apres coup.
/// 3. L'ANALYSE NE MENT PAS PAR OMISSION. Une reclamation sans reponse ne tire pas la moyenne vers
///    le bas : elle en est absente, et comptee a part.
/// 4. UNE RECLAMATION ALIMENTE LE JOURNAL DES ANOMALIES au lieu d'ouvrir un second registre - une
///    seule fois, et l'anomalie porte le numero de la reclamation d'ou elle vient.
/// </summary>
public sealed class CustomerComplaintTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Reclamations-Clients-2026!";

    [Fact]
    public async Task Repondre_et_regler_sont_deux_horloges_distinctes()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var complaint = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit,
                "Climatisation en panne",
                "Le client signale que la climatisation de la 214 ne refroidit pas depuis son arrivée.",
                ComplaintSource.Reception,
                ComplaintCategory.Equipement),
            RaqmiApiFactory.JsonOptions));

        // A la reception, le client attend : c'est l'etat que l'ecran met en avant.
        Assert.Equal(ComplaintStatus.Recue, complaint.Status);
        Assert.True(complaint.IsAwaitingFirstResponse);
        Assert.Null(complaint.FirstRespondedAt);
        Assert.StartsWith("REC-", complaint.Reference, StringComparison.Ordinal);

        var answered = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/response",
            new RespondComplaintRequest("Client rappelé, ventilateur d'appoint monté en attendant le technicien."),
            RaqmiApiFactory.JsonOptions));

        // ON A PARLE AU CLIENT, ON N'A RIEN REGLE. Les deux dates ne bougent pas ensemble.
        Assert.NotNull(answered.FirstRespondedAt);
        Assert.False(answered.IsAwaitingFirstResponse);
        Assert.Null(answered.ResolvedAt);
        Assert.Equal(ComplaintStatus.Recue, answered.Status);

        var resolved = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/resolution",
            new ResolveComplaintRequest(
                "Compresseur remplacé, chambre re-contrôlée.",
                ComplaintRootCause.DefautEquipement,
                GestureAmount: 4_000m),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(ComplaintStatus.Resolue, resolved.Status);
        Assert.NotNull(resolved.ResolvedAt);
        Assert.Equal(4_000m, resolved.GestureAmount);

        // LA PREMIERE REPONSE N'A PAS ETE ECRASEE par la resolution : c'est bien celle du rappel.
        Assert.Equal(answered.FirstRespondedAt, resolved.FirstRespondedAt);

        // Cloturer est un geste separe, et il ne s'exerce que sur une reclamation traitee.
        var closed = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/closure",
            new CloseComplaintRequest("Client recontacté le lendemain : plus de panne."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(ComplaintStatus.Cloturee, closed.Status);
        Assert.NotNull(closed.ClosedAt);
    }

    [Fact]
    public async Task La_cause_est_obligatoire_et_la_premiere_reponse_ne_se_reecrit_pas()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var complaint = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit,
                "Bruit nocturne",
                "Fête dans la chambre voisine jusqu'à deux heures du matin.",
                ComplaintSource.Telephone,
                ComplaintCategory.Bruit),
            RaqmiApiFactory.JsonOptions));

        // Une reponse vide n'est pas une reponse.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/complaints/{complaint.Id}/response",
                new RespondComplaintRequest("   "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/response",
            new RespondComplaintRequest("Client déplacé en 302 dans la nuit."),
            RaqmiApiFactory.JsonOptions));

        // ELLE NE SE REECRIT PAS : c'est une date de performance, et la corriger apres coup
        // reviendrait a effacer un delai reel.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/complaints/{complaint.Id}/response",
                new RespondComplaintRequest("Deuxième tentative de réécriture du délai."),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Une cloture avant traitement n'a rien a constater.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/complaints/{complaint.Id}/closure",
                new CloseComplaintRequest("On ferme, on verra bien."),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Et « sans suite » exige un motif : une reclamation ne s'efface pas, elle se classe en le
        // disant.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/complaints/{complaint.Id}/dismissal",
                new DismissComplaintRequest(""),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var dismissed = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/dismissal",
            new DismissComplaintRequest("Doublon de la réclamation reçue au standard le même soir."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(ComplaintStatus.SansSuite, dismissed.Status);

        // Elle reste lisible avec son motif : une reclamation effacee est une reclamation qui n'a
        // jamais existe, ce qu'aucun client n'accepterait.
        var kept = await Read<ComplaintResponse[]>(
            await client.GetAsync("/api/v1/complaints?includeClosed=true"));

        Assert.Contains(kept, row => row.Id == complaint.Id && row.ClosureNote is not null);
    }

    [Fact]
    public async Task L_analyse_ne_compte_pas_dans_le_delai_les_clients_sans_reponse()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);

        // L'ANALYSE EST MESUREE EN ECART, pas en absolu. Le jeton est celui d'un administrateur :
        // son perimetre est le groupe entier, donc les reclamations des autres tests de la classe
        // sont dans le meme total. L'ecart dit exactement ce qu'on veut prouver - ce que CES deux
        // reclamations ajoutent - et il le dit meme sur une base non vide.
        var before = await Read<ComplaintStatisticsResponse>(await client.GetAsync(
            $"/api/v1/complaints/statistics?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}"));

        // Une reclamation traitee, avec sa cause et son geste.
        var treated = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit, "Chambre non faite", "Chambre non nettoyée au retour du client.",
                ComplaintSource.Reception, ComplaintCategory.Proprete),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{treated.Id}/resolution",
            new ResolveComplaintRequest(
                "Chambre refaite dans l'heure, excuses présentées.",
                ComplaintRootCause.ProcedureNonSuivie,
                GestureAmount: 2_500m),
            RaqmiApiFactory.JsonOptions));

        // Une seconde a qui PERSONNE N'A REPONDU.
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit, "Facture illisible", "Le client ne comprend pas le détail de sa note.",
                ComplaintSource.Courriel, ComplaintCategory.Facturation),
            RaqmiApiFactory.JsonOptions));

        var after = await Read<ComplaintStatisticsResponse>(await client.GetAsync(
            $"/api/v1/complaints/statistics?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}"));

        Assert.Equal(2, after.Received - before.Received);

        // LE CLIENT SANS REPONSE EST COMPTE A PART, il ne disparait pas dans une moyenne.
        Assert.Equal(1, after.AwaitingFirstResponse - before.AwaitingFirstResponse);
        Assert.NotNull(after.AverageHoursToFirstResponse);

        // Le geste consenti est enregistre et totalise - c'est ce que les reclamations coutent.
        Assert.Equal(2_500m, after.GestureTotal - before.GestureTotal);

        // DEUX RECLAMATIONS RECUES, UNE SEULE LIGNE DE CAUSE GAGNEE. Celle qui n'est pas traitee
        // n'a pas de cause CONNUE, et la ranger sous « Autre » melangerait « on ne sait pas
        // encore » et « on sait, c'est autre chose ».
        Assert.Equal(
            1,
            after.ByRootCause.Sum(line => line.Count) - before.ByRootCause.Sum(line => line.Count));

        var cause = Assert.Single(after.ByRootCause, line => line.RootCause == ComplaintRootCause.ProcedureNonSuivie);
        Assert.Equal(
            2_500m,
            cause.GestureTotal - before.ByRootCause
                .Where(line => line.RootCause == ComplaintRootCause.ProcedureNonSuivie)
                .Sum(line => line.GestureTotal));

        // Les deux sujets, eux, sont bien la : le sujet est connu des la reception.
        Assert.Equal(
            2,
            after.ByCategory.Sum(line => line.Count) - before.ByCategory.Sum(line => line.Count));
    }

    [Fact]
    public async Task Une_reclamation_ouvre_une_anomalie_et_une_seule()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var complaint = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit, "Ascenseur bloqué", "Le client est resté coincé dix minutes entre deux étages.",
                ComplaintSource.Reception, ComplaintCategory.Equipement),
            RaqmiApiFactory.JsonOptions));

        var linked = await Read<ComplaintResponse>(await client.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/anomaly",
            new OpenComplaintAnomalyRequest(AnomalySeverity.Critique, "Ascenseur principal"),
            RaqmiApiFactory.JsonOptions));

        Assert.NotNull(linked.AnomalyReference);
        Assert.StartsWith("ANO-", linked.AnomalyReference, StringComparison.Ordinal);

        // L'ANOMALIE EXISTE VRAIMENT DANS LE REGISTRE 22.6, elle n'est pas une mention posee sur
        // la reclamation. Et elle porte le numero de la reclamation d'ou elle vient : en lisant le
        // registre des anomalies seul, on sait qu'un client attend derriere.
        var anomalies = await Read<AnomalyReportResponse[]>(await client.GetAsync("/api/v1/anomalies"));
        var anomaly = Assert.Single(anomalies, row => row.Reference == linked.AnomalyReference);

        Assert.Equal(AnomalySource.Client, anomaly.Source);
        Assert.Equal(AnomalySeverity.Critique, anomaly.Severity);
        Assert.Equal(complaint.Reference, anomaly.SourceReference);
        Assert.Equal(complaint.Title, anomaly.Title);

        // UNE SEULE : la seconde signifierait que le lien n'est pas fiable.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(
                $"/api/v1/complaints/{complaint.Id}/anomaly",
                new OpenComplaintAnomalyRequest(AnomalySeverity.Majeure),
                RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    // ------------------------------------------------------------------ Outils

    private async Task<HttpClient> ClientAsync()
    {
        var name = "qualite" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("Q" + Guid.NewGuid().ToString("N")[..10], "Unité qualité");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
