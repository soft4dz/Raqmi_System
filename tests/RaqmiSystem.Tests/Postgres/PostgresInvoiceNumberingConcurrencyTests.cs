using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Settings;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Billing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Deux caisses du MEME etablissement emettent une facture au meme instant, contre le vrai
/// PostgreSQL (P1-2). Les deux lisent « max + 1 » sur la serie de l'etablissement avant que l'une
/// ait valide : elles calculent le meme numero. La seconde attend sur l'index unique
/// ux_invoices_unit_year_sequence, recoit 23505 quand la premiere valide, recalcule et prend le
/// numero suivant. Attendu : deux factures emises, numerotees 1 et 2 dans la serie, sans trou ni
/// doublon, et un autre etablissement qui emet en meme temps commence sa propre serie a 1.
///
/// Un rendez-vous plante dans l'audit (ecrit apres l'attribution du numero, avant le commit) tient
/// la premiere emission ouverte, pour que la seconde lise bien la serie avant le commit ; il se
/// libere seul apres un delai, la seconde etant alors bloquee sur l'index et non dans l'audit.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresInvoiceNumberingConcurrencyTests(PostgresDatabaseFixture fixture)
{
    private static readonly TimeSpan RendezvousTimeout = TimeSpan.FromSeconds(3);

    [PostgresFact]
    public async Task Deux_emissions_simultanees_du_meme_etablissement_prennent_deux_numeros_consecutifs()
    {
        var suffix = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var unitCode = $"PGF{suffix}";
        var otherUnitCode = $"PGG{suffix}";
        var customerCode = $"PGC{suffix}";

        await ArrangeAsync(unitCode, otherUnitCode, customerCode);

        var firstDraft = await CreateDraftAsync(customerCode, unitCode);
        var secondDraft = await CreateDraftAsync(customerCode, unitCode);
        var otherDraft = await CreateDraftAsync(customerCode, otherUnitCode);

        var rendezvous = new Rendezvous(RendezvousTimeout);

        await using var firstDbContext = fixture.CreateDbContext();
        await using var secondDbContext = fixture.CreateDbContext();
        await using var otherDbContext = fixture.CreateDbContext();

        var first = Task.Run(() => CreateBilling(firstDbContext, rendezvous)
            .IssueInvoiceAsync(firstDraft, null, new OperationContext(null, "caisse.une", "127.0.0.1"), CancellationToken.None));
        var second = Task.Run(() => CreateBilling(secondDbContext, rendezvous)
            .IssueInvoiceAsync(secondDraft, null, new OperationContext(null, "caisse.deux", "127.0.0.1"), CancellationToken.None));
        var other = Task.Run(() => CreateBilling(otherDbContext, rendezvous: null)
            .IssueInvoiceAsync(otherDraft, null, new OperationContext(null, "caisse.autre", "127.0.0.1"), CancellationToken.None));

        var results = await Task.WhenAll(first, second, other);

        Assert.All(results, result => Assert.True(result.Succeeded, $"{result.ErrorType} : {result.Error}"));

        await using var verification = fixture.CreateDbContext();

        var issued = await verification.Invoices
            .AsNoTracking()
            .Where(invoice => invoice.HotelUnitCode == unitCode && invoice.Status == InvoiceStatus.Issued)
            .Select(invoice => new { invoice.Number, invoice.IssuedSequence, invoice.NumberPrefix })
            .ToArrayAsync();

        Assert.Equal(new int?[] { 1, 2 }, issued.Select(invoice => invoice.IssuedSequence).Order().ToArray());
        Assert.All(issued, invoice => Assert.Equal(unitCode, invoice.NumberPrefix));
        Assert.Equal(2, issued.Select(invoice => invoice.Number).Distinct().Count());

        var otherIssued = await verification.Invoices
            .AsNoTracking()
            .SingleAsync(invoice => invoice.HotelUnitCode == otherUnitCode);

        Assert.Equal(1, otherIssued.IssuedSequence);
        Assert.StartsWith($"FAC-{otherUnitCode}-", otherIssued.Number);

        // Chaque facture emise figure une fois au registre TVA : la tentative perdue de la seconde
        // emission a ete annulee avec son point de sauvegarde, sans ligne orpheline.
        var invoiceIds = new[] { firstDraft, secondDraft, otherDraft };
        var registerLines = await verification.Set<RaqmiSystem.Domain.Fiscalite.VatSalesRegisterEntry>()
            .AsNoTracking()
            .CountAsync(entry => invoiceIds.Contains(entry.InvoiceId));

        Assert.Equal(3, registerLines);
    }

    private async Task ArrangeAsync(string unitCode, string otherUnitCode, string customerCode)
    {
        await using var dbContext = fixture.CreateDbContext();

        dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Hotel numerotation", HotelUnitType.Hotel));
        dbContext.HotelUnits.Add(new HotelUnit(otherUnitCode, "Autre hotel", HotelUnitType.Hotel));
        dbContext.Customers.Add(new Customer(customerCode, "Client PostgreSQL", CustomerType.Company));

        // L'emetteur doit etre identifie pour emettre. La base PostgreSQL des tests est partagee :
        // la ligne de parametrage n'est ecrite que si aucun test ne l'a deja fait.
        if (!await dbContext.Set<ApplicationSettings>().AnyAsync())
        {
            var settings = new ApplicationSettings(
                "Hotel PostgreSQL",
                "098765432112345",
                "16/00-1234567B99",
                "16012345678",
                "543211234509876",
                "Boulevard des Martyrs",
                "Alger");
            settings.MarkCreated("tests", DateTimeOffset.UtcNow);
            dbContext.Set<ApplicationSettings>().Add(settings);
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task<Guid> CreateDraftAsync(string customerCode, string unitCode)
    {
        await using var dbContext = fixture.CreateDbContext();

        var draft = await SalesTestServices.CreateBillingService(dbContext, new AuditLogWriter(dbContext))
            .CreateInvoiceAsync(
                new CreateInvoiceRequest(
                    customerCode,
                    unitCode,
                    new DateOnly(2031, 2, 1),
                    [new InvoiceLineRequest("Nuitee", 1m, 10_000m, 19m)]),
                new OperationContext(null, "tests", "127.0.0.1"),
                CancellationToken.None);

        Assert.True(draft.Succeeded, draft.Error);
        return draft.Value!.Id;
    }

    private static BillingService CreateBilling(RaqmiDbContext dbContext, Rendezvous? rendezvous)
    {
        return SalesTestServices.CreateBillingService(
            dbContext,
            rendezvous is null
                ? new AuditLogWriter(dbContext)
                : new RendezvousAuditLogWriter(new AuditLogWriter(dbContext), rendezvous));
    }

    /// <summary>Libere les emissions quand deux y sont arrivees, ou apres le delai.</summary>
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
