using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Inventory;
using RaqmiSystem.Infrastructure.Billing;
using RaqmiSystem.Infrastructure.Catalog;
using RaqmiSystem.Infrastructure.Inventory;
using RaqmiSystem.Infrastructure.Settings;
using RaqmiSystem.Infrastructure.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// L'emission d'une facture et sa ligne au registre TVA ventes forment UNE operation : une
/// facture emise figure au registre (une ligne, son numero, ses totaux), ou rien n'est ecrit.
/// Auparavant la ligne suivait le commit de la facture : un echec entre les deux laissait une
/// facture emise absente du registre, sans reprise possible. Les deux chemins sont couverts :
/// prestation seule (numero avec retentative sur collision) et sortie de stock (Serializable).
/// </summary>
public sealed class InvoiceIssuanceVatRegisterTests
{
    [Fact]
    public async Task Une_facture_emise_porte_exactement_une_ligne_au_registre_avec_son_numero_et_ses_totaux()
    {
        await using var harness = await SalesHarness.CreateAsync();

        var draft = await CreateDraftAsync(harness.Billing, new InvoiceLineRequest(null, 2m, ArticleCode: SalesHarness.SpaArticle));
        var issued = await harness.Billing.IssueInvoiceAsync(draft.Id, null, SalesHarness.Context, CancellationToken.None);
        SalesHarness.AssertSucceeded(issued);

        harness.DbContext.ChangeTracker.Clear();
        var line = await harness.DbContext.Set<VatSalesRegisterEntry>().AsNoTracking()
            .SingleAsync(entry => entry.InvoiceId == draft.Id);

        Assert.Equal(issued.Value!.Number, line.PieceNumber);
        Assert.Equal(VatMovementType.Vente, line.Type);
        Assert.Equal(issued.Value.TotalExclVat, line.BaseHt);
        Assert.Equal(issued.Value.TotalVat, line.VatAmount);
    }

    [Fact]
    public async Task Si_le_registre_refuse_la_ligne_la_facture_sans_stock_reste_un_brouillon_sans_numero()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var failing = CreateBillingWithFailingRegister(harness);

        var draft = await CreateDraftAsync(failing, new InvoiceLineRequest(null, 2m, ArticleCode: SalesHarness.SpaArticle));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failing.IssueInvoiceAsync(draft.Id, null, SalesHarness.Context, CancellationToken.None));

        await AssertStillDraftAsync(harness, draft.Id);
    }

    [Fact]
    public async Task Si_le_registre_refuse_la_ligne_la_facture_avec_stock_reste_un_brouillon_et_le_stock_intact()
    {
        await using var harness = await SalesHarness.CreateAsync();
        await harness.EnterStockAsync(SalesHarness.CocaStockItem, 10m, 80.00m);
        var failing = CreateBillingWithFailingRegister(harness);

        var draft = await CreateDraftAsync(failing, new InvoiceLineRequest(null, 3m, ArticleCode: SalesHarness.CocaArticle));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failing.IssueInvoiceAsync(draft.Id, new IssueInvoiceRequest(SalesHarness.WarehouseCode), SalesHarness.Context, CancellationToken.None));

        await AssertStillDraftAsync(harness, draft.Id);
        Assert.Equal(10m, await harness.StockAsync(SalesHarness.CocaStockItem));
        Assert.Empty(await harness.SaleMovementsAsync());
    }

    private static async Task AssertStillDraftAsync(SalesHarness harness, Guid invoiceId)
    {
        harness.DbContext.ChangeTracker.Clear();

        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(invoice => invoice.Id == invoiceId);
        Assert.Equal(InvoiceStatus.Draft, stored.Status);
        Assert.Null(stored.Number);
        Assert.False(await harness.DbContext.Set<VatSalesRegisterEntry>().AnyAsync(entry => entry.InvoiceId == invoiceId));
    }

    private static async Task<InvoiceResponse> CreateDraftAsync(BillingService billing, InvoiceLineRequest line)
    {
        var draft = await billing.CreateInvoiceAsync(
            new CreateInvoiceRequest(SalesHarness.CustomerCode, SalesHarness.UnitCode, SalesHarness.Today, new[] { line }),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(draft);
        return draft.Value!;
    }

    /// <summary>Le cablage reel de la facturation, sauf le registre TVA, qui refuse toute vente.</summary>
    private static BillingService CreateBillingWithFailingRegister(SalesHarness harness)
    {
        var inventory = new InventoryService(harness.DbContext, harness.AuditWriter);

        return new BillingService(
            harness.DbContext,
            harness.AuditWriter,
            new ApplicationSettingsService(harness.DbContext, harness.AuditWriter),
            new CatalogService(harness.DbContext, harness.AuditWriter, inventory),
            inventory,
            new TreasuryService(harness.DbContext, harness.AuditWriter, new OpenApprovalGate()),
            new FailingVatRegister());
    }

    private sealed class FailingVatRegister : IVatRegisterService
    {
        public Task RegisterSaleAsync(RegisterVatSaleRequest request, OperationContext context, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Registre TVA indisponible (panne simulee).");

        public Task RegisterPurchaseAsync(RegisterVatPurchaseRequest request, OperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyCollection<VatSalesRegisterEntryResponse>> GetSalesRegisterAsync(int year, int month, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyCollection<VatPurchaseRegisterEntryResponse>> GetPurchasesRegisterAsync(int year, int month, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ApplicationResult<VatPurchaseRegisterEntryResponse>> CreateManualPurchaseEntryAsync(
            CreateVatPurchaseEntryRequest request, OperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ApplicationResult<int>> ImportApprovedPurchaseOrdersAsync(
            int year, int month, OperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class OpenApprovalGate : IApprovalGate
    {
        public Task<ApplicationResult<bool>> IsApprovedAsync(
            ApprovalSubjectType type, string reference, CancellationToken cancellationToken)
            => Task.FromResult(ApplicationResult<bool>.Success(true));
    }
}
