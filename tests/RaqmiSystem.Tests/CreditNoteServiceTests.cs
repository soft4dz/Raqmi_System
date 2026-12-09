using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Billing;
using RaqmiSystem.Infrastructure.Catalog;
using RaqmiSystem.Infrastructure.Fiscalite;
using RaqmiSystem.Infrastructure.Inventory;
using RaqmiSystem.Infrastructure.Settings;
using RaqmiSystem.Infrastructure.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// La facture d'avoir de bout en bout sur une base relationnelle (SQLite ":memory:", cablage reel
/// de la facturation) : numerotation propre, ligne <c>Avoir</c> au registre TVA ecrite dans la
/// transaction de l'emission (P1-15), retranchee par la declaration mensuelle, et refus d'annuler
/// une facture emise.
/// </summary>
public sealed class CreditNoteServiceTests
{
    [Fact]
    public async Task Un_avoir_total_ecrit_une_ligne_Avoir_au_registre_et_neutralise_la_facture()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var invoice = await IssueInvoiceAsync(harness, 2m);

        var result = await harness.Billing.IssueCreditNoteAsync(
            invoice.Id, new IssueCreditNoteRequest("Prestation non rendue"), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(result);
        var note = result.Value!;

        Assert.Matches($@"^AV-VTE1-{DateTime.UtcNow.Year}-\d{{6}}$", note.Number);
        Assert.Equal(invoice.Number, note.OriginalInvoiceNumber);
        Assert.True(note.FullyCreditsInvoice);
        Assert.Equal(invoice.TotalExclVat, note.TotalExclVat);
        Assert.Equal(invoice.TotalVat, note.TotalVat);

        harness.DbContext.ChangeTracker.Clear();

        var registerLines = await harness.DbContext.Set<VatSalesRegisterEntry>().AsNoTracking()
            .Where(entry => entry.InvoiceId == invoice.Id)
            .ToArrayAsync();

        Assert.Equal(2, registerLines.Length);
        var avoir = Assert.Single(registerLines, entry => entry.Type == VatMovementType.Avoir);
        Assert.Equal(note.Number, avoir.PieceNumber);
        Assert.Equal(note.CreditNoteDate, avoir.PieceDate);
        Assert.Equal(note.TotalExclVat, avoir.BaseHt);
        Assert.Equal(note.TotalVat, avoir.VatAmount);

        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(current => current.Id == invoice.Id);
        Assert.Equal(InvoiceStatus.Credited, stored.Status);
        Assert.Equal(invoice.TotalInclVat, stored.CreditedTotalInclVat);
        Assert.Equal(invoice.Number, stored.Number);

        Assert.True(await harness.DbContext.AuditLogs.AsNoTracking()
            .AnyAsync(log => log.Action == "finance.credit_note.issued" && log.EntityId == note.Id.ToString()));

        var listed = await harness.Billing.ListCreditNotesForInvoiceAsync(invoice.Id, CancellationToken.None);
        SalesHarness.AssertSucceeded(listed);
        Assert.Equal(note.Id, Assert.Single(listed.Value!).Id);
    }

    [Fact]
    public async Task Les_avoirs_ont_leur_propre_sequence_independante_des_factures()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var first = await IssueInvoiceAsync(harness, 1m);
        var second = await IssueInvoiceAsync(harness, 1m);

        var firstNote = await harness.Billing.IssueCreditNoteAsync(
            first.Id, new IssueCreditNoteRequest("Erreur de prix"), SalesHarness.Context, CancellationToken.None);
        var secondNote = await harness.Billing.IssueCreditNoteAsync(
            second.Id, new IssueCreditNoteRequest("Erreur de prix"), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(firstNote);
        SalesHarness.AssertSucceeded(secondNote);

        var year = DateTime.UtcNow.Year;
        Assert.Equal($"AV-VTE1-{year}-000001", firstNote.Value!.Number);
        Assert.Equal($"AV-VTE1-{year}-000002", secondNote.Value!.Number);

        // La sequence des factures n'a pas avance pour autant.
        var third = await IssueInvoiceAsync(harness, 1m);
        Assert.Equal($"FAC-VTE1-{year}-000003", third.Number);
    }

    [Fact]
    public async Task La_declaration_du_mois_retranche_la_TVA_de_l_avoir_partiel()
    {
        await using var harness = await SalesHarness.CreateAsync();

        // 4 heures de spa a 3 000 HT, TVA 9 % : base 12 000, TVA 1 080.
        var invoice = await IssueInvoiceAsync(harness, 4m);

        // Une heure creditee : base 3 000, TVA 270.
        var note = await harness.Billing.IssueCreditNoteAsync(
            invoice.Id,
            new IssueCreditNoteRequest("Une heure annulee", new[] { new CreditNoteLineRequest(1, 1m) }),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(note);
        Assert.Equal(3_000m, note.Value!.TotalExclVat);
        Assert.Equal(270m, note.Value.TotalVat);
        Assert.False(note.Value.FullyCreditsInvoice);

        var today = DateTime.UtcNow;
        var declarations = new VatDeclarationService(harness.DbContext, harness.AuditWriter);
        var declaration = await declarations.CalculateAsync(today.Year, today.Month, SalesHarness.Context, CancellationToken.None);

        Assert.True(declaration.Succeeded, declaration.Error);
        Assert.Equal(9_000m, declaration.Value!.BaseHtVentes);
        Assert.Equal(810m, declaration.Value.TvaCollectee);

        // La facture reste due pour ce qui n'a pas ete credite.
        var reloaded = await harness.Billing.GetInvoiceAsync(invoice.Id, CancellationToken.None);
        SalesHarness.AssertSucceeded(reloaded);
        Assert.Equal(InvoiceStatus.Issued, reloaded.Value!.Status);
        Assert.Equal(3_270m, reloaded.Value.CreditedTotalInclVat);
        Assert.Equal(invoice.TotalInclVat - 3_270m, reloaded.Value.AmountDue);
    }

    [Fact]
    public async Task Une_facture_emise_ne_s_annule_plus_et_sa_TVA_reste_au_registre()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var invoice = await IssueInvoiceAsync(harness, 1m);

        var cancelled = await harness.Billing.CancelInvoiceAsync(
            invoice.Id, new CancelInvoiceRequest("Facture en double"), SalesHarness.Context, CancellationToken.None);

        Assert.False(cancelled.Succeeded);
        Assert.Equal(ApplicationErrorType.Validation, cancelled.ErrorType);
        Assert.Contains("avoir", cancelled.Error, StringComparison.OrdinalIgnoreCase);

        harness.DbContext.ChangeTracker.Clear();
        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(current => current.Id == invoice.Id);
        Assert.Equal(InvoiceStatus.Issued, stored.Status);
    }

    [Fact]
    public async Task Un_avoir_sur_un_brouillon_ou_au_dela_du_reste_est_refuse()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var draft = await CreateDraftAsync(harness.Billing, 1m);

        var onDraft = await harness.Billing.IssueCreditNoteAsync(
            draft.Id, new IssueCreditNoteRequest("Motif"), SalesHarness.Context, CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Validation, onDraft.ErrorType);

        var invoice = await IssueInvoiceAsync(harness, 2m);
        var tooMuch = await harness.Billing.IssueCreditNoteAsync(
            invoice.Id,
            new IssueCreditNoteRequest("Motif", new[] { new CreditNoteLineRequest(1, 3m) }),
            SalesHarness.Context,
            CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Validation, tooMuch.ErrorType);

        var unknown = await harness.Billing.IssueCreditNoteAsync(
            Guid.NewGuid(), new IssueCreditNoteRequest("Motif"), SalesHarness.Context, CancellationToken.None);
        Assert.Equal(ApplicationErrorType.NotFound, unknown.ErrorType);

        harness.DbContext.ChangeTracker.Clear();
        Assert.False(await harness.DbContext.Set<CreditNote>().AnyAsync());
        Assert.False(await harness.DbContext.Set<VatSalesRegisterEntry>().AnyAsync(entry => entry.Type == VatMovementType.Avoir));
    }

    [Fact]
    public async Task Si_le_registre_refuse_la_ligne_Avoir_rien_n_est_ecrit()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var invoice = await IssueInvoiceAsync(harness, 2m);
        var failing = CreateBillingWithRegisterRefusingCreditNotes(harness);

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.IssueCreditNoteAsync(
            invoice.Id, new IssueCreditNoteRequest("Motif"), SalesHarness.Context, CancellationToken.None));

        harness.DbContext.ChangeTracker.Clear();

        Assert.False(await harness.DbContext.Set<CreditNote>().AnyAsync());
        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(current => current.Id == invoice.Id);
        Assert.Equal(InvoiceStatus.Issued, stored.Status);
        Assert.Equal(0m, stored.CreditedTotalInclVat);
        Assert.False(await harness.DbContext.Set<VatSalesRegisterEntry>().AnyAsync(entry => entry.Type == VatMovementType.Avoir));
    }

    private static async Task<InvoiceResponse> CreateDraftAsync(BillingService billing, decimal hours)
    {
        var draft = await billing.CreateInvoiceAsync(
            new CreateInvoiceRequest(
                SalesHarness.CustomerCode,
                SalesHarness.UnitCode,
                SalesHarness.Today,
                new[] { new InvoiceLineRequest(null, hours, ArticleCode: SalesHarness.SpaArticle) }),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(draft);
        return draft.Value!;
    }

    /// <summary>Facture de prestation (spa, 3 000 HT l'heure a 9 %), emise sans sortie de stock.</summary>
    private static async Task<InvoiceResponse> IssueInvoiceAsync(SalesHarness harness, decimal hours)
    {
        var draft = await CreateDraftAsync(harness.Billing, hours);
        var issued = await harness.Billing.IssueInvoiceAsync(draft.Id, null, SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(issued);
        return issued.Value!;
    }

    /// <summary>Le cablage reel, sauf un registre TVA qui accepte les ventes et refuse les avoirs.</summary>
    private static BillingService CreateBillingWithRegisterRefusingCreditNotes(SalesHarness harness)
    {
        var inventory = new InventoryService(harness.DbContext, harness.AuditWriter);

        return new BillingService(
            harness.DbContext,
            harness.AuditWriter,
            new ApplicationSettingsService(harness.DbContext, harness.AuditWriter),
            new CatalogService(harness.DbContext, harness.AuditWriter, inventory),
            inventory,
            new TreasuryService(harness.DbContext, harness.AuditWriter, new OpenApprovalGate()),
            new RegisterRefusingCreditNotes(new VatRegisterService(harness.DbContext, harness.AuditWriter)));
    }

    private sealed class RegisterRefusingCreditNotes(IVatRegisterService inner) : IVatRegisterService
    {
        public Task RegisterSaleAsync(RegisterVatSaleRequest request, OperationContext context, CancellationToken cancellationToken)
            => request.Type == VatMovementType.Avoir
                ? throw new InvalidOperationException("Registre TVA indisponible (panne simulee).")
                : inner.RegisterSaleAsync(request, context, cancellationToken);

        public Task RegisterPurchaseAsync(RegisterVatPurchaseRequest request, OperationContext context, CancellationToken cancellationToken)
            => inner.RegisterPurchaseAsync(request, context, cancellationToken);

        public Task<IReadOnlyCollection<VatSalesRegisterEntryResponse>> GetSalesRegisterAsync(int year, int month, CancellationToken cancellationToken)
            => inner.GetSalesRegisterAsync(year, month, cancellationToken);

        public Task<IReadOnlyCollection<VatPurchaseRegisterEntryResponse>> GetPurchasesRegisterAsync(int year, int month, CancellationToken cancellationToken)
            => inner.GetPurchasesRegisterAsync(year, month, cancellationToken);

        public Task<ApplicationResult<VatPurchaseRegisterEntryResponse>> CreateManualPurchaseEntryAsync(
            CreateVatPurchaseEntryRequest request, OperationContext context, CancellationToken cancellationToken)
            => inner.CreateManualPurchaseEntryAsync(request, context, cancellationToken);

        public Task<ApplicationResult<int>> ImportApprovedPurchaseOrdersAsync(
            int year, int month, OperationContext context, CancellationToken cancellationToken)
            => inner.ImportApprovedPurchaseOrdersAsync(year, month, context, cancellationToken);
    }

    private sealed class OpenApprovalGate : IApprovalGate
    {
        public Task<ApplicationResult<bool>> IsApprovedAsync(
            ApprovalSubjectType type, string reference, CancellationToken cancellationToken)
            => Task.FromResult(ApplicationResult<bool>.Success(true));
    }
}
