using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// « Ma securite » (module 1.6) de bout en bout : routage, liaison JSON et authentification JWT
/// reels (<see cref="RaqmiApiFactory"/>), base SQLite en memoire.
///
/// Chaque test cree ses propres comptes : la fixture est partagee par toute la classe.
/// La propriete verifiee a chaque fois est l'EFFET sur le renouvellement, pas seulement le code
/// de retour de la route : un poste « deconnecte » qui pourrait encore renouveler ne serait
/// deconnecte que sur l'ecran.
/// </summary>
public sealed class AccountSecurityEndpointTests : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Ma-Securite-Passphrase-42!";

    private readonly RaqmiApiFactory _factory;

    public AccountSecurityEndpointTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Chaque_connexion_ouvre_une_session_avec_son_poste_et_la_courante_est_reconnue()
    {
        await CreateUserAsync("secu.postes");

        var stationA = Guid.NewGuid();
        var first = await SignInAsync("secu.postes", "POSTE-RECEPTION", stationA, "1.4.0");
        var second = await SignInAsync("secu.postes", "POSTE-DIRECTION", Guid.NewGuid(), "1.4.0");

        using var client = Authenticated(first);
        var sessions = await GetSessionsAsync(client);

        Assert.Equal(2, sessions.Count);

        // La session d'ou vient la requete est en tete et marquee ; l'autre ne l'est pas.
        var current = sessions[0];
        Assert.True(current.IsCurrent);
        Assert.Equal("POSTE-RECEPTION", current.StationLabel);
        Assert.Equal(stationA, current.StationKey);
        Assert.Equal("1.4.0", current.ClientVersion);
        Assert.Equal(TimeSpan.FromHours(1), current.StartedAt.Offset);

        var other = Assert.Single(sessions, session => !session.IsCurrent);
        Assert.Equal("POSTE-DIRECTION", other.StationLabel);

        // Vu depuis l'autre poste, c'est l'autre ligne qui est la courante.
        using var secondClient = Authenticated(second);
        var seenFromSecond = await GetSessionsAsync(secondClient);
        Assert.Equal("POSTE-DIRECTION", Assert.Single(seenFromSecond, session => session.IsCurrent).StationLabel);
    }

    [Fact]
    public async Task Le_renouvellement_garde_la_session_et_son_poste()
    {
        await CreateUserAsync("secu.rotation");

        var login = await SignInAsync("secu.rotation", "POSTE-CAISSE", Guid.NewGuid(), "1.4.0");

        using var before = Authenticated(login);
        var sessionBefore = Assert.Single(await GetSessionsAsync(before));

        var renewed = await RefreshAsync(login.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        var rotated = (await renewed.Content.ReadFromJsonAsync<LoginResponse>(RaqmiApiFactory.JsonOptions))!;

        // Une seule ligne, la meme session, le meme poste - et le nouveau jeton d'acces s'y
        // reconnait comme la session courante.
        using var after = Authenticated(rotated);
        var sessionAfter = Assert.Single(await GetSessionsAsync(after));

        Assert.Equal(sessionBefore.SessionId, sessionAfter.SessionId);
        Assert.Equal(sessionBefore.StartedAt, sessionAfter.StartedAt);
        Assert.Equal("POSTE-CAISSE", sessionAfter.StationLabel);
        Assert.True(sessionAfter.IsCurrent);
    }

    [Fact]
    public async Task Deconnecter_un_poste_lui_interdit_de_renouveler_et_laisse_les_autres()
    {
        await CreateUserAsync("secu.revoke");

        var mine = await SignInAsync("secu.revoke", "POSTE-A", Guid.NewGuid(), "1.4.0");
        var forgotten = await SignInAsync("secu.revoke", "POSTE-OUBLIE", Guid.NewGuid(), "1.4.0");

        using var client = Authenticated(mine);
        var target = Assert.Single(await GetSessionsAsync(client), session => !session.IsCurrent);

        var response = await client.PostAsync($"/api/v1/account/sessions/{target.SessionId}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(forgotten.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(mine.RefreshToken)).StatusCode);

        // Une session deja fermee n'est plus « trouvable » : la refermer repond 404.
        var again = await client.PostAsync($"/api/v1/account/sessions/{target.SessionId}/revoke", null);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        Assert.True(await AuditExistsAsync("account.session.revoked", "secu.revoke"));
    }

    [Fact]
    public async Task Deconnecter_les_autres_postes_garde_seulement_le_poste_courant()
    {
        await CreateUserAsync("secu.others");

        var mine = await SignInAsync("secu.others", "POSTE-A", Guid.NewGuid(), "1.4.0");
        var second = await SignInAsync("secu.others", "POSTE-B", Guid.NewGuid(), "1.4.0");
        var third = await SignInAsync("secu.others", "POSTE-C", Guid.NewGuid(), "1.4.0");

        using var client = Authenticated(mine);
        var response = await client.PostAsync("/api/v1/account/sessions/revoke-others", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RevokeSessionsResponse>(RaqmiApiFactory.JsonOptions);
        Assert.Equal(2, body!.RevokedSessionCount);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(second.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(third.RefreshToken)).StatusCode);

        var remaining = await RefreshAsync(mine.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, remaining.StatusCode);
    }

    [Fact]
    public async Task La_session_d_un_autre_compte_est_introuvable_et_reste_ouverte()
    {
        await CreateUserAsync("secu.intrus");
        await CreateUserAsync("secu.victime");

        var intruder = await SignInAsync("secu.intrus", "POSTE-I", Guid.NewGuid(), "1.4.0");
        var victim = await SignInAsync("secu.victime", "POSTE-V", Guid.NewGuid(), "1.4.0");

        using var victimClient = Authenticated(victim);
        var victimSession = Assert.Single(await GetSessionsAsync(victimClient));

        // L'intrus ne voit pas la session de l'autre compte...
        using var intruderClient = Authenticated(intruder);
        Assert.DoesNotContain(
            await GetSessionsAsync(intruderClient),
            session => session.SessionId == victimSession.SessionId);

        // ... et ne peut pas la fermer en devinant son identifiant : meme reponse qu'une
        // session inexistante.
        var response = await intruderClient.PostAsync(
            $"/api/v1/account/sessions/{victimSession.SessionId}/revoke", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(victim.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Un_compte_verrouille_ne_renouvelle_plus_sa_session()
    {
        var userId = await CreateUserAsync("secu.verrou");
        var login = await SignInAsync("secu.verrou", "POSTE-A", Guid.NewGuid(), "1.4.0");

        // Verrouillage par la vraie regle du domaine : cinq echecs.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
            var now = DateTimeOffset.UtcNow;

            for (var attempt = 0; attempt < 5; attempt++)
            {
                user.RegisterFailedLogin(now);
            }

            await db.SaveChangesAsync();
            Assert.True(user.IsLockedOut(DateTimeOffset.UtcNow));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(login.RefreshToken)).StatusCode);

        using var check = _factory.Services.CreateScope();
        var audit = await check.ServiceProvider.GetRequiredService<RaqmiDbContext>().AuditLogs
            .AsNoTracking()
            .Where(entry => entry.UserId == userId && entry.Action == "auth.refresh.failed")
            .Select(entry => entry.DetailsJson)
            .ToListAsync();

        Assert.Contains(audit, details => details != null && details.Contains("locked_out", StringComparison.Ordinal));
    }

    [Fact]
    public async Task L_historique_montre_les_tentatives_du_compte_avec_leur_poste_et_rien_d_autre()
    {
        await CreateUserAsync("secu.histo");
        await CreateUserAsync("secu.voisin");

        using var anonymous = _factory.CreateClient();

        // Un echec depuis un poste nomme, puis une reussite.
        var failed = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("secu.histo", "pas-le-bon-mot-de-passe", Guid.NewGuid(), "POSTE-SUSPECT", "1.4.0"),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);

        // Le voisin se connecte aussi : sa tentative ne doit pas apparaitre chez secu.histo.
        await SignInAsync("secu.voisin", "POSTE-VOISIN", Guid.NewGuid(), "1.4.0");

        var login = await SignInAsync("secu.histo", "POSTE-HABITUEL", Guid.NewGuid(), "1.4.0");

        using var client = Authenticated(login);
        var response = await client.GetAsync("/api/v1/account/security");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var security = (await response.Content.ReadFromJsonAsync<AccountSecurityResponse>(RaqmiApiFactory.JsonOptions))!;

        Assert.Equal("secu.histo", security.UserName);
        Assert.Equal(1, security.ActiveSessionCount);
        Assert.Equal(0, security.RecentFailedAttempts); // remis a zero par la connexion reussie
        Assert.Null(security.LockedOutUntil);
        Assert.NotNull(security.LastLoginAt);

        Assert.Equal(2, security.RecentSignIns.Count);
        Assert.Equal(AccountSignInOutcome.Succeeded, security.RecentSignIns[0].Outcome);
        Assert.Equal("POSTE-HABITUEL", security.RecentSignIns[0].StationLabel);
        Assert.Equal(AccountSignInOutcome.WrongPassword, security.RecentSignIns[1].Outcome);
        Assert.Equal("POSTE-SUSPECT", security.RecentSignIns[1].StationLabel);
        Assert.DoesNotContain(security.RecentSignIns, signIn => signIn.StationLabel == "POSTE-VOISIN");
    }

    [Fact]
    public async Task Se_deconnecter_ferme_la_session_courante_cote_serveur()
    {
        await CreateUserAsync("secu.logout");
        var login = await SignInAsync("secu.logout", "POSTE-A", Guid.NewGuid(), "1.4.0");

        using var client = Authenticated(login);
        var response = await client.PostAsync("/api/v1/account/sessions/current/revoke", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Les_routes_de_ma_securite_exigent_un_jeton()
    {
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/account/security")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/account/sessions")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync("/api/v1/account/sessions/revoke-others", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync("/api/v1/account/sessions/current/revoke", null)).StatusCode);
    }

    // ------------------------------------------------------------------ outils

    private Task<Guid> CreateUserAsync(string userName) =>
        _factory.CreateUserAsync(userName, $"{userName}@example.com", userName, Password, RoleCatalog.Reader);

    private async Task<LoginResponse> SignInAsync(string userName, string station, Guid stationKey, string version)
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, Password, stationKey, station, version),
            RaqmiApiFactory.JsonOptions);

        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<LoginResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private async Task<HttpResponseMessage> RefreshAsync(string refreshToken)
    {
        using var client = _factory.CreateClient();

        return await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshTokenRequest(refreshToken),
            RaqmiApiFactory.JsonOptions);
    }

    private HttpClient Authenticated(LoginResponse login)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static async Task<IReadOnlyList<AccountSessionResponse>> GetSessionsAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/account/sessions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<List<AccountSessionResponse>>(RaqmiApiFactory.JsonOptions))!;
    }

    private async Task<bool> AuditExistsAsync(string action, string userName)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        return await db.AuditLogs.AnyAsync(entry => entry.Action == action && entry.UserName == userName);
    }
}
