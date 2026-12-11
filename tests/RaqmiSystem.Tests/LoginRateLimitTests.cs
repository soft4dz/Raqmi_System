using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using RaqmiSystem.Api.Security;
using RaqmiSystem.Application.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// The sign-in rate limit, over real HTTP. The shared fixture raises the limit for the rest of
/// the suite; this class lowers it on a derived factory (same database) and checks that the
/// attempt past the limit is refused with 429, a Retry-After header and a readable message -
/// whether or not the user name exists, since unknown names never reach the account lockout.
/// </summary>
public sealed class LoginRateLimitTests : IClassFixture<RaqmiApiFactory>
{
    private readonly RaqmiApiFactory _factory;

    public LoginRateLimitTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task The_attempt_past_the_limit_is_refused_with_429_and_a_retry_delay()
    {
        await using var limited = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"{LoginRateLimitOptions.SectionName}:PermitLimit", "3");
            builder.UseSetting($"{LoginRateLimitOptions.SectionName}:WindowSeconds", "600");
        });

        using var client = limited.CreateClient();

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest($"inconnu.{attempt}", "Wrong-Password-1!"),
                RaqmiApiFactory.JsonOptions);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var refused = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("inconnu.4", "Wrong-Password-1!"),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.RetryAfter?.Delta > TimeSpan.Zero, "Retry-After manquant sur le refus.");

        using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Contains("Trop de tentatives", body.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task The_limit_applies_to_sign_in_only()
    {
        await using var limited = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting($"{LoginRateLimitOptions.SectionName}:PermitLimit", "1"));

        using var client = limited.CreateClient();

        await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("inconnu", "x"), RaqmiApiFactory.JsonOptions);

        for (var call = 0; call < 5; call++)
        {
            var health = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }
    }
}
