using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// « Mes préférences » (module 1.7) de bout en bout : routage, liaison JSON et authentification
/// JWT réels (<see cref="RaqmiApiFactory"/>), base SQLite en mémoire.
///
/// Ce qui est vérifié à chaque fois, c'est que le serveur ne laisse choisir QUE ce que le compte
/// peut réellement utiliser (écran permis, unité du périmètre), et qu'une préférence devenue
/// impossible cesse de s'appliquer sans disparaître.
/// </summary>
public sealed class AccountPreferencesEndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Mes-Preferences-Passphrase-42!";

    private const string Route = "/api/v1/account/preferences";

    private static readonly string SecurityScreenKey = PrimaryScreenKey(54);

    private static readonly string AnomaliesScreenKey = PrimaryScreenKey(40);

    [Fact]
    public async Task Un_compte_neuf_n_a_aucune_preference_et_recoit_les_choix_permis()
    {
        var unit = await UnitAsync();
        using var client = await ClientAsync();

        var preferences = await GetAsync(client);

        Assert.Null(preferences.HomeScreenKey);
        Assert.Null(preferences.HomeTabIndex);
        Assert.False(preferences.HomeScreenUnavailable);
        Assert.Null(preferences.DefaultUnitCode);
        Assert.Null(preferences.EffectiveDefaultUnitCode);
        Assert.Null(preferences.Appearance);
        Assert.Null(preferences.Density);
        Assert.Equal(NumberFormatPreference.Windows, preferences.NumberFormat);
        Assert.Empty(preferences.MutedAlertKinds);
        Assert.Null(preferences.UpdatedAt);

        Assert.Contains(preferences.HomeScreenChoices, screen => screen.Key == SecurityScreenKey && screen.TabIndex == 54);
        Assert.Contains(preferences.UnitChoices, choice => choice.Code == unit);
        Assert.Contains(AlertSourceKind.Anomaly, preferences.MuteableAlertKinds);

        // Les notifications sont adressées nommément : elles ne se coupent pas.
        Assert.DoesNotContain(AlertSourceKind.Event, preferences.MuteableAlertKinds);
    }

    [Fact]
    public async Task Les_preferences_enregistrees_sont_relues_et_tracees()
    {
        var unit = await UnitAsync();
        var login = Login();
        using var client = await ClientAsync(name: login);

        var saved = await PutAsync(client, new UpdateAccountPreferencesRequest(
            SecurityScreenKey,
            unit.ToLowerInvariant(),
            AppearancePreference.Dark,
            DensityPreference.Compact,
            NumberFormatPreference.Standard,
            [AlertSourceKind.Opportunity, AlertSourceKind.Anomaly, AlertSourceKind.Anomaly]));

        Assert.Equal(54, saved.HomeTabIndex);

        var read = await GetAsync(client);

        Assert.Equal(SecurityScreenKey, read.HomeScreenKey);
        Assert.Equal(54, read.HomeTabIndex);

        // Le code d'unité est normalisé, la liste d'alertes dédoublonnée et triée.
        Assert.Equal(unit, read.DefaultUnitCode);
        Assert.Equal(unit, read.EffectiveDefaultUnitCode);
        Assert.Equal(AppearancePreference.Dark, read.Appearance);
        Assert.Equal(DensityPreference.Compact, read.Density);
        Assert.Equal(NumberFormatPreference.Standard, read.NumberFormat);
        Assert.Equal([AlertSourceKind.Anomaly, AlertSourceKind.Opportunity], read.MutedAlertKinds);
        Assert.Equal(TimeSpan.FromHours(1), read.UpdatedAt!.Value.Offset);

        // Un PUT remplace tout : les champs nuls effacent les préférences correspondantes.
        var cleared = await PutAsync(client, new UpdateAccountPreferencesRequest(null, null, null, null, null, null));

        Assert.Null(cleared.HomeScreenKey);
        Assert.Null(cleared.DefaultUnitCode);
        Assert.Null(cleared.Appearance);
        Assert.Equal(NumberFormatPreference.Windows, cleared.NumberFormat);
        Assert.Empty(cleared.MutedAlertKinds);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        Assert.Equal(2, await db.AuditLogs.CountAsync(entry =>
            entry.Action == "account.preferences.updated" && entry.UserName == login));
    }

    [Fact]
    public async Task Un_ecran_inconnu_ou_non_permis_ne_peut_pas_etre_l_accueil()
    {
        using var reader = await ClientAsync(RoleCatalog.Reader);

        var choices = await GetAsync(reader);

        // Le profil lecture seule n'ouvre pas le journal des anomalies : l'écran n'est pas proposé…
        Assert.DoesNotContain(choices.HomeScreenChoices, screen => screen.Key == AnomaliesScreenKey);

        // … et le serveur le refuse si on l'envoie quand même.
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync(Route,
            Request(homeScreenKey: AnomaliesScreenKey), RaqmiApiFactory.JsonOptions)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync(Route,
            Request(homeScreenKey: "01.inexistant.ecran"), RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task Un_ecran_devenu_interdit_n_est_plus_ouvert_mais_la_preference_reste()
    {
        var login = Login();
        var userId = await factory.CreateUserAsync(login, login + "@example.com", login, Password, RoleCatalog.Reader);

        // Préférence posée quand le compte avait encore le droit (simulé directement en base).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var preferences = new UserPreferences(userId, DateTimeOffset.UtcNow);
            preferences.Update(AnomaliesScreenKey, null, null, null, NumberFormatPreference.Windows, [], DateTimeOffset.UtcNow);
            db.Add(preferences);
            await db.SaveChangesAsync();
        }

        using var client = await factory.CreateAuthenticatedClientAsync(login, Password);
        var read = await GetAsync(client);

        Assert.Equal(AnomaliesScreenKey, read.HomeScreenKey);
        Assert.Null(read.HomeTabIndex);
        Assert.True(read.HomeScreenUnavailable);
    }

    [Fact]
    public async Task L_unite_par_defaut_reste_dans_le_perimetre_et_retombe_sur_la_premiere_affectee()
    {
        var first = await UnitAsync();
        var second = await UnitAsync();
        var outside = await UnitAsync();

        var login = Login();
        var userId = await factory.CreateUserAsync(login, login + "@example.com", login, Password, RoleCatalog.SystemAdministrator);
        await factory.SetUserUnitsAsync(userId, null, first, second);

        using var client = await factory.CreateAuthenticatedClientAsync(login, Password);

        var choices = await GetAsync(client);
        // Les deux côtés triés : les codes sont tirés au hasard, leur ordre aussi.
        Assert.Equal(new[] { first, second }.Order(), choices.UnitChoices.Select(choice => choice.Code).Order());

        // Une unité hors des affectations est refusée.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Route,
            Request(defaultUnitCode: outside), RaqmiApiFactory.JsonOptions)).StatusCode);

        await PutAsync(client, Request(defaultUnitCode: second));

        // L'affectation à la seconde unité est retirée : la préférence reste écrite, mais c'est la
        // première unité affectée qui s'applique - et la lecture le montre sans nouvelle connexion.
        await factory.SetUserUnitsAsync(userId, null, first);

        var after = await GetAsync(client);

        Assert.Equal(second, after.DefaultUnitCode);
        Assert.Equal(first, after.EffectiveDefaultUnitCode);
    }

    [Fact]
    public async Task Une_nature_coupee_disparait_de_la_boite_sauf_les_alertes_urgentes()
    {
        var unit = await UnitAsync();
        using var admin = await ClientAsync();
        using var muting = await ClientAsync();

        var today = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var soon = await AnomalyAsync(admin, unit, "Fuite lente au sous-sol", today.AddDays(1));
        var due = await AnomalyAsync(admin, unit, "Porte coupe-feu bloquée", today);

        await PutAsync(muting, Request(mutedAlertKinds: [AlertSourceKind.Anomaly]));

        var inbox = await InboxAsync(muting);

        // L'alerte « à traiter » est tue ; l'alerte du jour, urgente, reste affichée.
        Assert.DoesNotContain(inbox.Alerts, alert => alert.SourceReference == soon);
        var urgent = Assert.Single(inbox.Alerts, alert => alert.SourceReference == due);
        Assert.Equal(AlertSeverity.Urgent, urgent.Severity);

        // « Voir aussi les écartées » la rend visible : couper n'efface rien.
        Assert.Contains((await InboxAsync(muting, includeDismissed: true)).Alerts, alert => alert.SourceReference == soon);

        // Les autres comptes ne sont pas concernés.
        Assert.Contains((await InboxAsync(admin)).Alerts, alert => alert.SourceReference == soon);
    }

    [Fact]
    public async Task Les_notifications_ne_se_coupent_pas()
    {
        using var client = await ClientAsync();

        var response = await client.PutAsJsonAsync(Route,
            Request(mutedAlertKinds: [AlertSourceKind.Event]), RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ne se coupent pas", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Les_routes_exigent_un_jeton()
    {
        using var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(Route,
            Request(), RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public void Toutes_les_cles_d_ecran_tiennent_dans_la_colonne()
    {
        Assert.All(FunctionalArchitectureCatalog.PrimaryPaths, path =>
            Assert.True(path.Screen.Id.Length <= UserPreferences.HomeScreenKeyMaxLength, path.Screen.Id));
    }

    // ------------------------------------------------------------------ Outils

    private static string PrimaryScreenKey(int tab) =>
        FunctionalArchitectureCatalog.PrimaryPaths.Single(path => path.Screen.LegacyTabIndex == tab).Screen.Id;

    private static UpdateAccountPreferencesRequest Request(
        string? homeScreenKey = null,
        string? defaultUnitCode = null,
        IReadOnlyList<AlertSourceKind>? mutedAlertKinds = null) =>
        new(homeScreenKey, defaultUnitCode, null, null, null, mutedAlertKinds);

    private static string Login() => "pref" + Guid.NewGuid().ToString("N")[..12];

    private async Task<HttpClient> ClientAsync(string role = RoleCatalog.SystemAdministrator, string? name = null)
    {
        var login = name ?? Login();
        await factory.CreateUserAsync(login, login + "@example.com", login, Password, role);

        return await factory.CreateAuthenticatedClientAsync(login, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("P" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), "Unité préférences");

    private static async Task<string> AnomalyAsync(HttpClient client, string unit, string title, DateOnly dueOn)
    {
        var anomaly = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, title, "Constat de test des préférences.",
                AnomalySource.Maintenance, AnomalySeverity.Mineure,
                DueOn: dueOn),
            RaqmiApiFactory.JsonOptions));

        return anomaly.Reference;
    }

    private static async Task<AlertInboxResponse> InboxAsync(HttpClient client, bool includeDismissed = false) =>
        await Read<AlertInboxResponse>(await client.GetAsync(
            $"/api/v1/alerts?includeDismissed={includeDismissed.ToString().ToLowerInvariant()}&includeRead=true"));

    private static async Task<AccountPreferencesResponse> GetAsync(HttpClient client) =>
        await Read<AccountPreferencesResponse>(await client.GetAsync(Route));

    private static async Task<AccountPreferencesResponse> PutAsync(HttpClient client, UpdateAccountPreferencesRequest request) =>
        await Read<AccountPreferencesResponse>(await client.PutAsJsonAsync(Route, request, RaqmiApiFactory.JsonOptions));

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }
}
