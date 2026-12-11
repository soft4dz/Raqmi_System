using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Audit;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Mon agenda (module 1.11) de bout en bout : routage, liaison JSON et authentification JWT réels
/// (<see cref="RaqmiApiFactory"/>), base SQLite en mémoire. Chaque test crée ses comptes.
///
/// Ce qui compte : un événement n'est lu, modifié et supprimé que par son auteur - un
/// administrateur non plus ; la période lue est bornée ; les échéances de l'ERP ne passent que
/// si le compte peut lire leur module ET leur unité ; et un rappel dû apparaît, calculé à la
/// lecture, dans le compteur et dans « Mes alertes ».
/// </summary>
public sealed class AgendaEndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Mon-Agenda-Passphrase-42!";

    private const string Route = "/api/v1/workspace/agenda";

    private static readonly TimeSpan Algiers = TimeSpan.FromHours(1);

    [Fact]
    public async Task Un_evenement_n_appartient_qu_a_son_auteur_administrateur_compris()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var colleague = await AccountAsync(RoleCatalog.Reader);
        var administrator = await AccountAsync(RoleCatalog.SystemAdministrator);

        var day = BusinessClock.Today().AddDays(3);
        var created = await CreateAsync(author, Timed("Rendez-vous banque", day, 9, 10, location: "Agence centre"));

        Assert.Equal("Rendez-vous banque", created.Title);
        Assert.Equal(day, created.FirstDay);
        Assert.Equal(day, created.LastDay);
        Assert.Equal(Algiers, created.StartsAt.Offset);

        var mine = await GetAsync(author, day, day);
        Assert.Contains(mine.Events, calendarEvent => calendarEvent.Id == created.Id);

        // Ni un collègue ni un administrateur ne le voient, ne le modifient ou ne le suppriment.
        foreach (var other in new[] { colleague, administrator })
        {
            var theirs = await GetAsync(other, day, day);
            Assert.DoesNotContain(theirs.Events, calendarEvent => calendarEvent.Id == created.Id);

            Assert.Equal(HttpStatusCode.NotFound, (await other.Client.PutAsJsonAsync(
                $"{Route}/events/{created.Id}", Timed("Piraté", day, 9, 10), RaqmiApiFactory.JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.Client.DeleteAsync($"{Route}/events/{created.Id}")).StatusCode);
        }

        var unchanged = Assert.Single((await GetAsync(author, day, day)).Events, calendarEvent => calendarEvent.Id == created.Id);
        Assert.Equal("Rendez-vous banque", unchanged.Title);
    }

    [Fact]
    public async Task L_auteur_modifie_puis_supprime_et_le_journal_ne_garde_ni_titre_ni_note()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var day = BusinessClock.Today().AddDays(5);

        var created = await CreateAsync(author, Timed("Dentiste confidentiel", day, 14, 15, note: "Note privée"));

        var updateResponse = await author.Client.PutAsJsonAsync(
            $"{Route}/events/{created.Id}", Timed("Dentiste déplacé", day.AddDays(1), 16, 17, note: "Autre note"), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = (await updateResponse.Content.ReadFromJsonAsync<CalendarEventResponse>(RaqmiApiFactory.JsonOptions))!;
        Assert.Equal("Dentiste déplacé", updated.Title);
        Assert.Equal(day.AddDays(1), updated.FirstDay);
        Assert.NotNull(updated.UpdatedAt);

        var deleteResponse = await author.Client.DeleteAsync($"{Route}/events/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await author.Client.DeleteAsync($"{Route}/events/{created.Id}")).StatusCode);
        Assert.Empty((await GetAsync(author, day, day.AddDays(1))).Events);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
        var entries = await db.Set<AuditLog>().AsNoTracking()
            .Where(entry => entry.EntityId == created.Id.ToString())
            .ToListAsync();

        Assert.Equal(
            ["agenda.event.created", "agenda.event.deleted", "agenda.event.updated"],
            entries.Select(entry => entry.Action).Order(StringComparer.Ordinal));
        Assert.All(entries, entry =>
        {
            Assert.Equal("workspace.calendar_events", entry.EntityName);
            Assert.Equal(author.Id, entry.UserId);
            Assert.DoesNotContain("Dentiste", entry.DetailsJson ?? string.Empty);
            Assert.DoesNotContain("note", entry.DetailsJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Une_journee_entiere_ne_garde_que_ses_dates()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var first = BusinessClock.Today().AddDays(10);
        var last = first.AddDays(2);

        // Les heures envoyées sont ignorées : du premier au dernier jour, inclus.
        var created = await CreateAsync(author, new CalendarEventRequest(
            "Salon du tourisme",
            new DateTimeOffset(first.ToDateTime(new TimeOnly(15, 30)), Algiers),
            new DateTimeOffset(last.ToDateTime(new TimeOnly(8, 0)), Algiers),
            IsAllDay: true));

        Assert.True(created.IsAllDay);
        Assert.Equal(first, created.FirstDay);
        Assert.Equal(last, created.LastDay);
        Assert.Equal(new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), Algiers), created.StartsAt);
        Assert.Equal(new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), Algiers), created.EndsAt);

        // L'événement se lit sur chacun de ses jours, et pas le lendemain du dernier.
        Assert.Contains((await GetAsync(author, last, last)).Events, calendarEvent => calendarEvent.Id == created.Id);
        Assert.DoesNotContain((await GetAsync(author, last.AddDays(1), last.AddDays(1))).Events, calendarEvent => calendarEvent.Id == created.Id);
    }

    [Fact]
    public async Task Les_saisies_invalides_repondent_400()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var day = BusinessClock.Today().AddDays(2);

        async Task<HttpStatusCode> Post(CalendarEventRequest request) =>
            (await author.Client.PostAsJsonAsync($"{Route}/events", request, RaqmiApiFactory.JsonOptions)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Post(Timed("  ", day, 9, 10)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Timed("À l'envers", day, 11, 10)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Timed("Rappel négatif", day, 9, 10) with { ReminderMinutesBefore = -5 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Timed("Rappel lointain", day, 9, 10) with { ReminderMinutesBefore = 20161 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Timed("Trop long", day, 9, 10) with
        {
            EndsAt = new DateTimeOffset(day.AddDays(40).ToDateTime(new TimeOnly(10, 0)), Algiers)
        }));

        Assert.Empty((await GetAsync(author, day, day)).Events);
    }

    [Fact]
    public async Task La_periode_lue_est_obligatoire_ordonnee_et_bornee()
    {
        var reader = await AccountAsync(RoleCatalog.Reader);
        var today = BusinessClock.Today();

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Client.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Client.GetAsync($"{Route}?from={today:yyyy-MM-dd}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Client.GetAsync(
            $"{Route}?from={today:yyyy-MM-dd}&to={today.AddDays(-1):yyyy-MM-dd}")).StatusCode);

        // 93 jours bornes comprises passent, 94 non.
        Assert.Equal(HttpStatusCode.OK, (await reader.Client.GetAsync(
            $"{Route}?from={today:yyyy-MM-dd}&to={today.AddDays(AgendaLimits.MaxRangeDays - 1):yyyy-MM-dd}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Client.GetAsync(
            $"{Route}?from={today:yyyy-MM-dd}&to={today.AddDays(AgendaLimits.MaxRangeDays):yyyy-MM-dd}")).StatusCode);

        var agenda = await GetAsync(reader, today, today);
        Assert.Equal(today, agenda.Today);
        Assert.Equal(today, agenda.From);
        Assert.Equal(today, agenda.To);
    }

    [Fact]
    public async Task Chaque_source_d_echeances_suit_la_permission_de_son_module()
    {
        var reader = await AccountAsync(RoleCatalog.Reader);
        var hr = await AccountAsync(RoleCatalog.HrManager);
        var administrator = await AccountAsync(RoleCatalog.SystemAdministrator);

        var unit = await factory.CreateHotelUnitAsync("AG" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Unité agenda");
        var day = BusinessClock.Today().AddDays(4);

        // La même anomalie, confiée tour à tour : seule la lecture du journal des anomalies la montre.
        var forReader = await AnomalyAsync(unit, reader.UserName, day);
        var forAdministrator = await AnomalyAsync(unit, administrator.UserName, day);

        var readerAgenda = await GetAsync(reader, day, day);
        Assert.DoesNotContain(readerAgenda.Deadlines, deadline => deadline.SourceId == forReader);
        Assert.DoesNotContain(AgendaSourceKind.Anomaly, readerAgenda.VisibleSources);
        Assert.Contains(AgendaSourceKind.Personal, readerAgenda.VisibleSources);
        Assert.Contains(AgendaSourceKind.MiceEvent, readerAgenda.VisibleSources);
        Assert.DoesNotContain(AgendaSourceKind.Absence, readerAgenda.VisibleSources);

        var hrAgenda = await GetAsync(hr, day, day);
        Assert.Contains(AgendaSourceKind.Absence, hrAgenda.VisibleSources);
        Assert.Contains(AgendaSourceKind.FixedTermContractEnd, hrAgenda.VisibleSources);
        Assert.DoesNotContain(AgendaSourceKind.Anomaly, hrAgenda.VisibleSources);
        Assert.DoesNotContain(AgendaSourceKind.SupplierInvoice, hrAgenda.VisibleSources);

        var administratorAgenda = await GetAsync(administrator, day, day);
        Assert.Equal(Enum.GetValues<AgendaSourceKind>().Order(), administratorAgenda.VisibleSources.Order());

        // Confiée à l'appelant, et à lui seul : celle du lecteur ne s'affiche pas chez l'administrateur.
        var mine = Assert.Single(administratorAgenda.Deadlines, deadline => deadline.SourceId == forAdministrator);
        Assert.DoesNotContain(administratorAgenda.Deadlines, deadline => deadline.SourceId == forReader);
        Assert.Equal(AgendaSourceKind.Anomaly, mine.Source);
        Assert.Equal(40, mine.TabIndex);
        Assert.Equal(day, mine.Day);
        Assert.False(mine.IsLate);

        // Hors de la période, rien.
        Assert.DoesNotContain(
            (await GetAsync(administrator, day.AddDays(1), day.AddDays(2))).Deadlines,
            deadline => deadline.SourceId == forAdministrator);
    }

    [Fact]
    public async Task Les_echeances_suivent_le_perimetre_d_unites()
    {
        var visibleUnit = await factory.CreateHotelUnitAsync("AV" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Unité visible");
        var hiddenUnit = await factory.CreateHotelUnitAsync("AH" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Unité cachée");

        var restricted = await AccountAsync([visibleUnit], RoleCatalog.SystemAdministrator);
        var day = BusinessClock.Today().AddDays(6);

        var inScope = await AnomalyAsync(visibleUnit, restricted.UserName, day);
        var outOfScope = await AnomalyAsync(hiddenUnit, restricted.UserName, day);

        var (textId, groupWide, hiddenDeadline) = await ComplianceAsync(hiddenUnit, day);
        Assert.NotEqual(Guid.Empty, textId);

        var agenda = await GetAsync(restricted, day, day);

        Assert.Contains(agenda.Deadlines, deadline => deadline.SourceId == inScope);
        Assert.DoesNotContain(agenda.Deadlines, deadline => deadline.SourceId == outOfScope);

        // Une échéance de tout le groupe (sans unité) se voit ; celle d'une autre unité non.
        var compliance = Assert.Single(agenda.Deadlines, deadline => deadline.SourceId == groupWide);
        Assert.Equal(AgendaSourceKind.ComplianceDeadline, compliance.Source);
        Assert.Equal(36, compliance.TabIndex);
        Assert.DoesNotContain(agenda.Deadlines, deadline => deadline.SourceId == hiddenDeadline);
    }

    [Fact]
    public async Task Un_rappel_du_apparait_dans_le_compteur_et_dans_mes_alertes()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var colleague = await AccountAsync(RoleCatalog.Reader);

        var now = BusinessClock.Now();

        // Dans vingt minutes, rappel trente minutes avant : dû maintenant.
        var due = await CreateAsync(author, new CalendarEventRequest(
            "Point fournisseur", now.AddMinutes(20), now.AddMinutes(50), false, "Bureau 2", null, 30));

        // Dans trois heures, rappel quinze minutes avant : pas encore.
        var later = await CreateAsync(author, new CalendarEventRequest(
            "Réunion du soir", now.AddHours(3), now.AddHours(4), false, null, null, 15));

        // Sans rappel : jamais.
        await CreateAsync(author, new CalendarEventRequest("Sans rappel", now.AddMinutes(5), now.AddMinutes(30), false));

        Assert.True(due.IsReminderDue);
        Assert.False(later.IsReminderDue);

        var count = await author.Client.GetFromJsonAsync<AgendaReminderCountResponse>($"{Route}/reminders/due-count", RaqmiApiFactory.JsonOptions);
        Assert.Equal(1, count!.DueReminders);

        var inbox = await author.Client.GetFromJsonAsync<AlertInboxResponse>("/api/v1/alerts", RaqmiApiFactory.JsonOptions);
        var reminder = Assert.Single(inbox!.Alerts, alert => alert.SourceKind == AlertSourceKind.Agenda);
        Assert.Equal(due.Id, reminder.SourceId);
        Assert.Equal(59, reminder.TabIndex);
        Assert.Equal(AlertSeverity.Attention, reminder.Severity);
        Assert.Contains("Point fournisseur", reminder.Title);
        Assert.Contains("Bureau 2", reminder.Detail);

        // Le rappel d'un autre n'apparaît nulle part chez son collègue.
        var theirs = await colleague.Client.GetFromJsonAsync<AlertInboxResponse>("/api/v1/alerts", RaqmiApiFactory.JsonOptions);
        Assert.DoesNotContain(theirs!.Alerts, alert => alert.SourceKind == AlertSourceKind.Agenda);
        Assert.Equal(0, (await colleague.Client.GetFromJsonAsync<AgendaReminderCountResponse>(
            $"{Route}/reminders/due-count", RaqmiApiFactory.JsonOptions))!.DueReminders);

        // Écarté, il disparaît ; déplacé, il revient (la clé porte le début).
        var dismissed = await author.Client.PostAsJsonAsync("/api/v1/alerts/dismissals", new DismissAlertRequest(reminder.Key), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, dismissed.StatusCode);

        var afterDismiss = await author.Client.GetFromJsonAsync<AlertInboxResponse>("/api/v1/alerts", RaqmiApiFactory.JsonOptions);
        Assert.DoesNotContain(afterDismiss!.Alerts, alert => alert.SourceKind == AlertSourceKind.Agenda);

        var moved = await author.Client.PutAsJsonAsync($"{Route}/events/{due.Id}", new CalendarEventRequest(
            "Point fournisseur", now.AddMinutes(25), now.AddMinutes(55), false, "Bureau 2", null, 30), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);

        var afterMove = await author.Client.GetFromJsonAsync<AlertInboxResponse>("/api/v1/alerts", RaqmiApiFactory.JsonOptions);
        Assert.Single(afterMove!.Alerts, alert => alert.SourceKind == AlertSourceKind.Agenda);

        // Les rappels d'agenda ne sont pas un réglage du groupe.
        var preferences = await author.Client.GetFromJsonAsync<AlertPreferenceResponse[]>("/api/v1/alerts/preferences", RaqmiApiFactory.JsonOptions);
        Assert.DoesNotContain(preferences!, preference => preference.SourceKind == AlertSourceKind.Agenda);
    }

    [Fact]
    public async Task Sans_jeton_les_routes_repondent_401()
    {
        using var anonymous = factory.CreateClient();
        var today = BusinessClock.Today();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Route}?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Route}/reminders/due-count")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(
            $"{Route}/events", Timed("x", today, 9, 10), RaqmiApiFactory.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"{Route}/events/{Guid.NewGuid()}")).StatusCode);
    }

    // ------------------------------------------------------------------ outils

    private sealed record Account(Guid Id, string UserName, HttpClient Client);

    private Task<Account> AccountAsync(string roleName) => AccountAsync([], roleName);

    /// <summary>Un compte d'un rôle, restreint aux unités données (aucune : périmètre global).</summary>
    private async Task<Account> AccountAsync(string[] unitCodes, string roleName)
    {
        var login = "agd" + Guid.NewGuid().ToString("N")[..12];

        var userId = await factory.CreateUserAsync(login, login + "@example.com", "Compte " + login, Password, roleName);

        // Le périmètre est lu à la connexion : il se pose AVANT d'ouvrir la session.
        if (unitCodes.Length > 0)
        {
            await factory.SetUserUnitsAsync(userId, null, unitCodes);
        }

        return new Account(userId, login, await factory.CreateAuthenticatedClientAsync(login, Password));
    }

    private static CalendarEventRequest Timed(
        string title,
        DateOnly day,
        int startHour,
        int endHour,
        string? location = null,
        string? note = null) =>
        new(
            title,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(startHour, 0)), Algiers),
            new DateTimeOffset(day.ToDateTime(new TimeOnly(endHour, 0)), Algiers),
            false,
            location,
            note);

    private static async Task<CalendarEventResponse> CreateAsync(Account account, CalendarEventRequest request)
    {
        var response = await account.Client.PostAsJsonAsync($"{Route}/events", request, RaqmiApiFactory.JsonOptions);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<CalendarEventResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task<AgendaResponse> GetAsync(Account account, DateOnly from, DateOnly to)
    {
        var response = await account.Client.GetAsync($"{Route}?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<AgendaResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private async Task<Guid> AnomalyAsync(string unitCode, string assignee, DateOnly dueOn)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        var anomaly = new AnomalyReport(
            unitCode,
            "ANO-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            "Fuite en chambre 204",
            "Le robinet goutte.",
            AnomalySource.Collaborateur,
            AnomalySeverity.Mineure,
            "Chambre 204",
            dueOn,
            null,
            DateTimeOffset.UtcNow,
            "tests");
        anomaly.Assign(assignee, DateTimeOffset.UtcNow);

        db.Add(anomaly);
        await db.SaveChangesAsync();
        return anomaly.Id;
    }

    /// <summary>Un texte suivi, une échéance de tout le groupe et une échéance d'une unité.</summary>
    private async Task<(Guid TextId, Guid GroupWide, Guid UnitBound)> ComplianceAsync(string unitCode, DateOnly dueOn)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        var text = new RegulatoryText(
            "DEC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            "Décret sur la sécurité incendie",
            "JORA",
            new DateOnly(2026, 1, 1),
            null,
            null);
        db.Add(text);
        await db.SaveChangesAsync();

        var groupWide = new ComplianceDeadline(text.Id, null, "Afficher les consignes", dueOn, "Direction");
        var unitBound = new ComplianceDeadline(text.Id, unitCode, "Vérifier les extincteurs", dueOn, "Maintenance");
        db.AddRange(groupWide, unitBound);
        await db.SaveChangesAsync();

        return (text.Id, groupWide.Id, unitBound.Id);
    }
}
