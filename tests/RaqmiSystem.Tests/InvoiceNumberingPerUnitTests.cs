using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Organization;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Organization;

namespace RaqmiSystem.Tests;

/// <summary>
/// Numerotation des factures et des avoirs PAR ETABLISSEMENT et par annee (P1-2) :
/// <c>FAC-{prefixe}-{annee}-{sequence}</c>, une serie par etablissement, sans trou ni doublon, et
/// les numeros deja emis qui ne changent pas. Cablage reel de la facturation sur SQLite ":memory:".
/// </summary>
public sealed class InvoiceNumberingPerUnitTests
{
    private const string OtherUnit = "VTE2";

    private static int Year => SalesHarness.Today.Year;

    [Fact]
    public async Task Chaque_etablissement_tient_sa_propre_serie_de_factures()
    {
        await using var harness = await CreateHarnessWithSecondUnitAsync();

        var first = await IssueInvoiceAsync(harness, SalesHarness.UnitCode);
        var other = await IssueInvoiceAsync(harness, OtherUnit);
        var second = await IssueInvoiceAsync(harness, SalesHarness.UnitCode);

        Assert.Equal($"FAC-VTE1-{Year}-000001", first.Number);
        Assert.Equal($"FAC-VTE2-{Year}-000001", other.Number);
        Assert.Equal($"FAC-VTE1-{Year}-000002", second.Number);

        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking()
            .SingleAsync(invoice => invoice.Id == other.Id);
        Assert.Equal("VTE2", stored.NumberPrefix);
        Assert.Equal(Year, stored.IssuedYear);
        Assert.Equal(1, stored.IssuedSequence);
    }

    [Fact]
    public async Task Les_avoirs_suivent_la_serie_de_l_etablissement_de_la_facture()
    {
        await using var harness = await CreateHarnessWithSecondUnitAsync();

        var invoiceOther = await IssueInvoiceAsync(harness, OtherUnit);
        var invoiceOwn = await IssueInvoiceAsync(harness, SalesHarness.UnitCode);

        var noteOther = await harness.Billing.IssueCreditNoteAsync(
            invoiceOther.Id, new IssueCreditNoteRequest("Erreur de prix"), SalesHarness.Context, CancellationToken.None);
        var noteOwn = await harness.Billing.IssueCreditNoteAsync(
            invoiceOwn.Id, new IssueCreditNoteRequest("Erreur de prix"), SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(noteOther);
        SalesHarness.AssertSucceeded(noteOwn);
        Assert.Equal($"AV-VTE2-{Year}-000001", noteOther.Value!.Number);
        Assert.Equal($"AV-VTE1-{Year}-000001", noteOwn.Value!.Number);
    }

    [Fact]
    public async Task Le_prefixe_choisi_pour_l_etablissement_est_celui_de_ses_numeros()
    {
        await using var harness = await CreateHarnessWithSecondUnitAsync();
        var units = new HotelUnitService(harness.DbContext, harness.AuditWriter);

        var updated = await units.UpdateAsync(
            OtherUnit,
            new UpdateHotelUnitRequest("Boutique deux", HotelUnitType.Shop, DocumentPrefix: " hota "),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(updated);
        Assert.Equal("HOTA", updated.Value!.DocumentPrefix);
        Assert.Equal("HOTA", updated.Value.EffectiveDocumentPrefix);
        harness.DbContext.ChangeTracker.Clear();

        var invoice = await IssueInvoiceAsync(harness, OtherUnit);
        Assert.Equal($"FAC-HOTA-{Year}-000001", invoice.Number);
    }

    [Fact]
    public async Task Le_prefixe_est_fige_des_la_premiere_piece_numerotee()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var units = new HotelUnitService(harness.DbContext, harness.AuditWriter);

        // Avant toute piece, le prefixe se choisit librement.
        var beforeIssue = await units.UpdateAsync(
            SalesHarness.UnitCode,
            new UpdateHotelUnitRequest("Boutique Vente", HotelUnitType.Hotel, DocumentPrefix: "BTQ"),
            SalesHarness.Context,
            CancellationToken.None);
        SalesHarness.AssertSucceeded(beforeIssue);
        harness.DbContext.ChangeTracker.Clear();

        var invoice = await IssueInvoiceAsync(harness, SalesHarness.UnitCode);
        Assert.Equal($"FAC-BTQ-{Year}-000001", invoice.Number);
        harness.DbContext.ChangeTracker.Clear();

        var change = await units.UpdateAsync(
            SalesHarness.UnitCode,
            new UpdateHotelUnitRequest("Boutique Vente", HotelUnitType.Hotel, DocumentPrefix: "NEW"),
            SalesHarness.Context,
            CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Conflict, change.ErrorType);
        Assert.Contains("fige", change.Error);

        // Revenir au prefixe derive du code est un changement comme un autre : refuse aussi.
        var reset = await units.UpdateAsync(
            SalesHarness.UnitCode,
            new UpdateHotelUnitRequest("Boutique Vente", HotelUnitType.Hotel, DocumentPrefix: string.Empty),
            SalesHarness.Context,
            CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Conflict, reset.ErrorType);
        harness.DbContext.ChangeTracker.Clear();

        // Un renommage sans prefixe (nul = inchange), ou avec le meme prefixe, passe toujours.
        var rename = await units.UpdateAsync(
            SalesHarness.UnitCode,
            new UpdateHotelUnitRequest("Boutique renommee", HotelUnitType.Hotel, DocumentPrefix: "btq"),
            SalesHarness.Context,
            CancellationToken.None);
        SalesHarness.AssertSucceeded(rename);
        Assert.Equal("BTQ", rename.Value!.EffectiveDocumentPrefix);
    }

    [Fact]
    public async Task Deux_etablissements_ne_choisissent_pas_le_meme_prefixe()
    {
        await using var harness = await SalesHarness.CreateAsync();
        var units = new HotelUnitService(harness.DbContext, harness.AuditWriter);

        // VTE1 numerote sous son prefixe derive « VTE1 » : un autre etablissement ne peut pas le prendre.
        var created = await units.CreateAsync(
            new CreateHotelUnitRequest("BOUTIQUE2", "Boutique deux", HotelUnitType.Shop, DocumentPrefix: "VTE1"),
            SalesHarness.Context,
            CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Conflict, created.ErrorType);

        var invalid = await units.CreateAsync(
            new CreateHotelUnitRequest("BOUTIQUE3", "Boutique trois", HotelUnitType.Shop, DocumentPrefix: "BTQ-3"),
            SalesHarness.Context,
            CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Validation, invalid.ErrorType);
    }

    [Fact]
    public async Task Un_prefixe_derive_partage_refuse_l_emission_sans_rien_consommer()
    {
        await using var harness = await SalesHarness.CreateAsync();

        // « VTE-1 » et « VTE1 » derivent tous deux le prefixe VTE1 : leurs numeros se confondraient.
        harness.DbContext.Set<HotelUnit>().Add(new HotelUnit("VTE-1", "Annexe", HotelUnitType.Shop));
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        var draft = await CreateDraftAsync(harness, SalesHarness.UnitCode);
        var refused = await harness.Billing.IssueInvoiceAsync(draft.Id, null, SalesHarness.Context, CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Validation, refused.ErrorType);
        Assert.Contains("VTE1", refused.Error);
        harness.DbContext.ChangeTracker.Clear();

        var stored = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(invoice => invoice.Id == draft.Id);
        Assert.Equal(InvoiceStatus.Draft, stored.Status);
        Assert.Null(stored.Number);
    }

    [Fact]
    public async Task Les_pieces_deja_emises_gardent_leur_numero_et_n_entrent_pas_dans_la_serie()
    {
        await using var harness = await SalesHarness.CreateAsync();

        // Une facture et un avoir emis avant la numerotation par etablissement (ancien format).
        var legacy = BuildIssuableInvoice(SalesHarness.CustomerCode, SalesHarness.UnitCode);
        legacy.Issue(Year, 41, "ancien", DateTimeOffset.UtcNow);
        harness.DbContext.Set<Invoice>().Add(legacy);
        await harness.DbContext.SaveChangesAsync();

        var legacyNote = CreditNote.IssueAgainst(
            legacy, Array.Empty<CreditNoteLine>(), null, "Ancien avoir", SalesHarness.Today, Year, 17, "ancien", DateTimeOffset.UtcNow);
        harness.DbContext.Set<CreditNote>().Add(legacyNote);
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        var invoice = await IssueInvoiceAsync(harness, SalesHarness.UnitCode);
        var note = await harness.Billing.IssueCreditNoteAsync(
            invoice.Id, new IssueCreditNoteRequest("Erreur"), SalesHarness.Context, CancellationToken.None);

        // La serie de l'etablissement commence a 1 : les anciennes pieces n'y comptent pas.
        Assert.Equal($"FAC-VTE1-{Year}-000001", invoice.Number);
        SalesHarness.AssertSucceeded(note);
        Assert.Equal($"AV-VTE1-{Year}-000001", note.Value!.Number);

        harness.DbContext.ChangeTracker.Clear();
        var reloaded = await harness.DbContext.Set<Invoice>().AsNoTracking().SingleAsync(current => current.Id == legacy.Id);
        Assert.Equal($"FAC-{Year}-000041", reloaded.Number);
        Assert.Null(reloaded.NumberPrefix);

        var reloadedNote = await harness.DbContext.Set<CreditNote>().AsNoTracking().SingleAsync(current => current.Id == legacyNote.Id);
        Assert.Equal($"AV-{Year}-000017", reloadedNote.Number);
        Assert.Null(reloadedNote.NumberPrefix);
    }

    [Fact]
    public async Task La_base_refuse_un_doublon_dans_la_serie_d_un_etablissement_mais_pas_d_un_etablissement_a_l_autre()
    {
        await using var harness = await CreateHarnessWithSecondUnitAsync();

        var first = BuildIssuableInvoice(SalesHarness.CustomerCode, SalesHarness.UnitCode);
        first.Issue(2030, 5, "tests", DateTimeOffset.UtcNow, "VTE1");
        harness.DbContext.Set<Invoice>().Add(first);
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        // Meme sequence, meme annee, autre etablissement : permis.
        var otherUnit = BuildIssuableInvoice(SalesHarness.CustomerCode, OtherUnit);
        otherUnit.Issue(2030, 5, "tests", DateTimeOffset.UtcNow, "VTE2");
        harness.DbContext.Set<Invoice>().Add(otherUnit);
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        // Meme etablissement, meme annee, meme sequence sous un autre prefixe (numero distinct) :
        // c'est l'index de la serie, et non celui du numero, qui refuse.
        var duplicate = BuildIssuableInvoice(SalesHarness.CustomerCode, SalesHarness.UnitCode);
        duplicate.Issue(2030, 5, "tests", DateTimeOffset.UtcNow, "AUTRE");
        harness.DbContext.Set<Invoice>().Add(duplicate);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => harness.DbContext.SaveChangesAsync());
        Assert.Contains("hotel_unit_code", exception.InnerException?.Message);
        harness.DbContext.ChangeTracker.Clear();

        // L'ancienne serie garde sa propre unicite par annee.
        var legacy = BuildIssuableInvoice(SalesHarness.CustomerCode, SalesHarness.UnitCode);
        legacy.Issue(2030, 5, "tests", DateTimeOffset.UtcNow);
        harness.DbContext.Set<Invoice>().Add(legacy);
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        var legacyDuplicate = BuildIssuableInvoice(SalesHarness.CustomerCode, OtherUnit);
        legacyDuplicate.Issue(2030, 5, "tests", DateTimeOffset.UtcNow);
        harness.DbContext.Set<Invoice>().Add(legacyDuplicate);

        await Assert.ThrowsAsync<DbUpdateException>(() => harness.DbContext.SaveChangesAsync());
    }

    [Fact]
    public void Le_numero_porte_le_prefixe_et_tient_dans_la_colonne()
    {
        Assert.Equal("FAC-HOTA-2026-000001", Invoice.FormatNumber("HOTA", 2026, 1));
        Assert.Equal("AV-HOTA-2026-000001", CreditNote.FormatNumber("HOTA", 2026, 1));
        Assert.Equal("FAC-2026-000042", Invoice.FormatNumber(null, 2026, 42));
        Assert.Equal("AV-2026-000042", CreditNote.FormatNumber(null, 2026, 42));

        // Le plus long numero possible tient dans number (30) et dans les colonnes qui le recopient.
        Assert.True(Invoice.FormatNumber("ABCDEFGH", 2999, 999_999).Length <= 30);
    }

    [Fact]
    public void Le_prefixe_se_normalise_et_se_derive_du_code()
    {
        Assert.Equal("HOTA", HotelUnit.NormalizeDocumentPrefix(" hota "));
        Assert.Throws<ArgumentException>(() => HotelUnit.NormalizeDocumentPrefix("HOT-A"));
        Assert.Throws<ArgumentException>(() => HotelUnit.NormalizeDocumentPrefix("ABCDEFGHI"));
        Assert.Throws<ArgumentException>(() => HotelUnit.NormalizeDocumentPrefix("HÔTEL"));
        Assert.Throws<ArgumentException>(() => HotelUnit.NormalizeDocumentPrefix("  "));

        Assert.Equal("ELMANAR", HotelUnit.DeriveDocumentPrefix("EL-MANAR"));
        Assert.Equal("ELYASMIN", HotelUnit.DeriveDocumentPrefix("EL-YASMINE"));
        Assert.Equal("ETAB", HotelUnit.DeriveDocumentPrefix("---"));

        var unit = new HotelUnit("el-marsa", "El Marsa", HotelUnitType.Hotel);
        Assert.Null(unit.DocumentPrefix);
        Assert.Equal("ELMARSA", unit.EffectiveDocumentPrefix);

        unit.ChangeDocumentPrefix("mrs");
        Assert.Equal("MRS", unit.EffectiveDocumentPrefix);

        unit.ChangeDocumentPrefix("");
        Assert.Null(unit.DocumentPrefix);
        Assert.Equal("ELMARSA", unit.EffectiveDocumentPrefix);
    }

    [Fact]
    public void Une_renumerotation_apres_collision_reste_dans_la_serie_et_garde_le_prefixe()
    {
        var invoice = BuildIssuableInvoice("CLI", "VTE1");
        invoice.Issue(2026, 3, "tests", DateTimeOffset.UtcNow, "vte1");

        Assert.Equal("VTE1", invoice.NumberPrefix);
        Assert.Equal("FAC-VTE1-2026-000003", invoice.Number);

        invoice.ReassignIssueNumber(2026, 4);

        Assert.Equal("VTE1", invoice.NumberPrefix);
        Assert.Equal("FAC-VTE1-2026-000004", invoice.Number);

        Assert.Throws<ArgumentException>(() =>
            BuildIssuableInvoice("CLI", "VTE1").Issue(2026, 1, "tests", DateTimeOffset.UtcNow, "VTE-1"));
    }

    private static async Task<SalesHarness> CreateHarnessWithSecondUnitAsync()
    {
        var harness = await SalesHarness.CreateAsync();

        harness.DbContext.Set<HotelUnit>().Add(new HotelUnit(OtherUnit, "Boutique deux", HotelUnitType.Shop));
        await harness.DbContext.SaveChangesAsync();
        harness.DbContext.ChangeTracker.Clear();

        return harness;
    }

    private static async Task<InvoiceResponse> CreateDraftAsync(SalesHarness harness, string unitCode)
    {
        var draft = await harness.Billing.CreateInvoiceAsync(
            new CreateInvoiceRequest(
                SalesHarness.CustomerCode,
                unitCode,
                SalesHarness.Today,
                [new InvoiceLineRequest("Prestation", 1m, 1_000m, 19m)]),
            SalesHarness.Context,
            CancellationToken.None);

        SalesHarness.AssertSucceeded(draft);
        return draft.Value!;
    }

    private static async Task<InvoiceResponse> IssueInvoiceAsync(SalesHarness harness, string unitCode)
    {
        var draft = await CreateDraftAsync(harness, unitCode);
        var issued = await harness.Billing.IssueInvoiceAsync(draft.Id, null, SalesHarness.Context, CancellationToken.None);

        SalesHarness.AssertSucceeded(issued);
        return issued.Value!;
    }

    private static Invoice BuildIssuableInvoice(string customerCode, string unitCode)
    {
        var invoice = new Invoice(customerCode, unitCode, new DateOnly(2030, 3, 1));

        invoice.ReplaceLines([new InvoiceLine("Nuitee", 1m, 10_000m, 19m)]);
        invoice.CaptureCustomerSnapshot("Client", null, null, null, null, null);
        invoice.CaptureIssuerSnapshot("Hotel", "098765432112345", null, null, null, null);

        return invoice;
    }
}
