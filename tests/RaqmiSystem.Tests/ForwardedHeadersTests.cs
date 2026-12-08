using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Api.Security;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// P1-14 : l'adresse retenue par le journal d'audit et par la limite de connexion, derriere un
/// proxy de confiance et face a un client direct qui fabrique lui-meme <c>X-Forwarded-For</c>.
///
/// Le serveur de test ne donne aucune adresse a la connexion : un filtre de demarrage, place AVANT
/// le pipeline de l'API, pose l'adresse du « pair TCP » lue dans un en-tete reserve aux tests -
/// exactement ce que Kestrel fournit en production. Le reste (UseForwardedHeaders, audit,
/// limiteur) tourne tel quel.
/// </summary>
public sealed class ForwardedHeadersTests : IClassFixture<RaqmiApiFactory>
{
    private const string PeerHeader = "X-Test-Peer-Address";
    private const string TrustedProxy = "10.20.30.40";

    private readonly RaqmiApiFactory _factory;

    public ForwardedHeadersTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Behind_a_declared_proxy_the_audit_records_the_forwarded_client_address()
    {
        await using var api = CreateApi(("KnownProxies:0", TrustedProxy));
        using var client = api.CreateClient();

        await AttemptLoginAsync(client, "proxy.audit.trusted", peer: TrustedProxy, forwardedFor: "203.0.113.7");

        Assert.Equal("203.0.113.7", await AuditedAddressAsync("proxy.audit.trusted"));
    }

    [Fact]
    public async Task A_declared_network_is_trusted_like_a_declared_proxy()
    {
        await using var api = CreateApi(("KnownNetworks:0", "172.30.80.0/24"));
        using var client = api.CreateClient();

        await AttemptLoginAsync(client, "proxy.audit.network", peer: "172.30.80.3", forwardedFor: "203.0.113.8");

        Assert.Equal("203.0.113.8", await AuditedAddressAsync("proxy.audit.network"));
    }

    [Fact]
    public async Task The_local_loopback_is_trusted_without_configuration()
    {
        await using var api = CreateApi();
        using var client = api.CreateClient();

        await AttemptLoginAsync(client, "proxy.audit.loopback", peer: "127.0.0.1", forwardedFor: "203.0.113.9");

        Assert.Equal("203.0.113.9", await AuditedAddressAsync("proxy.audit.loopback"));
    }

    [Fact]
    public async Task A_direct_client_cannot_choose_the_address_written_to_the_audit()
    {
        await using var api = CreateApi(("KnownProxies:0", TrustedProxy));
        using var client = api.CreateClient();

        await AttemptLoginAsync(client, "proxy.audit.spoofed", peer: "198.51.100.23", forwardedFor: "203.0.113.66");

        Assert.Equal("198.51.100.23", await AuditedAddressAsync("proxy.audit.spoofed"));
    }

    [Fact]
    public async Task Only_the_address_added_by_the_trusted_proxy_is_kept()
    {
        await using var api = CreateApi(("KnownProxies:0", TrustedProxy));
        using var client = api.CreateClient();

        // Le client a glisse une fausse adresse ; le proxy a ajoute la vraie a la suite.
        await AttemptLoginAsync(client, "proxy.audit.chain", peer: TrustedProxy, forwardedFor: "192.0.2.99, 203.0.113.10");

        Assert.Equal("203.0.113.10", await AuditedAddressAsync("proxy.audit.chain"));
    }

    [Fact]
    public async Task Behind_a_declared_proxy_the_sign_in_limit_counts_each_workstation_separately()
    {
        await using var api = CreateApi(
            ("KnownProxies:0", TrustedProxy),
            ($"{LoginRateLimitOptions.SectionName}:PermitLimit", "2"),
            ($"{LoginRateLimitOptions.SectionName}:WindowSeconds", "600"));
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(client, "limit.a1", TrustedProxy, "203.0.113.21"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(client, "limit.a2", TrustedProxy, "203.0.113.21"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AttemptLoginAsync(client, "limit.a3", TrustedProxy, "203.0.113.21"));

        // Un autre poste derriere le meme proxy n'est pas penalise par le premier.
        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(client, "limit.b1", TrustedProxy, "203.0.113.22"));
    }

    [Fact]
    public async Task A_direct_client_cannot_escape_the_sign_in_limit_by_changing_the_header()
    {
        await using var api = CreateApi(
            ("KnownProxies:0", TrustedProxy),
            ($"{LoginRateLimitOptions.SectionName}:PermitLimit", "2"),
            ($"{LoginRateLimitOptions.SectionName}:WindowSeconds", "600"));
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(client, "spoof.1", "198.51.100.30", "203.0.113.31"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AttemptLoginAsync(client, "spoof.2", "198.51.100.30", "203.0.113.32"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AttemptLoginAsync(client, "spoof.3", "198.51.100.30", "203.0.113.33"));
    }

    [Fact]
    public void An_unreadable_proxy_entry_stops_the_startup()
    {
        using var api = CreateApi(("KnownNetworks:0", "pas-un-reseau"));

        var failure = Assert.ThrowsAny<Exception>(() => api.CreateClient());

        Assert.Contains("pas-un-reseau", failure.ToString());
    }

    private WebApplicationFactory<Program> CreateApi(params (string Key, string Value)[] settings)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                var fullKey = key.StartsWith("Security:", StringComparison.Ordinal)
                    ? key
                    : $"{ForwardedHeadersSettings.SectionName}:{key}";

                builder.UseSetting(fullKey, value);
            }

            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, PeerAddressStartupFilter>());
        });
    }

    private static async Task<HttpStatusCode> AttemptLoginAsync(HttpClient client, string userName, string peer, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(userName, "Wrong-Password-1!"), options: RaqmiApiFactory.JsonOptions)
        };

        request.Headers.Add(PeerHeader, peer);
        request.Headers.Add("X-Forwarded-For", forwardedFor);

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<string?> AuditedAddressAsync(string userName)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        var entry = await dbContext.AuditLogs
            .AsNoTracking()
            .SingleAsync(log => log.UserName == userName && log.Action == "auth.login.failed");

        return entry.IpAddress;
    }

    /// <summary>Pose l'adresse du pair TCP, que le serveur de test laisse vide.</summary>
    private sealed class PeerAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (HttpContext context, RequestDelegate nextMiddleware) =>
                {
                    if (context.Request.Headers.TryGetValue(PeerHeader, out var peer)
                        && IPAddress.TryParse(peer.ToString(), out var address))
                    {
                        context.Connection.RemoteIpAddress = address;
                    }

                    await nextMiddleware(context);
                });

                next(app);
            };
        }
    }
}
