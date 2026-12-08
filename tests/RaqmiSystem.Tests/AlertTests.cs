using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Tests;

/// <summary>
/// Alertes et notifications (module 25.2), jouees en HTTP de bout en bout.
///
/// CINQ GARANTIES, DANS L'ORDRE DE CE QUI COUTE LE PLUS CHER QUAND ON SE TROMPE.
///
/// 1. UNE ALERTE DISPARAIT QUAND SA CAUSE DISPARAIT. C'est LA propriete qui justifie de calculer
///    les alertes au lieu de les stocker : aucune tache de fond n'existe dans ce produit pour
///    faire le menage, donc une alerte stockee resterait affichee apres la cloture de l'anomalie
///    qu'elle annonce - et une boite qui ment cesse d'etre lue.
/// 2. LA BOITE N'EST PAS UNE FENETRE SUR TOUT LE PRODUIT. Elle agrege sept sources derriere UNE
///    route : sans filtre par module, elle contournerait sept politiques d'autorisation d'un coup.
/// 3. L'ECARTEMENT SURVIT AU RECALCUL. Sans cle stable, il serait perdu au premier recalcul et la
///    meme alerte reviendrait indefiniment.
/// 4. LA NOTIFICATION ARRIVE A LA PERSONNE AFFECTEE, et a elle seule. C'est la phrase
///    « l'affectation se dit de vive voix » que ce module efface.
/// 5. ON NE TOUCHE PAS A LA BOITE D'UN AUTRE.
/// </summary>
public sealed class AlertTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Alertes-Notifications-2026!";

    [Fact]
    public async Task Une_alerte_d_echeance_disparait_quand_sa_cause_disparait()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // Echeance demain : dans la fenetre de prevenance par defaut des anomalies (3 jours).
        var anomaly = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Chaudière en défaut", "Le brûleur se met en sécurité toutes les nuits.",
                AnomalySource.Maintenance, AnomalySeverity.Majeure,
                DueOn: DateOnly.FromDateTime(DateTime.UtcNow.Date).AddDays(1)),
            RaqmiApiFactory.JsonOptions));

        var inbox = await Inbox(client);
        var alert = Assert.Single(inbox.Alerts, row => row.SourceReference == anomaly.Reference);

        Assert.Equal(AlertSourceKind.Anomaly, alert.SourceKind);
        Assert.Equal(AlertSeverity.Attention, alert.Severity);
        Assert.Equal(1, alert.DaysRemaining);

        // L'alerte MENE QUELQUE PART : sans l'onglet, elle dit qu'il y a un problème sans dire où.
        Assert.Equal(40, alert.TabIndex);

        // On traite puis on clôture l'anomalie.
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/correction",
            new CorrectAnomalyRequest("Électrovanne remplacée."), RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/closure",
            new CloseAnomalyRequest("Deux nuits sans incident."), RaqmiApiFactory.JsonOptions));

        // ET L'ALERTE A DISPARU D'ELLE-MEME. Personne n'a rien efface : elle etait calculee, et sa
        // cause n'existe plus.
        var after = await Inbox(client);
        Assert.DoesNotContain(after.Alerts, row => row.SourceReference == anomaly.Reference);
    }

    [Fact]
    public async Task La_boite_ne_montre_pas_les_alertes_des_modules_qu_on_ne_peut_pas_lire()
    {
        using var admin = await ClientAsync();
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await admin.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Ascenseur à réviser", "Révision annuelle à programmer.",
                AnomalySource.Maintenance, AnomalySeverity.Mineure,
                DueOn: DateOnly.FromDateTime(DateTime.UtcNow.Date)),
            RaqmiApiFactory.JsonOptions));

        // L'administrateur la voit.
        Assert.Contains((await Inbox(admin)).Alerts, row => row.SourceReference == anomaly.Reference);

        // UN PROFIL « LECTURE SEULE » OUVRE SA BOITE - il a la clé - MAIS N'A PAS le droit de lire
        // les anomalies. La boîte agrège sept sources derrière une seule route : sans ce filtre,
        // elle contournerait sept politiques d'autorisation d'un coup.
        using var reader = await ClientAsync(RoleCatalog.Reader);
        var restricted = await Inbox(reader);

        Assert.DoesNotContain(restricted.Alerts, row => row.SourceReference == anomaly.Reference);
        Assert.DoesNotContain(restricted.Alerts, row => row.SourceKind == AlertSourceKind.Anomaly);
    }

    [Fact]
    public async Task Un_ecartement_survit_au_recalcul_et_se_defait()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Joint de fenêtre", "À reprendre avant l'hiver.",
                AnomalySource.Controle, AnomalySeverity.Mineure,
                DueOn: DateOnly.FromDateTime(DateTime.UtcNow.Date).AddDays(2)),
            RaqmiApiFactory.JsonOptions));

        var alert = Assert.Single((await Inbox(client)).Alerts, row => row.SourceReference == anomaly.Reference);

        // LA CLE NE CONTIENT NI DATE NI NOMBRE DE JOURS : sans ça, l'écartement serait perdu dès le
        // lendemain, quand le libellé passe de « dans 2 jours » à « demain ».
        Assert.DoesNotContain(DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), alert.Key);

        var afterDismiss = await Read<AlertInboxResponse>(await client.PostAsJsonAsync(
            "/api/v1/alerts/dismissals", new DismissAlertRequest(alert.Key), RaqmiApiFactory.JsonOptions));

        Assert.DoesNotContain(afterDismiss.Alerts, row => row.Key == alert.Key);

        // Elle reste absente au recalcul suivant - c'est tout l'intérêt.
        Assert.DoesNotContain((await Inbox(client)).Alerts, row => row.Key == alert.Key);

        // Mais elle est retrouvable quand on la demande.
        Assert.Contains((await Inbox(client, includeDismissed: true)).Alerts, row => row.Key == alert.Key);

        // UN REPORT DANS LE PASSE EST REFUSE : l'alerte reviendrait aussitôt, et l'opérateur
        // croirait avoir agi.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/v1/alerts/dismissals",
                new DismissAlertRequest(alert.Key, DateOnly.FromDateTime(DateTime.UtcNow.Date).AddDays(-1)),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var restored = await Read<AlertInboxResponse>(await client.PostAsJsonAsync(
            "/api/v1/alerts/restorations", new DismissAlertRequest(alert.Key), RaqmiApiFactory.JsonOptions));

        Assert.Contains(restored.Alerts, row => row.Key == alert.Key);
    }

    [Fact]
    public async Task La_personne_affectee_est_prevenue_et_elle_seule()
    {
        var porter = "porteur" + Guid.NewGuid().ToString("N")[..10];

        using var chief = await ClientAsync();
        using var assignee = await ClientAsync(name: porter);
        var unit = await UnitAsync();

        var complaint = await Read<ComplaintResponse>(await chief.PostAsJsonAsync(
            "/api/v1/complaints",
            new CreateComplaintRequest(
                unit, "Chambre bruyante", "Climatisation très sonore la nuit.",
                ComplaintSource.Reception, ComplaintCategory.Bruit),
            RaqmiApiFactory.JsonOptions));

        // AVANT LE MODULE 25.2, CETTE AFFECTATION NE PREVENAIT PERSONNE : la fiche du module 18
        // disait « l'affectation se dit de vive voix ».
        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/complaints/{complaint.Id}/assignment",
            new AssignComplaintRequest(porter), RaqmiApiFactory.JsonOptions));

        var inbox = await Inbox(assignee);
        var notification = Assert.Single(
            inbox.Notifications, row => row.SourceReference == complaint.Reference);

        Assert.Equal(porter, notification.Recipient);
        Assert.Null(notification.ReadAt);
        Assert.Equal(1, inbox.UnreadCount);

        // SANS PREMIERE REPONSE, C'EST URGENT : ce client attend encore qu'on le rappelle.
        Assert.Equal(AlertSeverity.Urgent, notification.Severity);
        Assert.Contains("première réponse", notification.Body, StringComparison.OrdinalIgnoreCase);

        // CELUI QUI AFFECTE NE SE NOTIFIE PAS LUI-MEME : sa boîte resterait pleine de ses propres
        // actions, et lui seul.
        Assert.DoesNotContain(
            (await Inbox(chief)).Notifications, row => row.SourceReference == complaint.Reference);

        var read = await Read<NotificationResponse>(await assignee.PostAsync(
            $"/api/v1/alerts/notifications/{notification.Id}/read", content: null));

        Assert.NotNull(read.ReadAt);
        Assert.Equal(0, (await Inbox(assignee)).UnreadCount);
    }

    [Fact]
    public async Task On_ne_marque_pas_lue_la_notification_de_quelqu_un_d_autre()
    {
        var porter = "porteur" + Guid.NewGuid().ToString("N")[..10];

        using var chief = await ClientAsync();
        using var assignee = await ClientAsync(name: porter);
        using var stranger = await ClientAsync();
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await chief.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Fuite sous l'évier", "Réparation à programmer.",
                AnomalySource.Collaborateur, AnomalySeverity.Majeure),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await chief.PostAsJsonAsync(
            $"/api/v1/anomalies/{anomaly.Id}/assignment",
            new AssignAnomalyRequest(porter), RaqmiApiFactory.JsonOptions));

        var notification = Assert.Single(
            (await Inbox(assignee)).Notifications, row => row.SourceReference == anomaly.Reference);

        // UN INCONNU NE PEUT PAS FAIRE DISPARAITRE L'ALERTE D'UN AUTRE. Sans ce contrôle, un
        // identifiant deviné suffirait à vider la boîte de quelqu'un.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.PostAsync(
                $"/api/v1/alerts/notifications/{notification.Id}/read", content: null)).StatusCode);

        // Et elle est toujours là, non lue, chez son destinataire.
        Assert.Null(Assert.Single(
            (await Inbox(assignee)).Notifications, row => row.Id == notification.Id).ReadAt);
    }

    // ------------------------------------------------------------------ Outils

    private static async Task<AlertInboxResponse> Inbox(HttpClient client, bool includeDismissed = false) =>
        await Read<AlertInboxResponse>(await client.GetAsync(
            $"/api/v1/alerts?includeDismissed={includeDismissed.ToString().ToLowerInvariant()}&includeRead=true"));

    private async Task<HttpClient> ClientAsync(string role = RoleCatalog.SystemAdministrator, string? name = null)
    {
        var login = name ?? "alerte" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(login, login + "@example.com", login, Password, role);

        return await factory.CreateAuthenticatedClientAsync(login, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("A" + Guid.NewGuid().ToString("N")[..10], "Unité alertes");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
