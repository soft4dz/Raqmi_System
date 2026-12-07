using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Mice;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Mice;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Lodging;
using RaqmiSystem.Infrastructure.Mice;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture de regression de la double facturation d'un evenement MICE.
/// <see cref="MiceServiceTests"/> prouve le garde « deja facture » contre deux appels SUCCESSIFS,
/// ce qu'une implementation lire-puis-ecrire passe aussi bien qu'une implementation atomique. La
/// panne interessante demande deux demandes EN VOL au meme instant : deux postes qui facturent le
/// meme evenement, lisent tous deux « non facture », et creent chacun une facture - deux numeros
/// legaux pour une seule prestation.
///
/// Meme harnais que <see cref="LodgingReservationConcurrencyTests"/> : une base SQLite fichier
/// temporaire, deux connexions, et un <see cref="Rendezvous"/> pose dans l'ecrivain d'audit du
/// module Facturation - le collaborateur que la facturation appelle entre le controle « deja
/// facture » et l'enregistrement - pour retenir la premiere demande jusqu'a ce que la seconde ait
/// passe son propre controle. Le rendez-vous se libere seul apres un court delai, pour que la
/// demande gagnante ne reste pas suspendue quand le garde est atomique.
/// </summary>
public sealed class MiceInvoicingConcurrencyTests
{
    private const string Unit = "HTL1";

    private const string Ballroom = "SALLE1";

    private const string CustomerCode = "CLI1";

    private static readonly TimeSpan RendezvousTimeout = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task Deux_facturations_simultanees_du_meme_evenement_ne_produisent_qu_une_facture()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"raqmi-mice-double-invoice-{Guid.NewGuid():N}.sqlite");

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString();

        try
        {
            var eventId = await ArrangeConfirmedEventAsync(connectionString);

            var rendezvous = new Rendezvous(RendezvousTimeout);

            await using var firstDbContext = CreateDbContext(connectionString);
            await using var secondDbContext = CreateDbContext(connectionString);

            var firstService = CreateService(firstDbContext, rendezvous);
            var secondService = CreateService(secondDbContext, rendezvous);

            var firstInvoicing = Task.Run(() => firstService.InvoiceEventAsync(
                eventId,
                new OperationContext(null, "commercial.un", "127.0.0.1"),
                CancellationToken.None));

            var secondInvoicing = Task.Run(() => secondService.InvoiceEventAsync(
                eventId,
                new OperationContext(null, "commercial.deux", "127.0.0.1"),
                CancellationToken.None));

            var results = await Task.WhenAll(firstInvoicing, secondInvoicing);

            var succeeded = results.Where(result => result.Succeeded).ToArray();
            var refused = results.Where(result => !result.Succeeded).ToArray();

            Assert.True(
                succeeded.Length == 1,
                $"Exactly one of the two concurrent invoicings may go through; {succeeded.Length} did.");

            // Refusee pour la bonne raison : le garde lui-meme (le perdant a relu apres le commit
            // du gagnant) ou le conflit rejouable du verrou - jamais un echec inexplique.
            Assert.True(
                refused[0].ErrorType == ApplicationErrorType.Conflict,
                $"Unexpected refusal ({refused[0].ErrorType}): {refused[0].Error}");

            await using var verificationDbContext = CreateDbContext(connectionString);

            var invoiceCount = await verificationDbContext.Set<Invoice>().CountAsync();
            Assert.Equal(1, invoiceCount);

            var booking = await verificationDbContext.EventBookings
                .AsNoTracking()
                .SingleAsync(item => item.Id == eventId);

            Assert.Equal(succeeded[0].Value!.InvoiceId, booking.InvoiceId);
        }
        finally
        {
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    /// <summary>
    /// Le schema, une unite, un client, une salle, et un evenement confirme et chiffre - la plus
    /// petite population ou l'une ou l'autre facturation, seule, serait parfaitement legitime.
    /// </summary>
    private static async Task<Guid> ArrangeConfirmedEventAsync(string connectionString)
    {
        await using var dbContext = CreateDbContext(connectionString);
        await dbContext.Database.EnsureCreatedAsync();

        dbContext.HotelUnits.Add(new HotelUnit(Unit, "Hotel Test", HotelUnitType.Hotel));
        dbContext.Customers.Add(new Customer(CustomerCode, "Societe Cliente", CustomerType.Company));
        dbContext.FunctionSpaces.Add(new FunctionSpace(Unit, Ballroom, "Grand salon", 300, 420m));

        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var service = CreateService(dbContext, rendezvous: null);
        var context = new OperationContext(null, "commercial", "127.0.0.1");

        var created = await service.CreateEventAsync(
            new CreateEventBookingRequest(
                Unit,
                "EVT-1",
                Ballroom,
                CustomerCode,
                "Seminaire annuel",
                new DateOnly(2030, 6, 15),
                new TimeOnly(9, 0),
                240,
                0,
                0,
                nameof(EventSetupStyle.Theatre),
                25,
                null),
            context,
            CancellationToken.None);

        Assert.True(created.Succeeded, created.Error);

        var priced = await service.ReplaceEventLinesAsync(
            created.Value!.Id,
            [new EventBookingLineRequest("Location de salle", 1m, 60_000m, 19m)],
            context,
            CancellationToken.None);

        Assert.True(priced.Succeeded, priced.Error);

        var confirmed = await service.ConfirmEventAsync(created.Value.Id, context, CancellationToken.None);

        Assert.True(confirmed.Succeeded, confirmed.Error);

        return created.Value.Id;
    }

    private static RaqmiDbContext CreateDbContext(string connectionString)
    {
        return new RaqmiDbContext(
            new DbContextOptionsBuilder<RaqmiDbContext>()
                .UseSqlite(connectionString)
                .Options);
    }

    private static MiceService CreateService(RaqmiDbContext dbContext, Rendezvous? rendezvous)
    {
        var auditWriter = new AuditLogWriter(dbContext);

        IAuditLogWriter billingAuditWriter = rendezvous is null
            ? auditWriter
            : new RendezvousAuditLogWriter(auditWriter, rendezvous);

        return new MiceService(
            dbContext,
            SalesTestServices.CreateBillingService(dbContext, billingAuditWriter),
            new LodgingService(dbContext, auditWriter, new StubTariffResolutionService()),
            auditWriter);
    }

    /// <summary>
    /// Retient une demande au point ou elle a passe le controle « deja facture » sans avoir encore
    /// enregistre, et la relache quand l'autre demande a atteint le meme point, ou apres
    /// <see cref="RendezvousTimeout"/>.
    /// </summary>
    private sealed class Rendezvous(TimeSpan timeout)
    {
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrivals;

        public Task ArriveAsync()
        {
            if (Interlocked.Increment(ref _arrivals) >= 2)
            {
                _bothArrived.TrySetResult();
                return Task.CompletedTask;
            }

            return Task.WhenAny(_bothArrived.Task, Task.Delay(timeout));
        }
    }

    private sealed class RendezvousAuditLogWriter(IAuditLogWriter inner, Rendezvous rendezvous) : IAuditLogWriter
    {
        public async Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken)
        {
            await rendezvous.ArriveAsync();
            await inner.WriteAsync(entry, cancellationToken);
        }
    }
}
