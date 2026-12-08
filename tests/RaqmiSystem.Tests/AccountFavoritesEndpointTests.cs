using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// « Mes favoris » (module 1.8) de bout en bout : routage, liaison JSON et authentification JWT
/// réels (<see cref="RaqmiApiFactory"/>), base SQLite en mémoire.
///
/// Ce qui compte : on n'épingle que ce qu'on peut ouvrir, l'ordre est celui envoyé, et un favori
/// dont le droit a été retiré est masqué sans être perdu - un remplacement de la liste ne l'efface
/// pas, et il garde sa place.
/// </summary>
public sealed class AccountFavoritesEndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Mes-Favoris-Passphrase-42!";

    private const string Route = "/api/v1/account/favorites";

    private static readonly string SecurityScreen = PrimaryScreenKey(54);

    private static readonly string PreferencesScreen = PrimaryScreenKey(55);

    private static readonly string FavoritesScreen = PrimaryScreenKey(56);

    private static readonly string WorkspaceScreen = PrimaryScreenKey(49);

    private static readonly string AnomaliesScreen = PrimaryScreenKey(40);

    [Fact]
    public async Task Un_compte_neuf_n_a_aucun_favori()
    {
        using var client = await ClientAsync();

        var favorites = await GetAsync(client);

        Assert.Empty(favorites.Favorites);
        Assert.Equal(0, favorites.HiddenCount);
        Assert.Equal(UserFavorite.MaxVisible, favorites.MaxFavorites);
    }

    [Fact]
    public async Task La_liste_enregistree_est_relue_dans_l_ordre_et_tracee()
    {
        var login = Login();
        using var client = await ClientAsync(name: login);

        var saved = await PutAsync(client, [PreferencesScreen, $"  {SecurityScreen} "]);

        Assert.Equal([PreferencesScreen, SecurityScreen], saved.Favorites.Select(favorite => favorite.ScreenId));
        Assert.Equal([55, 54], saved.Favorites.Select(favorite => favorite.TabIndex));
        Assert.Equal("Mes préférences", saved.Favorites[0].Label);

        // Réordonner, puis ajouter un troisième écran.
        await PutAsync(client, [SecurityScreen, PreferencesScreen]);
        var read = await PutAsync(client, [SecurityScreen, PreferencesScreen, FavoritesScreen]);

        Assert.Equal([SecurityScreen, PreferencesScreen, FavoritesScreen], read.Favorites.Select(favorite => favorite.ScreenId));
        Assert.Equal(
            [SecurityScreen, PreferencesScreen, FavoritesScreen],
            (await GetAsync(client)).Favorites.Select(favorite => favorite.ScreenId));

        // Rejouer la même liste ne change rien et ne laisse pas de trace.
        await PutAsync(client, [SecurityScreen, PreferencesScreen, FavoritesScreen]);

        // Vider la liste retire tout.
        Assert.Empty((await PutAsync(client, [])).Favorites);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        Assert.Equal(4, await db.AuditLogs.CountAsync(entry =>
            entry.Action == "account.favorites.updated" && entry.UserName == login));
    }

    [Fact]
    public async Task Un_ecran_inconnu_ou_non_permis_ne_s_epingle_pas()
    {
        using var reader = await ClientAsync(RoleCatalog.Reader);

        // Le profil lecture seule n'ouvre pas le journal des anomalies.
        var forbidden = await reader.PutAsJsonAsync(Route, Request(AnomaliesScreen), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
        Assert.Contains("un favori", await forbidden.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync(Route,
            Request("01.inexistant.ecran"), RaqmiApiFactory.JsonOptions)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync(Route,
            Request("   "), RaqmiApiFactory.JsonOptions)).StatusCode);

        Assert.Empty((await GetAsync(reader)).Favorites);
    }

    [Fact]
    public async Task Un_ecran_en_double_ou_un_favori_de_trop_est_refuse()
    {
        using var client = await ClientAsync();

        var duplicate = await client.PutAsJsonAsync(Route,
            Request(SecurityScreen, PreferencesScreen, SecurityScreen), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Contains("figurer", await duplicate.Content.ReadAsStringAsync());

        // L'administrateur système ouvre bien plus de vingt écrans : le vingt et unième est refusé.
        var openable = FunctionalArchitectureCatalog.PrimaryPaths
            .Where(path => path.Screen.LegacyTabIndex is not null)
            .Select(path => path.Screen.Id)
            .ToList();

        await PutAsync(client, openable.Take(UserFavorite.MaxVisible).ToList());

        var tooMany = await client.PutAsJsonAsync(Route,
            new UpdateAccountFavoritesRequest(openable.Take(UserFavorite.MaxVisible + 1).ToList()), RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("20 favoris au plus", await tooMany.Content.ReadAsStringAsync());

        Assert.Equal(UserFavorite.MaxVisible, (await GetAsync(client)).Favorites.Count);
    }

    [Fact]
    public async Task Un_favori_devenu_interdit_est_masque_garde_sa_place_et_survit_au_remplacement()
    {
        var login = Login();
        var userId = await factory.CreateUserAsync(login, login + "@example.com", login, Password, RoleCatalog.Reader);

        // Favoris posés quand le compte avait encore le droit sur les anomalies (simulé en base) :
        // [Ma sécurité, Anomalies, Mes préférences].
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.Add(new UserFavorite(userId, SecurityScreen, 0, now));
            db.Add(new UserFavorite(userId, AnomaliesScreen, 1, now));
            db.Add(new UserFavorite(userId, PreferencesScreen, 2, now));
            await db.SaveChangesAsync();
        }

        using var client = await factory.CreateAuthenticatedClientAsync(login, Password);

        var read = await GetAsync(client);
        Assert.Equal([SecurityScreen, PreferencesScreen], read.Favorites.Select(favorite => favorite.ScreenId));
        Assert.Equal(1, read.HiddenCount);

        // Le compte inverse ses deux favoris visibles et en ajoute un : le favori masqué n'est pas
        // effacé et garde son rang.
        var saved = await PutAsync(client, [PreferencesScreen, SecurityScreen, WorkspaceScreen]);
        Assert.Equal([PreferencesScreen, SecurityScreen, WorkspaceScreen], saved.Favorites.Select(favorite => favorite.ScreenId));
        Assert.Equal(1, saved.HiddenCount);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var stored = await db.Set<UserFavorite>()
                .Where(favorite => favorite.UserId == userId)
                .OrderBy(favorite => favorite.Position)
                .Select(favorite => favorite.ScreenId)
                .ToListAsync();

            Assert.Equal([PreferencesScreen, AnomaliesScreen, SecurityScreen, WorkspaceScreen], stored);
        }

        // Même vider la liste visible garde le favori masqué.
        var emptied = await PutAsync(client, []);
        Assert.Empty(emptied.Favorites);
        Assert.Equal(1, emptied.HiddenCount);
    }

    [Fact]
    public async Task Les_favoris_d_un_compte_ne_sont_pas_ceux_d_un_autre()
    {
        using var first = await ClientAsync();
        using var second = await ClientAsync();

        await PutAsync(first, [SecurityScreen]);

        Assert.Empty((await GetAsync(second)).Favorites);
        Assert.Single((await GetAsync(first)).Favorites);
    }

    [Fact]
    public async Task Les_routes_exigent_un_jeton()
    {
        using var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(Route,
            Request(SecurityScreen), RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public void Tous_les_identifiants_d_ecran_tiennent_dans_la_colonne()
    {
        Assert.All(FunctionalArchitectureCatalog.PrimaryPaths, path =>
            Assert.True(path.Screen.Id.Length <= UserFavorite.ScreenIdMaxLength, path.Screen.Id));
    }

    // ------------------------------------------------------------------ Outils

    private static string PrimaryScreenKey(int tab) =>
        FunctionalArchitectureCatalog.PrimaryPaths.Single(path => path.Screen.LegacyTabIndex == tab).Screen.Id;

    private static UpdateAccountFavoritesRequest Request(params string[] screenIds) => new(screenIds);

    private static string Login() => "fav" + Guid.NewGuid().ToString("N")[..12];

    private async Task<HttpClient> ClientAsync(string role = RoleCatalog.SystemAdministrator, string? name = null)
    {
        var login = name ?? Login();
        await factory.CreateUserAsync(login, login + "@example.com", login, Password, role);

        return await factory.CreateAuthenticatedClientAsync(login, Password);
    }

    private static async Task<AccountFavoritesResponse> GetAsync(HttpClient client) =>
        await Read<AccountFavoritesResponse>(await client.GetAsync(Route));

    private static async Task<AccountFavoritesResponse> PutAsync(HttpClient client, IReadOnlyList<string> screenIds) =>
        await Read<AccountFavoritesResponse>(await client.PutAsJsonAsync(
            Route, new UpdateAccountFavoritesRequest(screenIds), RaqmiApiFactory.JsonOptions));

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }
}
