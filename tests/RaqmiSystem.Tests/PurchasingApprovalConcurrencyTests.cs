using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Inventory;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Fiscalite;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Infrastructure.Purchasing;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture de regression de la course a laquelle l'approbation d'un bon de commande etait
/// exposee tant qu'elle lisait le statut, controlait, puis enregistrait SANS transaction ni
/// re-verification en base : une annulation validee entre la lecture et l'enregistrement etait
/// ecrasee, et le bon annule revenait « Approuve » avec un numero - deux operations reussies pour
/// un seul etat final.
///
/// L'annulation concurrente est declenchee depuis la fenetre exacte que l'ancienne implementation
/// laissait ouverte : le controle des articles (<see cref="IStockCostProvider"/>), appele apres la
/// lecture du brouillon et avant l'enregistrement. Elle passe par un second DbContext sur une
/// seconde connexion a la meme base SQLite fichier (la base ":memory:" partagee ne peut pas porter
/// deux transactions concurrentes). Le delai de verrou est court : quand l'approbation tient sa
/// transaction, l'annulation se heurte au verrou et repart en 409 au lieu d'attendre 30 s.
/// </summary>
public sealed class PurchasingApprovalConcurrencyTests
{
    private const string SupplierCode = "FRN-CONC";

    private const string WarehouseCode = "DEP-CONC";

    private const string ItemCode = "ART-CONC";

    private static readonly OperationContext Approver = new(null, "approbateur", "127.0.0.1");

    private static readonly OperationContext Canceller = new(null, "acheteur", "127.0.0.1");

    [Fact]
    public async Task An_approval_and_a_cancellation_of_the_same_draft_cannot_both_succeed()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"raqmi-purchasing-approval-race-{Guid.NewGuid():N}.sqlite");

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString();

        try
        {
            var orderId = await ArrangeDraftAsync(connectionString);

            await using var cancelDbContext = CreateDbContext(connectionString);
            var cancelService = CreateService(cancelDbContext, new PurchasingStockCostStub(ItemCode));

            ApplicationResult<PurchaseOrderResponse>? cancellation = null;

            var interleavingCostProvider = new InterleavingCostProvider(ItemCode, async () =>
            {
                cancellation = await cancelService.CancelOrderAsync(
                    orderId,
                    new CancelPurchaseOrderRequest("Commande passee en double"),
                    Canceller,
                    CancellationToken.None);
            });

            await using var approveDbContext = CreateDbContext(connectionString);
            var approveService = CreateService(approveDbContext, interleavingCostProvider);

            var approval = await approveService.ApproveOrderAsync(orderId, Approver, CancellationToken.None);

            Assert.NotNull(cancellation);

            var outcomes = new[] { approval, cancellation! };
            var succeeded = outcomes.Count(result => result.Succeeded);

            Assert.True(
                succeeded == 1,
                $"Exactly one of the approval and the cancellation may go through; {succeeded} did " +
                $"(approval: {approval.Succeeded} {approval.Error}; cancellation: {cancellation!.Succeeded} {cancellation.Error}).");

            var refused = outcomes.Single(result => !result.Succeeded);
            Assert.Equal(ApplicationErrorType.Conflict, refused.ErrorType);

            await using var verificationDbContext = CreateDbContext(connectionString);

            var stored = await verificationDbContext.Set<PurchaseOrder>()
                .AsNoTracking()
                .SingleAsync(order => order.Id == orderId);

            // The persisted state is the winner's, never a mix: an approved order carries its
            // number, a cancelled one carries none.
            if (approval.Succeeded)
            {
                Assert.Equal(PurchaseOrderStatus.Approved, stored.Status);
                Assert.NotNull(stored.Number);
            }
            else
            {
                Assert.Equal(PurchaseOrderStatus.Cancelled, stored.Status);
                Assert.Null(stored.Number);
            }
        }
        finally
        {
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    private static async Task<Guid> ArrangeDraftAsync(string connectionString)
    {
        await using var dbContext = CreateDbContext(connectionString);
        await dbContext.Database.EnsureCreatedAsync();

        dbContext.Set<Supplier>().Add(new Supplier(
            SupplierCode,
            "SARL Concurrence",
            SupplierType.Company,
            nif: "098765432100001",
            city: "Oran"));

        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, new PurchasingStockCostStub(ItemCode));

        var draft = await service.CreateOrderAsync(
            new CreatePurchaseOrderRequest(
                SupplierCode,
                WarehouseCode,
                new DateOnly(2026, 4, 12),
                [new PurchaseOrderLineRequest(ItemCode, "Article de test", 5m, 100.00m)]),
            Canceller,
            CancellationToken.None);

        Assert.True(draft.Succeeded, draft.Error);

        return draft.Value!.Id;
    }

    private static RaqmiDbContext CreateDbContext(string connectionString)
    {
        return new RaqmiDbContext(
            new DbContextOptionsBuilder<RaqmiDbContext>()
                .UseSqlite(connectionString)
                .Options);
    }

    private static PurchasingService CreateService(RaqmiDbContext dbContext, IStockCostProvider stockCosts)
    {
        return new PurchasingService(
            dbContext,
            new AuditLogWriter(dbContext),
            new PurchasingStockOperationStub(),
            stockCosts,
            new VatRegisterService(dbContext, new AuditLogWriter(dbContext)));
    }

    /// <summary>
    /// Answers like <see cref="PurchasingStockCostStub"/>, but runs the concurrent operation the
    /// FIRST time it is consulted - i.e. inside the approval, after the draft was read and before
    /// it is saved.
    /// </summary>
    private sealed class InterleavingCostProvider(string knownItemCode, Func<Task> concurrentOperation) : IStockCostProvider
    {
        private readonly PurchasingStockCostStub _inner = new(knownItemCode);
        private int _calls;

        public async Task<ApplicationResult<ItemCost>> GetAverageCostAsync(string itemCode, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                await concurrentOperation();
            }

            return await _inner.GetAverageCostAsync(itemCode, cancellationToken);
        }
    }
}
