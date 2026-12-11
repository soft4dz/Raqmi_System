using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Domain.Audit;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Settings;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// POST /api/v1/audit/purge: the server refuses a retention shorter than the settings floor
/// (the desktop already did, a direct call did not), and every purge leaves its own trace -
/// who purged, from where, the threshold and the count (proven against PostgreSQL in
/// Postgres/PostgresAuditPurgeTests.cs).
/// </summary>
public sealed class AuditPurgeEndpointTests : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Correct-Horse-Battery-42!";

    private readonly RaqmiApiFactory _factory;

    public AuditPurgeEndpointTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task A_retention_below_the_settings_floor_is_refused_and_nothing_is_deleted()
    {
        await _factory.CreateUserAsync("purge.short", "purge.short@example.com", "Purge short", Password, RoleCatalog.SystemAdministrator);
        using var client = await _factory.CreateAuthenticatedClientAsync("purge.short", Password);

        await SeedAsync(new AuditLog(null, "seed", "test.short.old", "tests", null, null, null, DateTimeOffset.UtcNow.AddDays(-20)));
        var tracesBefore = await CountAsync(AuditQueryService.PurgeAction);

        var response = await client.PostAsync(
            $"/api/v1/audit/purge?olderThanDays={ApplicationSettings.MinimumAuditRetentionDays - 1}", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, await CountAsync("test.short.old"));
        Assert.Equal(tracesBefore, await CountAsync(AuditQueryService.PurgeAction));
    }

    [Theory]
    [InlineData(ApplicationSettings.MaximumAuditRetentionDays + 1)]
    [InlineData(int.MaxValue)]
    public async Task A_retention_above_the_settings_ceiling_is_refused_with_a_400(int olderThanDays)
    {
        await _factory.CreateUserAsync($"purge.long{olderThanDays}", $"purge.long{olderThanDays}@example.com", "Purge long", Password, RoleCatalog.SystemAdministrator);
        using var client = await _factory.CreateAuthenticatedClientAsync($"purge.long{olderThanDays}", Password);
        var tracesBefore = await CountAsync(AuditQueryService.PurgeAction);

        var response = await client.PostAsync($"/api/v1/audit/purge?olderThanDays={olderThanDays}", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(tracesBefore, await CountAsync(AuditQueryService.PurgeAction));
    }

    // Le chemin de purge reussie (suppression filtree sur timestamptz + trace) est prouve contre
    // PostgreSQL reel : Postgres/PostgresAuditPurgeTests.cs. SQLite ne traduit pas ce filtre.

    [Fact]
    public async Task Purging_needs_the_security_seed_permission()
    {
        await _factory.CreateUserAsync("purge.reader", "purge.reader@example.com", "Purge reader", Password, RoleCatalog.Reader);
        using var client = await _factory.CreateAuthenticatedClientAsync("purge.reader", Password);

        var response = await client.PostAsync("/api/v1/audit/purge?olderThanDays=365", content: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task SeedAsync(params AuditLog[] logs)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
        dbContext.AuditLogs.AddRange(logs);
        await dbContext.SaveChangesAsync();
    }

    private async Task<int> CountAsync(string action)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
        return await dbContext.AuditLogs.CountAsync(log => log.Action == action);
    }
}
