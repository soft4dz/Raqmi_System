using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Audit;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Le convertisseur <c>UtcInstant</c> de <c>audit.audit_logs.occurred_at</c>, contre PostgreSQL reel.
///
/// Le convertisseur a ete pose apres coup (migration vide <c>20261209001000_AuditLogUtcInstant</c>)
/// pour que SQLite sache trier et comparer le journal. Sur PostgreSQL, il ne doit rien changer :
/// la colonne reste un <c>timestamptz</c>, un instant ecrit avec l'offset d'Alger est stocke au
/// bon instant, une ligne deja en base (ecrite hors EF ou avant le convertisseur) se relit au
/// meme instant, et un filtre borne par un instant a +01:00 retrouve exactement ces lignes.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresAuditInstantTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task L_instant_du_journal_reste_un_timestamptz_quel_que_soit_l_offset()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var legacyAction = $"test.instant.legacy.{suffix}";
        var writtenAction = $"test.instant.written.{suffix}";

        // 0 h 30 a Alger le 11 mars = 23 h 30 UTC le 10 mars.
        var algiers = new DateTimeOffset(2026, 3, 11, 0, 30, 0, TimeSpan.FromHours(1));
        var utc = new DateTimeOffset(2026, 3, 10, 23, 30, 0, TimeSpan.Zero);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var columnType = await dbContext.Database
                .SqlQueryRaw<string>(
                    "SELECT data_type AS \"Value\" FROM information_schema.columns "
                    + "WHERE table_schema = 'audit' AND table_name = 'audit_logs' AND column_name = 'occurred_at'")
                .SingleAsync();

            Assert.Equal("timestamp with time zone", columnType);

            // Ligne deja en base, ecrite hors EF avec un offset d'Alger : celle d'avant le convertisseur.
            await dbContext.Database.ExecuteSqlAsync(
                $"INSERT INTO audit.audit_logs (id, action, entity_name, occurred_at) VALUES ({Guid.NewGuid()}, {legacyAction}, 'tests', '2026-03-11 00:30:00+01'::timestamptz)");

            // Ligne ecrite par EF avec un instant exprime a +01:00.
            dbContext.AuditLogs.Add(new AuditLog(null, "tests", writtenAction, "tests", null, null, null, algiers));
            await dbContext.SaveChangesAsync();
        }

        await using var check = fixture.CreateDbContext();

        var rows = await check.AuditLogs.AsNoTracking()
            .Where(log => log.Action == legacyAction || log.Action == writtenAction)
            .OrderBy(log => log.OccurredAt)
            .ToListAsync();

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(utc, row.OccurredAt);
            Assert.Equal(TimeSpan.Zero, row.OccurredAt.Offset);
        });

        // Un filtre borne a +01:00 vise le meme instant que sa forme UTC.
        var bounded = await check.AuditLogs
            .CountAsync(log => (log.Action == legacyAction || log.Action == writtenAction)
                && log.OccurredAt >= algiers
                && log.OccurredAt <= algiers);

        Assert.Equal(2, bounded);

        // L'instant tel que PostgreSQL le stocke, lu sans EF ni convertisseur.
        var epochs = await check.Database
            .SqlQuery<long>(
                $"SELECT CAST(extract(epoch FROM occurred_at) AS bigint) AS \"Value\" FROM audit.audit_logs WHERE action IN ({legacyAction}, {writtenAction})")
            .ToListAsync();

        Assert.Equal(2, epochs.Count);
        Assert.All(epochs, epoch => Assert.Equal(utc.ToUnixTimeSeconds(), epoch));
    }
}
