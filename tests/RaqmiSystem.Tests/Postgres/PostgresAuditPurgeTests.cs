using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Audit;
using RaqmiSystem.Infrastructure.Audit;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// La purge du journal d'audit contre PostgreSQL reel : la suppression en masse filtre sur une
/// colonne timestamptz, ce que SQLite ne sait pas traduire (les refus 400/403 de la route sont
/// couverts par AuditPurgeEndpointTests sur SQLite). On verifie que seules les entrees plus
/// anciennes que le seuil disparaissent et que la purge laisse sa propre trace.
///
/// La base est partagee par la collection : les entrees du test portent un suffixe unique, et le
/// seuil (400 jours) est sans effet sur les entrees recentes des autres tests.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresAuditPurgeTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task La_purge_ne_supprime_que_les_entrees_anciennes_et_se_trace_elle_meme()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var oldAction = $"test.purge.old.{suffix}";
        var recentAction = $"test.purge.recent.{suffix}";
        var operatorName = $"purge.{suffix}";

        await using (var seed = fixture.CreateDbContext())
        {
            seed.AuditLogs.AddRange(
                new AuditLog(null, "seed", oldAction, "tests", null, null, null, DateTimeOffset.UtcNow.AddDays(-500)),
                new AuditLog(null, "seed", recentAction, "tests", null, null, null, DateTimeOffset.UtcNow.AddDays(-5)));
            await seed.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var service = new AuditQueryService(dbContext, new AuditLogWriter(dbContext));

            var deleted = await service.PurgeOlderThanAsync(
                DateTimeOffset.UtcNow.AddDays(-400),
                new OperationContext(Guid.NewGuid(), operatorName, "10.0.0.7"),
                CancellationToken.None);

            Assert.True(deleted >= 1);
        }

        await using var check = fixture.CreateDbContext();

        Assert.False(await check.AuditLogs.AnyAsync(log => log.Action == oldAction));
        Assert.True(await check.AuditLogs.AnyAsync(log => log.Action == recentAction));

        var trace = await check.AuditLogs.AsNoTracking()
            .SingleAsync(log => log.Action == AuditQueryService.PurgeAction && log.UserName == operatorName);

        Assert.Equal("10.0.0.7", trace.IpAddress);
        Assert.Equal("audit.audit_logs", trace.EntityName);
        using var details = JsonDocument.Parse(trace.DetailsJson!);
        Assert.True(details.RootElement.GetProperty("DeletedCount").GetInt32() >= 1);
    }
}
