using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Fiscalite;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Fiscalite services against a real relational provider (SQLite ":memory:", the technique of
/// ReceivablesServiceTests): the declaration and the liasse are aggregation queries over the
/// registers, the registers carry real foreign keys to invoices, and the G50 export and the
/// SIFEC payload are text whose format must not depend on the server culture.
/// </summary>
public sealed class FiscaliteServiceTests
{
    private const string HotelUnitCode = "FISHTL";
    private const string CustomerCode = "CLI-FISC";

    private static readonly OperationContext Context = new(null, "tests", "127.0.0.1");

    [Fact]
    public async Task Declaration_aggregates_only_the_registers_of_its_month()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));

        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 1), 100_000m, 19_000m, VatMovementType.Vente);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 30), 50_000m, 4_500m, VatMovementType.Vente);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 12, 1), 999_999m, 99_999m, VatMovementType.Vente);
        await AddPurchaseAsync(registers, new DateOnly(2026, 11, 15), 40_000m, 7_600m);
        await AddPurchaseAsync(registers, new DateOnly(2026, 10, 31), 88_888m, 8_888m);

        var result = await declarations.CalculateAsync(2026, 11, Context, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(150_000m, result.Value!.BaseHtVentes);
        Assert.Equal(23_500m, result.Value.TvaCollectee);
        Assert.Equal(7_600m, result.Value.TvaDeductible);
        Assert.Equal(15_900m, result.Value.Solde);
    }

    [Fact]
    public async Task A_credit_note_reduces_the_turnover_and_the_vat_collected()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));
        var liasse = new FiscalReturnService(dbContext, new AuditLogWriter(dbContext));

        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 3), 100_000m, 19_000m, VatMovementType.Vente);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 20), 20_000m, 3_800m, VatMovementType.Avoir);

        var declaration = await declarations.CalculateAsync(2026, 11, Context, CancellationToken.None);

        Assert.True(declaration.Succeeded, declaration.Error);
        Assert.Equal(80_000m, declaration.Value!.BaseHtVentes);
        Assert.Equal(15_200m, declaration.Value.TvaCollectee);

        var simple = await liasse.GenerateSimpleAsync(2026, Context, CancellationToken.None);

        Assert.True(simple.Succeeded, simple.Error);
        Assert.Equal(80_000m, simple.Value!.Lines.Single(line => line.Code == "G50-001").Amount);
        Assert.Equal(15_200m, simple.Value.Lines.Single(line => line.Code == "G50-010").Amount);
    }

    [Fact]
    public async Task A_negative_balance_is_carried_into_the_next_declaration()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));

        await AddPurchaseAsync(registers, new DateOnly(2026, 10, 5), 50_000m, 9_500m);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 5), 100_000m, 19_000m, VatMovementType.Vente);

        var october = await declarations.CalculateAsync(2026, 10, Context, CancellationToken.None);
        var november = await declarations.CalculateAsync(2026, 11, Context, CancellationToken.None);

        Assert.Equal(-9_500m, october.Value!.Solde);
        Assert.Equal(9_500m, november.Value!.CreditAnterieur);
        Assert.Equal(9_500m, november.Value.Solde);
    }

    [Fact]
    public async Task Recalculating_an_undeclared_month_replaces_it_and_a_declared_month_is_frozen()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));

        await declarations.CalculateAsync(2026, 11, Context, CancellationToken.None);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 5), 10_000m, 1_900m, VatMovementType.Vente);

        var export = await declarations.ExportG50Async(2026, 11, Context, CancellationToken.None);

        Assert.True(export.Succeeded, export.Error);
        Assert.Single(await declarations.GetHistoryAsync(CancellationToken.None));
        Assert.Equal(1_900m, export.Value!.TeleDeclaration.Amount);

        var declared = await declarations.MarkDeclaredAsync(export.Value.TeleDeclaration.Id, " DGI-REF-77 ", Context, CancellationToken.None);

        Assert.True(declared.Succeeded, declared.Error);
        Assert.Equal(DeclarationStatus.Declaree, (await declarations.GetHistoryAsync(CancellationToken.None)).Single().Status);

        var again = await declarations.CalculateAsync(2026, 11, Context, CancellationToken.None);

        Assert.False(again.Succeeded);
        Assert.Equal(ApplicationErrorType.Conflict, again.ErrorType);
    }

    [Fact]
    public async Task G50_export_is_independent_of_the_server_culture()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));

        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 11, 5), 1_234.56m, 234.57m, VatMovementType.Vente);

        var previousCulture = CultureInfo.CurrentCulture;
        G50ExportResult export;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var result = await declarations.ExportG50Async(2026, 11, Context, CancellationToken.None);
            Assert.True(result.Succeeded, result.Error);
            export = result.Value!;
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        var lines = export.CsvContent.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal("BASE_HT_VENTES,TVA_COLLECTEE,TVA_DEDUCTIBLE,CREDIT_ANTERIEUR,SOLDE_A_PAYER", lines[0]);
        Assert.Equal("1234.56,234.57,0.00,0.00,234.57", lines[1]);
    }

    [Fact]
    public async Task Manual_purchase_entries_are_validated_and_listed_by_month()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));

        var refused = await registers.CreateManualPurchaseEntryAsync(
            new CreateVatPurchaseEntryRequest("FF-1", new DateOnly(2026, 11, 2), "Fournisseur", null, -1m, 0m),
            Context,
            CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Validation, refused.ErrorType);

        await AddPurchaseAsync(registers, new DateOnly(2026, 11, 2), 1_000m, 190m);
        await AddPurchaseAsync(registers, new DateOnly(2026, 12, 2), 2_000m, 380m);

        var november = await registers.GetPurchasesRegisterAsync(2026, 11, CancellationToken.None);

        var entry = Assert.Single(november);
        Assert.Equal(VatRegisterSource.Manuel, entry.Source);
        Assert.Equal(1_190m, entry.Ttc);
    }

    [Fact]
    public async Task Withholding_entries_are_stored_with_an_amount_rounded_to_the_centime()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var service = new WithholdingTaxService(dbContext, new AuditLogWriter(dbContext));

        var created = await service.RegisterAsync(
            new CreateWithholdingTaxEntryRequest("Prestataire", 33.33m, null, new DateOnly(2026, 11, 30)),
            Context,
            CancellationToken.None);

        Assert.True(created.Succeeded, created.Error);
        Assert.Equal(5.00m, created.Value!.MontantRetenu);

        var refused = await service.RegisterAsync(
            new CreateWithholdingTaxEntryRequest("Prestataire", 100m, 150m, new DateOnly(2026, 11, 30)),
            Context,
            CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Validation, refused.ErrorType);
        Assert.Equal(5.00m, Assert.Single(await service.ListAsync(CancellationToken.None)).MontantRetenu);
    }

    [Fact]
    public async Task Advanced_return_sums_the_year_and_the_credits_of_its_declarations()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var registers = new VatRegisterService(dbContext, new AuditLogWriter(dbContext));
        var declarations = new VatDeclarationService(dbContext, new AuditLogWriter(dbContext));
        var liasse = new FiscalReturnService(dbContext, new AuditLogWriter(dbContext));

        await AddPurchaseAsync(registers, new DateOnly(2026, 1, 10), 100_000m, 19_000m);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2026, 6, 10), 500_000m, 95_000m, VatMovementType.Vente);
        await RegisterSaleAsync(dbContext, registers, new DateOnly(2025, 12, 31), 777_777m, 77_777m, VatMovementType.Vente);
        await declarations.CalculateAsync(2026, 1, Context, CancellationToken.None);

        var first = await liasse.GenerateAdvancedAsync(2026, Context, CancellationToken.None);
        var second = await liasse.GenerateAdvancedAsync(2026, Context, CancellationToken.None);

        Assert.True(second.Succeeded, second.Error);

        var lines = second.Value!.Lines.ToDictionary(line => line.Code, line => line.Amount);

        Assert.Equal(500_000m, lines["G50-001"]);
        Assert.Equal(100_000m, lines["G50-002"]);
        Assert.Equal(19_000m, lines["G50-012"]);
        Assert.Equal(57_000m, lines["G50-013"]);   // 95 000 - 19 000 - 19 000
        Assert.Equal(400_000m, lines["G4-001"]);

        // Regenerer remplace la liasse de l'exercice au lieu d'en empiler une seconde.
        Assert.NotEqual(first.Value!.Id, second.Value.Id);
        Assert.Single(await liasse.GetAsync(2026, CancellationToken.None));
    }

    [Fact]
    public async Task Sandbox_accepts_production_fails_explicitly_and_the_qr_is_culture_independent()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var sifec = new SifecService(dbContext, new AuditLogWriter(dbContext));

        var invoice = await AddIssuedInvoiceAsync(dbContext, new DateOnly(2026, 11, 4), 1_234.5m, 1);

        var previousCulture = CultureInfo.CurrentCulture;
        ApplicationResult<SifecTransmissionResponse> sandbox;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            sandbox = await sifec.SubmitAsync(invoice.Id, Context, CancellationToken.None);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        Assert.True(sandbox.Succeeded, sandbox.Error);
        Assert.Equal(SifecTransmissionStatus.Accepte, sandbox.Value!.Status);
        Assert.StartsWith("SANDBOX-", sandbox.Value.Uid);

        var stored = await dbContext.Set<SifecTransmission>().AsNoTracking().SingleAsync(t => t.Id == sandbox.Value.Id);
        Assert.StartsWith($"SIFEC|{invoice.Number}|1234.50|", stored.QrPayload);

        var again = await sifec.PrepareAsync(invoice.Id, Context, CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Conflict, again.ErrorType);

        var saved = await sifec.SaveConfigAsync(
            new SaveSifecConfigRequest(SifecMode.Production, "https://dgi.example", "vault:sifec", null, true),
            Context,
            CancellationToken.None);
        Assert.True(saved.Succeeded, saved.Error);

        var other = await AddIssuedInvoiceAsync(dbContext, new DateOnly(2026, 11, 5), 500m, 2);
        var production = await sifec.SubmitAsync(other.Id, Context, CancellationToken.None);

        Assert.Equal(SifecTransmissionStatus.Erreur, production.Value!.Status);
        Assert.Equal(SifecService.ProductionNotImplementedMessage, production.Value.ResponseMessage);

        var connectionTest = await sifec.TestConnectionAsync(Context, CancellationToken.None);
        Assert.Equal(ApplicationErrorType.Validation, connectionTest.ErrorType);

        var hub = await sifec.GetHubSummaryAsync(CancellationToken.None);
        Assert.Equal((1, 1, SifecMode.Production), (hub.Acceptes, hub.Erreurs, hub.Mode));
    }

    [Fact]
    public async Task A_draft_invoice_cannot_be_prepared_for_sifec()
    {
        await using var connection = await OpenAsync();
        await using var dbContext = await CreateDbContextAsync(connection);
        var sifec = new SifecService(dbContext, new AuditLogWriter(dbContext));

        await SeedOrganizationAsync(dbContext);
        var draft = new Invoice(CustomerCode, HotelUnitCode, new DateOnly(2026, 11, 4));
        draft.ReplaceLines(new[] { new InvoiceLine("Hebergement", 1m, 100m, 0m) });
        dbContext.Add(draft);
        await dbContext.SaveChangesAsync();

        var result = await sifec.PrepareAsync(draft.Id, Context, CancellationToken.None);

        Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);
        Assert.Equal(ApplicationErrorType.NotFound, (await sifec.PrepareAsync(Guid.NewGuid(), Context, CancellationToken.None)).ErrorType);
    }

    private static async Task RegisterSaleAsync(
        RaqmiDbContext dbContext, VatRegisterService registers, DateOnly date, decimal baseHt, decimal vat, VatMovementType type)
    {
        var sequence = await dbContext.Set<Invoice>().CountAsync() + 1;
        var invoice = await AddIssuedInvoiceAsync(dbContext, date, baseHt, sequence);

        await registers.RegisterSaleAsync(
            new RegisterVatSaleRequest(invoice.Id, invoice.Number!, date, type, "Client Fiscal", null, baseHt, vat),
            Context,
            CancellationToken.None);
    }

    private static async Task AddPurchaseAsync(VatRegisterService registers, DateOnly date, decimal baseHt, decimal vat)
    {
        var result = await registers.CreateManualPurchaseEntryAsync(
            new CreateVatPurchaseEntryRequest($"FF-{Guid.NewGuid():N}"[..20], date, "Fournisseur", null, baseHt, vat),
            Context,
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
    }

    private static async Task<Invoice> AddIssuedInvoiceAsync(RaqmiDbContext dbContext, DateOnly date, decimal amount, int sequence)
    {
        if (!await dbContext.Set<HotelUnit>().AnyAsync())
        {
            await SeedOrganizationAsync(dbContext);
        }

        var invoice = new Invoice(CustomerCode, HotelUnitCode, date);
        invoice.ReplaceLines(new[] { new InvoiceLine("Hebergement", 1m, amount, 0m) });
        invoice.CaptureIssuerSnapshot(
            "Hotel Fiscal",
            "098765432112345",
            "16/00-1234567B99",
            "16012345678",
            "543211234509876",
            "Boulevard des Martyrs");
        invoice.Issue(date.Year, sequence, "tests", DateTimeOffset.UtcNow);

        dbContext.Add(invoice);
        await dbContext.SaveChangesAsync();

        return invoice;
    }

    private static async Task SeedOrganizationAsync(RaqmiDbContext dbContext)
    {
        dbContext.Add(new HotelUnit(HotelUnitCode, "Hotel Fiscal", HotelUnitType.Hotel));
        dbContext.Add(new Customer(CustomerCode, "Client Fiscal", CustomerType.Company));
        await dbContext.SaveChangesAsync();
    }

    private static async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<RaqmiDbContext> CreateDbContextAsync(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<RaqmiDbContext>()
            .UseSqlite(connection)
            .Options;

        var dbContext = new RaqmiDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();

        return dbContext;
    }
}
