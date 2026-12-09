using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Settings;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Ecritures automatiques (P1-6), jouees en HTTP de bout en bout.
///
/// CE QUI EST FIXE ICI : une piece produit SON ecriture, equilibree, liee a elle ; rejouer ne
/// double rien ; un compte absent suspend la piece en le nommant ; une piece annulee voit son
/// ecriture contre-passee ; un brouillon abandonne a la main est regenere ; la centralisation
/// journaliere s'efface devant la generation piece a piece ; le bilan tombe juste.
///
/// Chaque test a SA propre unite : les passages sont lances unite par unite, les compteurs ne
/// voient donc que les pieces du test.
/// </summary>
public sealed class AutomaticPostingTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Ecritures-Automatiques-2026!";
    private const string CustomerAccount = "411000";
    private const string RevenueAccount = "706000";
    private const string Vat19Account = "445719";
    private const string Vat9Account = "445709";
    private const string CashAccount = "530000";
    private const string BankAccount = "512000";
    private const string StampDutyAccount = "447000";

    [Fact]
    public async Task Une_facture_emise_produit_une_ecriture_equilibree_liee_et_une_seule()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUA");
        var date = new DateOnly(2026, 3, 10);

        var invoice = await IssuedInvoiceAsync(client, unit, date,
            [new InvoiceLineRequest("Hébergement", 2m, 5_000m, 9m), new InvoiceLineRequest("Restauration", 1m, 1_000m, 19m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, date);

        var first = await RunAsync(client, unit);
        Assert.Equal(1, first.Generated);
        Assert.Empty(first.Problems);

        var posting = Assert.Single(await PostingsAsync(client, unit, date));
        Assert.Equal(AutomaticPostingSource.SalesInvoice, posting.SourceType);
        Assert.Equal(invoice.Id, posting.SourceId);
        Assert.Equal(invoice.TotalInclVat, posting.Amount);
        Assert.Null(posting.Closure);

        // L'ecriture existe en comptabilite, EN BROUILLON (reglage par defaut), equilibree, et dit
        // de quelle piece elle vient.
        var entry = await Read<JournalEntryResponse>(await client.GetAsync($"/api/v1/accounting/entries/{posting.JournalEntryId}"));
        Assert.Equal(EntryStatus.Draft, entry.Status);
        Assert.True(entry.IsBalanced);
        Assert.Equal(invoice.TotalInclVat, entry.TotalDebit);
        Assert.Equal($"AUTO:FAC:{invoice.Number}", entry.Reference);
        Assert.Contains(entry.Lines, line => line.AccountCode == CustomerAccount && line.Debit == invoice.TotalInclVat);
        Assert.Contains(entry.Lines, line => line.AccountCode == Vat9Account && line.Credit == 900m);
        Assert.Contains(entry.Lines, line => line.AccountCode == Vat19Account && line.Credit == 190m);

        // REJOUER NE DOUBLE RIEN : c'est l'erreur qui ne se voit pas le jour meme.
        var again = await RunAsync(client, unit);
        Assert.Equal(0, again.Generated);
        Assert.Single(await PostingsAsync(client, unit, date));
        Assert.Empty(await PendingAsync(client, unit));

        // La centralisation journaliere du lot 5 refuse desormais cette journee : elle compterait
        // le chiffre d'affaires une seconde fois.
        var preview = await Read<SalesCentralisationPreview>(
            await client.GetAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}/preview"));
        Assert.Contains(preview.Blocking, message => message.Contains("écritures automatiques", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Un_compte_absent_suspend_la_piece_en_le_nommant_et_rien_n_est_ecrit()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUB");
        var date = new DateOnly(2026, 4, 2);

        await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Restauration", 1m, 1_000m, 19m)]);

        // Schema volontairement incomplet : la TVA a 19 % n'a pas de compte.
        await Succeeds(client.PutAsJsonAsync("/api/v1/accounting/feed/schemes",
            new SaveSalesPostingSchemeRequest("VE", CustomerAccount, unit, RevenueAccountVat19: RevenueAccount),
            RaqmiApiFactory.JsonOptions));
        await SaveSettingsAsync(client, unit, date);

        var pending = Assert.Single(await PendingAsync(client, unit));
        Assert.Contains(pending.Blocking, message => message.Contains("TVA collectee du taux 19", StringComparison.OrdinalIgnoreCase));

        var run = await RunAsync(client, unit);
        Assert.Equal(0, run.Generated);
        Assert.Equal(1, run.Pending);
        Assert.Empty(await PostingsAsync(client, unit, date));

        // Le schema complete, la meme piece passe au passage suivant.
        await SaveSchemeAsync(client, unit);
        Assert.Equal(1, (await RunAsync(client, unit)).Generated);
    }

    [Fact]
    public async Task Un_encaissement_par_virement_annule_apres_comptabilisation_est_contre_passe()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUC");
        var date = new DateOnly(2026, 5, 12);

        var invoice = await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Séminaire", 1m, 10_000m, 19m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, date, postImmediately: true);

        var payment = await Read<InvoicePaymentResponse>(await client.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/pay",
            new PayInvoiceRequest(PaymentMethod.BankTransfer, await BankAccountAsync(client), "VIR-" + unit, ReceiptDate: date),
            RaqmiApiFactory.JsonOptions));

        // Un virement ne porte pas de droit de timbre : la banque recoit exactement le TTC.
        Assert.Equal(0m, payment.Invoice.StampDutyAmount);

        var run = await RunAsync(client, unit);
        Assert.Equal(2, run.Generated);
        Assert.Equal(2, run.Posted);
        Assert.Empty(run.Problems);

        var receiptPosting = Assert.Single(await PostingsAsync(client, unit, date),
            row => row.SourceType == AutomaticPostingSource.CashReceipt);
        var receiptEntry = await Read<JournalEntryResponse>(
            await client.GetAsync($"/api/v1/accounting/entries/{receiptPosting.JournalEntryId}"));

        // Banque au debit, client au credit : l'encaissement solde la facture, sans droit de timbre.
        Assert.Equal(EntryStatus.Posted, receiptEntry.Status);
        Assert.Equal(2, receiptEntry.Lines.Count);
        Assert.Contains(receiptEntry.Lines, line => line.AccountCode == BankAccount && line.Debit == invoice.TotalInclVat);
        Assert.Contains(receiptEntry.Lines, line => line.AccountCode == CustomerAccount && line.Credit == invoice.TotalInclVat);
        Assert.Contains(invoice.Number!, receiptEntry.Label);

        // L'encaissement est annule : l'ecriture comptabilisee ne se touche pas, elle se CONTRE-PASSE.
        Assert.NotNull(payment.Receipt);
        await Succeeds(client.PostAsJsonAsync(
            $"/api/v1/treasury/receipts/{payment.Receipt!.Id}/cancel",
            new CancelCashReceiptRequest("Virement rejeté, encaissement saisi par erreur"),
            RaqmiApiFactory.JsonOptions));

        var closing = await RunAsync(client, unit);
        Assert.Equal(1, closing.Reversed);
        Assert.Equal(0, closing.Generated);

        var closed = Assert.Single(await PostingsAsync(client, unit, date),
            row => row.SourceType == AutomaticPostingSource.CashReceipt);
        Assert.Equal(AutomaticPostingClosure.Reversed, closed.Closure);
        Assert.NotNull(closed.ReversalEntryId);

        var reversal = await Read<JournalEntryResponse>(
            await client.GetAsync($"/api/v1/accounting/entries/{closed.ReversalEntryId}"));
        Assert.Equal(EntryStatus.Posted, reversal.Status);
        Assert.Equal(receiptEntry.Id, reversal.ReversesEntryId);
        Assert.Contains(reversal.Lines, line => line.AccountCode == BankAccount && line.Credit == invoice.TotalInclVat);

        // Un passage de plus ne contre-passe pas deux fois.
        Assert.Equal(0, (await RunAsync(client, unit)).Reversed);
    }

    [Fact]
    public async Task Un_reglement_en_especes_porte_le_droit_de_timbre_a_l_etat_et_se_contre_passe_entier()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUT");
        var date = new DateOnly(2026, 5, 19);

        var invoice = await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Séminaire", 1m, 10_000m, 19m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, date, postImmediately: true);

        var payment = await Read<InvoicePaymentResponse>(await client.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/pay",
            new PayInvoiceRequest(PaymentMethod.Cash, ReceiptDate: date),
            RaqmiApiFactory.JsonOptions));

        // P1-3 : le reglement en especes encaisse le TTC PLUS le droit de timbre.
        var stampDuty = payment.Invoice.StampDutyAmount;
        Assert.True(stampDuty > 0m);
        Assert.Equal(invoice.TotalInclVat + stampDuty, payment.Receipt!.Amount);

        var run = await RunAsync(client, unit);
        Assert.Equal(2, run.Posted);
        Assert.Empty(run.Problems);

        var receiptPosting = Assert.Single(await PostingsAsync(client, unit, date),
            row => row.SourceType == AutomaticPostingSource.CashReceipt);
        var receiptEntry = await Read<JournalEntryResponse>(
            await client.GetAsync($"/api/v1/accounting/entries/{receiptPosting.JournalEntryId}"));

        // Caisse : ce qui est reellement encaisse ; client : ce qui est impute a la facture ;
        // Etat : le droit de timbre percu.
        Assert.True(receiptEntry.IsBalanced);
        Assert.Equal(3, receiptEntry.Lines.Count);
        Assert.Contains(receiptEntry.Lines, line => line.AccountCode == CashAccount && line.Debit == invoice.TotalInclVat + stampDuty);
        Assert.Contains(receiptEntry.Lines, line => line.AccountCode == CustomerAccount && line.Credit == invoice.TotalInclVat);
        Assert.Contains(receiptEntry.Lines, line => line.AccountCode == StampDutyAccount && line.Credit == stampDuty);

        await Succeeds(client.PostAsJsonAsync(
            $"/api/v1/treasury/receipts/{payment.Receipt.Id}/cancel",
            new CancelCashReceiptRequest("Encaissement saisi sur la mauvaise facture"),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(1, (await RunAsync(client, unit)).Reversed);

        var closed = Assert.Single(await PostingsAsync(client, unit, date),
            row => row.SourceType == AutomaticPostingSource.CashReceipt);
        var reversal = await Read<JournalEntryResponse>(
            await client.GetAsync($"/api/v1/accounting/entries/{closed.ReversalEntryId}"));

        // La contre-passation rend aussi le droit : caisse, client ET Etat reviennent a zero.
        Assert.True(reversal.IsBalanced);
        Assert.Contains(reversal.Lines, line => line.AccountCode == CashAccount && line.Credit == invoice.TotalInclVat + stampDuty);
        Assert.Contains(reversal.Lines, line => line.AccountCode == CustomerAccount && line.Debit == invoice.TotalInclVat);
        Assert.Contains(reversal.Lines, line => line.AccountCode == StampDutyAccount && line.Debit == stampDuty);
    }

    [Fact]
    public async Task Un_avoir_apres_reglement_en_especes_rend_le_droit_de_timbre_percu()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUV");
        var date = new DateOnly(2026, 6, 9);

        var invoice = await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Hébergement", 1m, 8_000m, 9m)]);
        await SaveSchemeAsync(client, unit);
        // L'avoir est date du jour reel : la date de depart le precede donc a coup sur.
        await SaveSettingsAsync(client, unit, new DateOnly(2026, 1, 1));

        var payment = await Read<InvoicePaymentResponse>(await client.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/pay",
            new PayInvoiceRequest(PaymentMethod.Cash, ReceiptDate: date),
            RaqmiApiFactory.JsonOptions));
        Assert.True(payment.Invoice.StampDutyAmount > 0m);

        var note = await Read<CreditNoteResponse>(await client.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/credit-notes",
            new IssueCreditNoteRequest("Séjour annulé après règlement"),
            RaqmiApiFactory.JsonOptions));
        Assert.True(note.StampDutyAmount > 0m);

        var run = await RunAsync(client, unit);
        Assert.Equal(3, run.Generated);
        Assert.Empty(run.Problems);

        var creditPosting = Assert.Single(await PostingsAsync(client, unit, new DateOnly(2000, 1, 1), new DateOnly(2100, 12, 31)),
            row => row.SourceType == AutomaticPostingSource.CreditNote);
        var entry = await Read<JournalEntryResponse>(await client.GetAsync($"/api/v1/accounting/entries/{creditPosting.JournalEntryId}"));

        // Le droit deja verse a l'Etat est rendu au client : le compte d'Etat est debite, le
        // client credite du TTC plus le droit.
        Assert.True(entry.IsBalanced);
        Assert.Contains(entry.Lines, line => line.AccountCode == CustomerAccount && line.Credit == note.TotalInclVat + note.StampDutyAmount);
        Assert.Contains(entry.Lines, line => line.AccountCode == StampDutyAccount && line.Debit == note.StampDutyAmount);
        Assert.Contains(entry.Lines, line => line.AccountCode == RevenueAccount && line.Debit == 8_000m);
    }

    [Fact]
    public async Task Un_avoir_inverse_l_ecriture_de_sa_facture()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUD");
        var date = new DateOnly(2026, 6, 3);

        var invoice = await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Hébergement", 1m, 8_000m, 9m)]);
        await SaveSchemeAsync(client, unit);
        // L'avoir est date du jour reel : la date de depart le precede donc a coup sur.
        await SaveSettingsAsync(client, unit, new DateOnly(2026, 1, 1));

        var note = await Read<CreditNoteResponse>(await client.PostAsJsonAsync(
            $"/api/v1/billing/invoices/{invoice.Id}/credit-notes",
            new IssueCreditNoteRequest("Séjour écourté"),
            RaqmiApiFactory.JsonOptions));

        var run = await RunAsync(client, unit);
        Assert.Equal(2, run.Generated);

        var creditPosting = Assert.Single(await PostingsAsync(client, unit, new DateOnly(2000, 1, 1), new DateOnly(2100, 12, 31)),
            row => row.SourceType == AutomaticPostingSource.CreditNote);
        Assert.Equal(note.Id, creditPosting.SourceId);

        var entry = await Read<JournalEntryResponse>(await client.GetAsync($"/api/v1/accounting/entries/{creditPosting.JournalEntryId}"));
        Assert.True(entry.IsBalanced);
        Assert.Contains(entry.Lines, line => line.AccountCode == CustomerAccount && line.Credit == invoice.TotalInclVat);
        Assert.Contains(entry.Lines, line => line.AccountCode == RevenueAccount && line.Debit == 8_000m);
        Assert.Contains(entry.Lines, line => line.AccountCode == Vat9Account && line.Debit == 720m);
    }

    [Fact]
    public async Task Un_brouillon_abandonne_a_la_main_est_regenere_et_l_historique_reste()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUE");
        var date = new DateOnly(2026, 7, 7);

        await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Location de salle", 1m, 4_000m, 19m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, date);

        await RunAsync(client, unit);
        var first = Assert.Single(await PostingsAsync(client, unit, date));

        // Le comptable ecarte le brouillon (mauvais compte, par exemple)...
        await Succeeds(client.PostAsJsonAsync($"/api/v1/accounting/entries/{first.JournalEntryId}/cancel",
            new CancelJournalEntryRequest("Compte de produit à revoir"), RaqmiApiFactory.JsonOptions));

        // ... et le passage suivant libere la piece puis la regenere.
        var run = await RunAsync(client, unit);
        Assert.Equal(1, run.Abandoned);
        Assert.Equal(1, run.Generated);

        var rows = await PostingsAsync(client, unit, date);
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, row => row.Closure == AutomaticPostingClosure.AbandonedInAccounting && row.Id == first.Id);
        Assert.Single(rows, row => row.Closure is null && row.JournalEntryId != first.JournalEntryId);
    }

    [Fact]
    public async Task Les_pieces_anterieures_a_la_date_de_depart_ne_sont_jamais_portees()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUF");

        await IssuedInvoiceAsync(client, unit, new DateOnly(2026, 2, 27), [new InvoiceLineRequest("Ancienne", 1m, 1_000m, 19m)]);
        await IssuedInvoiceAsync(client, unit, new DateOnly(2026, 3, 2), [new InvoiceLineRequest("Nouvelle", 1m, 2_000m, 19m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, new DateOnly(2026, 3, 1));

        var run = await RunAsync(client, unit);

        Assert.Equal(1, run.Generated);
        var posting = Assert.Single(await PostingsAsync(client, unit, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        Assert.Equal(new DateOnly(2026, 3, 2), posting.SourceDate);
    }

    [Fact]
    public async Task Le_bilan_et_le_compte_de_resultat_se_deduisent_des_ecritures_comptabilisees()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "AUG");
        var date = new DateOnly(2026, 8, 18);

        await IssuedInvoiceAsync(client, unit, date, [new InvoiceLineRequest("Hébergement", 1m, 10_000m, 9m)]);
        await SaveSchemeAsync(client, unit);
        await SaveSettingsAsync(client, unit, date, postImmediately: true);
        Assert.Equal(1, (await RunAsync(client, unit)).Posted);

        var sheet = await Read<BalanceSheetResponse>(await client.GetAsync("/api/v1/accounting/statements/balance-sheet?asOf=2026-12-31"));
        Assert.True(sheet.IsBalanced, string.Join(" ", sheet.Warnings));
        Assert.Equal(sheet.TotalAssets, sheet.TotalEquityAndLiabilities);
        Assert.True(sheet.Assets.Single(line => line.Code == "AR").Net >= 10_900m);

        var income = await Read<IncomeStatementResponse>(await client.GetAsync(
            "/api/v1/accounting/statements/income-statement?from=2026-01-01&to=2026-12-31"));
        Assert.True(income.Lines.Single(line => line.Code == "70").Net >= 10_000m);

        // Le resultat du compte de resultat EST celui inscrit au passif du bilan.
        Assert.Equal(income.NetResult, sheet.EquityAndLiabilities.Single(line => line.Code == "RE").Net);
    }

    // ------------------------------------------------------------------ Outils

    private async Task<string> SetupAsync(HttpClient client, string prefix)
    {
        var unit = await factory.CreateHotelUnitAsync(prefix + Guid.NewGuid().ToString("N")[..8], "Unité écritures");

        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/fiscal-years",
            new CreateFiscalYearRequest("FY26", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), RaqmiApiFactory.JsonOptions));

        // Une contre-passation se date du jour de l'annulation : l'exercice du jour reel doit
        // exister, quel que soit le jour ou la CI tourne.
        var year = DateTime.UtcNow.Year;
        if (year != 2026)
        {
            await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/fiscal-years",
                new CreateFiscalYearRequest($"FY{year % 100:00}", new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)),
                RaqmiApiFactory.JsonOptions));
        }

        await Tolerate(client.PostAsync("/api/v1/accounting/scf/seed", content: null));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/accounts",
            new CreateChartAccountRequest(Vat19Account, "TVA collectée 19 %", AccountKind.Liability), RaqmiApiFactory.JsonOptions));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/accounts",
            new CreateChartAccountRequest(Vat9Account, "TVA collectée 9 %", AccountKind.Liability), RaqmiApiFactory.JsonOptions));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/accounts",
            new CreateChartAccountRequest(StampDutyAccount, "Droit de timbre à reverser", AccountKind.Liability), RaqmiApiFactory.JsonOptions));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/journals",
            new CreateAccountingJournalRequest("VE", "Journal des ventes"), RaqmiApiFactory.JsonOptions));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/journals",
            new CreateAccountingJournalRequest("CA", "Journal de caisse"), RaqmiApiFactory.JsonOptions));
        await Tolerate(client.PostAsJsonAsync("/api/v1/accounting/journals",
            new CreateAccountingJournalRequest("BQ", "Journal de banque"), RaqmiApiFactory.JsonOptions));

        await Tolerate(client.PutAsJsonAsync("/api/v1/settings",
            new UpdateApplicationSettingsRequest(
                CompanyName: "Hôtel Raqmi",
                DefaultVatRate: 19m,
                AuditRetentionDays: 365,
                CompanyNif: "000000000000000",
                CompanyRc: "00/00-0000000B00",
                CompanyAi: "00000000000",
                CompanyNis: "000000000000000",
                CompanyAddress: "1 rue du Port",
                CompanyCity: "Alger"),
            RaqmiApiFactory.JsonOptions));

        return unit;
    }

    private static async Task<string> BankAccountAsync(HttpClient client)
    {
        var code = "BQ" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await Succeeds(client.PostAsJsonAsync(
            "/api/v1/treasury/bank-accounts",
            new CreateBankAccountRequest(code, "Compte écritures", "Banque", "0000" + code),
            RaqmiApiFactory.JsonOptions));
        return code;
    }

    private static Task SaveSchemeAsync(HttpClient client, string unit) =>
        Succeeds(client.PutAsJsonAsync("/api/v1/accounting/feed/schemes",
            new SaveSalesPostingSchemeRequest("VE", CustomerAccount, unit,
                RevenueAccountVat0: RevenueAccount, RevenueAccountVat9: RevenueAccount, RevenueAccountVat19: RevenueAccount,
                VatAccountVat9: Vat9Account, VatAccountVat19: Vat19Account),
            RaqmiApiFactory.JsonOptions));

    private static Task SaveSettingsAsync(HttpClient client, string unit, DateOnly startsOn, bool postImmediately = false) =>
        Succeeds(client.PutAsJsonAsync("/api/v1/accounting/automatic/settings",
            new SaveAutomaticPostingSettingsRequest(
                IsEnabled: true,
                StartsOn: startsOn,
                HotelUnitCode: unit,
                PostImmediately: postImmediately,
                CashJournalCode: "CA",
                BankJournalCode: "BQ",
                CashAccountCode: CashAccount,
                CardAccountCode: BankAccount,
                ChequeAccountCode: BankAccount,
                TransferAccountCode: BankAccount,
                StampDutyAccountCode: StampDutyAccount),
            RaqmiApiFactory.JsonOptions));

    private static async Task<AutomaticPostingRunResponse> RunAsync(HttpClient client, string unit) =>
        await Read<AutomaticPostingRunResponse>(await client.PostAsync($"/api/v1/accounting/automatic/run?hotelUnitCode={unit}", content: null));

    private static async Task<IReadOnlyList<PendingPostingResponse>> PendingAsync(HttpClient client, string unit) =>
        await Read<PendingPostingResponse[]>(await client.GetAsync($"/api/v1/accounting/automatic/pending?hotelUnitCode={unit}"));

    private static Task<IReadOnlyList<AutomaticPostingResponse>> PostingsAsync(HttpClient client, string unit, DateOnly date) =>
        PostingsAsync(client, unit, date, date);

    private static async Task<IReadOnlyList<AutomaticPostingResponse>> PostingsAsync(HttpClient client, string unit, DateOnly from, DateOnly to) =>
        await Read<AutomaticPostingResponse[]>(await client.GetAsync(
            $"/api/v1/accounting/automatic/postings?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&hotelUnitCode={unit}"));

    private static async Task<InvoiceResponse> IssuedInvoiceAsync(HttpClient client, string unit, DateOnly date, InvoiceLineRequest[] lines)
    {
        var code = "CLI" + Guid.NewGuid().ToString("N")[..8];

        await Succeeds(client.PostAsJsonAsync("/api/v1/billing/customers",
            new CreateCustomerRequest(code, "Client " + code, CustomerType.Company), RaqmiApiFactory.JsonOptions));

        var draft = await Read<InvoiceResponse>(await client.PostAsJsonAsync("/api/v1/billing/invoices",
            new CreateInvoiceRequest(code, unit, date, lines), RaqmiApiFactory.JsonOptions));

        return await Read<InvoiceResponse>(await client.PostAsync($"/api/v1/billing/invoices/{draft.Id}/issue", content: null));
    }

    private async Task<HttpClient> ClientAsync()
    {
        var name = "auto" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private static async Task Tolerate(Task<HttpResponseMessage> pending)
    {
        var response = await pending;

        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }

        Assert.Fail($"Préparation du décor refusée ({(int)response.StatusCode}) : {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(Task<HttpResponseMessage> pending)
    {
        var response = await pending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }
}
