using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Documents;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Documents;
using RaqmiSystem.Infrastructure.Fiscalite;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le droit de timbre (P1-3) dans le cablage reel : emission d'une facture payable en especes,
/// encaissement du net a payer, refus d'un autre mode, contre-passation par l'avoir, registre TVA
/// intact, bareme parametrable, et ligne distincte sur le PDF.
/// </summary>
public sealed class StampDutyBillingTests
{
    // 2 heures de spa a 3 000 DA HT, TVA 9 % : 6 540 DA TTC, soit 66 tranches x 1 DA de timbre.
    private const decimal ExpectedTtc = 6_540m;
    private const decimal ExpectedStampDuty = 66m;

    [Fact]
    public async Task Une_facture_emise_payable_en_especes_porte_le_droit_et_l_encaisse_avec_le_reglement()
    {
        await using var harness = await SalesHarness.CreateAsync();

        var issued = await IssueAsync(harness, PaymentMethod.Cash);

        Assert.Equal(ExpectedTtc, issued.TotalInclVat);
        Assert.Equal(PaymentMethod.Cash, issued.SettlementMethod);
        Assert.Equal(ExpectedStampDuty, issued.StampDutyAmount);
        Assert.Equal(ExpectedTtc + ExpectedStampDuty, issued.TotalToPay);

        // Le registre TVA ignore le droit de timbre : base et TVA de la facture, rien d'autre.
        var register = await harness.DbContext.Set<VatSalesRegisterEntry>().AsNoTracking()
            .SingleAsync(entry => entry.InvoiceId == issued.Id);
        Assert.Equal(6_000m, register.BaseHt);
        Assert.Equal(540m, register.VatAmount);

        // Un autre mode est refuse : la piece emise annonce un droit en especes.
        var byCard = await harness.Billing.PayInvoiceAsync(
            issued.Id, new PayInvoiceRequest(PaymentMethod.Card, SalesHarness.BankAccountCode), SalesHarness.Context, CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Validation, byCard.ErrorType);
        Assert.Contains("especes", byCard.Error);

        harness.DbContext.ChangeTracker.Clear();

        var paid = await harness.Billing.PayInvoiceAsync(
            issued.Id, new PayInvoiceRequest(PaymentMethod.Cash), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(paid);
        Assert.Equal(ExpectedTtc + ExpectedStampDuty, paid.Value!.Receipt!.Amount);
        Assert.Contains("droit de timbre", paid.Value.Receipt.Notes);
        Assert.Equal(1, await harness.DbContext.Set<CashReceipt>().CountAsync());
    }

    [Fact]
    public async Task Une_facture_reglee_par_carte_ne_porte_aucun_droit()
    {
        await using var harness = await SalesHarness.CreateAsync();

        var issued = await IssueAsync(harness, null);
        Assert.Equal(0m, issued.StampDutyAmount);

        var paid = await harness.Billing.PayInvoiceAsync(
            issued.Id, new PayInvoiceRequest(PaymentMethod.Card, SalesHarness.BankAccountCode), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(paid);
        Assert.Equal(ExpectedTtc, paid.Value!.Receipt!.Amount);
        Assert.Equal(0m, paid.Value.Invoice.StampDutyAmount);
        Assert.Equal(PaymentMethod.Card, paid.Value.Invoice.SettlementMethod);
    }

    [Fact]
    public async Task L_avoir_contre_passe_le_droit_sans_l_ecrire_au_registre_TVA()
    {
        await using var harness = await SalesHarness.CreateAsync();

        var issued = await IssueAsync(harness, PaymentMethod.Cash);

        var credited = await harness.Billing.IssueCreditNoteAsync(
            issued.Id, new IssueCreditNoteRequest("Prestation non rendue"), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(credited);
        var note = credited.Value!;
        Assert.Equal(ExpectedTtc, note.TotalInclVat);
        Assert.Equal(ExpectedStampDuty, note.StampDutyAmount);
        Assert.Equal(ExpectedTtc + ExpectedStampDuty, note.TotalToRefund);

        var avoir = await harness.DbContext.Set<VatSalesRegisterEntry>().AsNoTracking()
            .SingleAsync(entry => entry.PieceNumber == note.Number);
        Assert.Equal(VatMovementType.Avoir, avoir.Type);
        Assert.Equal(note.TotalExclVat, avoir.BaseHt);
        Assert.Equal(note.TotalVat, avoir.VatAmount);

        var invoice = await harness.Billing.GetInvoiceAsync(issued.Id, CancellationToken.None);
        Assert.Equal(ExpectedStampDuty, invoice.Value!.CreditedStampDuty);
        Assert.Equal(0m, invoice.Value.StampDutyDue);
        Assert.Equal(0m, invoice.Value.AmountDueWithStampDuty);
    }

    [Fact]
    public async Task Le_bareme_enregistre_remplace_le_bareme_par_defaut()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var service = new StampDutyService(harness.DbContext, harness.AuditWriter);

        var initial = await service.GetScheduleAsync(CancellationToken.None);
        Assert.False(initial.IsConfigured);
        Assert.True(initial.IsEnabled);
        Assert.Equal(300m, initial.ExemptionThreshold);
        Assert.Equal(100m, initial.TrancheSize);
        Assert.Equal(1m, initial.FirstBracketRate);
        Assert.Equal(1.5m, initial.SecondBracketRate);
        Assert.Equal(2m, initial.AboveRate);
        Assert.Equal(5m, initial.MinimumDuty);
        Assert.Null(initial.MaximumDuty);

        var simulated = await service.SimulateAsync(1_190m, CancellationToken.None);
        Assert.Equal(12m, simulated.Value!.StampDuty);
        Assert.Equal(1_202m, simulated.Value.TotalToPay);

        var refused = await service.SaveScheduleAsync(
            new SaveStampDutyScheduleRequest(true, 300m, 0m, 30_000m, 1m, 100_000m, 1.5m, 2m, 5m, null, null),
            SalesHarness.Context,
            CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Validation, refused.ErrorType);

        var saved = await service.SaveScheduleAsync(
            new SaveStampDutyScheduleRequest(true, 300m, 100m, 30_000m, 2m, 100_000m, 3m, 4m, 100m, 50_000m, "LF de test"),
            SalesHarness.Context,
            CancellationToken.None);
        SalesHarness.AssertSucceeded(saved);
        Assert.True(saved.Value!.IsConfigured);

        harness.DbContext.ChangeTracker.Clear();
        Assert.Equal("LF de test", (await service.GetScheduleAsync(CancellationToken.None)).LegalReference);
        Assert.True(await harness.DbContext.AuditLogs.AnyAsync(log => log.Action == "fiscalite.stamp_duty_schedule.saved"));

        // 66 tranches x 2 DA = 132 DA, au-dessus du minimum de 100 DA.
        var issued = await IssueAsync(harness, PaymentMethod.Cash);
        Assert.Equal(132m, issued.StampDutyAmount);
    }

    [Fact]
    public async Task Le_PDF_de_la_facture_et_de_l_avoir_imprime_le_droit_en_ligne_distincte()
    {
        await using var harness = await SalesHarness.CreateAsync();

        var issued = await IssueAsync(harness, PaymentMethod.Cash);
        var model = InvoiceDocumentModelBuilder.Build(issued, null, DocumentsTestData.Settings());

        Assert.True(model.HasStampDuty);
        Assert.Equal(ExpectedStampDuty, model.StampDutyAmount);
        Assert.Equal(ExpectedTtc + ExpectedStampDuty, model.NetTotal);
        Assert.Equal(ExpectedTtc, model.TotalInclVat);
        Assert.Equal(InvoiceDocumentDefaults.StampDutyInvoiceLabel, model.StampDutyLabel);
        Assert.Equal(InvoiceDocumentDefaults.CashPaymentTermsMention, model.PaymentTerms);

        // Le recapitulatif TVA ne connait pas le timbre.
        Assert.Equal(model.TotalVat, model.VatSummary.Sum(rate => rate.VatAmount));

        var pdf = new QuestPdfInvoiceRenderer().Render(model);
        Assert.True(pdf.Length > 1_000);

        var credited = await harness.Billing.IssueCreditNoteAsync(
            issued.Id, new IssueCreditNoteRequest("Prestation non rendue"), SalesHarness.Context, CancellationToken.None);
        SalesHarness.AssertSucceeded(credited);

        var creditModel = InvoiceDocumentModelBuilder.BuildCreditNote(credited.Value!, null, DocumentsTestData.Settings());
        Assert.True(creditModel.HasStampDuty);
        Assert.Equal(InvoiceDocumentDefaults.StampDutyCreditNoteLabel, creditModel.StampDutyLabel);
        Assert.Equal(ExpectedTtc + ExpectedStampDuty, creditModel.NetTotal);
        Assert.True(new QuestPdfInvoiceRenderer().Render(creditModel).Length > 1_000);

        // Sans droit, le gabarit est celui d'avant : ni ligne de timbre ni net a payer.
        var plain = InvoiceDocumentModelBuilder.Build(DocumentsTestData.IssuedInvoice(), null, DocumentsTestData.Settings());
        Assert.False(plain.HasStampDuty);
        Assert.Null(plain.NetTotal);
        Assert.Equal(InvoiceDocumentDefaults.PaymentTermsMention, plain.PaymentTerms);
    }

    private static async Task<InvoiceResponse> IssueAsync(SalesHarness harness, PaymentMethod? settlementMethod)
    {
        var draft = await harness.Billing.CreateInvoiceAsync(
            new CreateInvoiceRequest(
                SalesHarness.CustomerCode,
                SalesHarness.UnitCode,
                SalesHarness.Today,
                new[] { new InvoiceLineRequest(null, 2m, ArticleCode: SalesHarness.SpaArticle) }),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(draft);

        var issued = await harness.Billing.IssueInvoiceAsync(
            draft.Value!.Id,
            new IssueInvoiceRequest(SettlementMethod: settlementMethod),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(issued);

        return issued.Value!;
    }
}
