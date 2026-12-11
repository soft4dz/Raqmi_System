using RaqmiSystem.Domain.Fiscalite;

namespace RaqmiSystem.Tests;

/// <summary>
/// Pure rules of the Fiscalite domain: monthly VAT balance and credit carry-forward, withholding
/// tax rounding, the two annual fiscal return generators and the SIFEC transmission states. These
/// figures end up on a G50 or a liasse, so each one is pinned to an amount computed by hand.
/// </summary>
public sealed class FiscaliteDomainTests
{
    [Fact]
    public void Declaration_balance_is_collected_minus_deductible_minus_prior_credit()
    {
        var declaration = VatDeclaration.Calculate(2026, 11, 100_000m, 19_000m, 7_000m, previousSolde: -2_500m);

        Assert.Equal(2_500m, declaration.CreditAnterieur);
        Assert.Equal(9_500m, declaration.Solde);
        Assert.Equal(DeclarationStatus.Calculee, declaration.Status);
    }

    [Fact]
    public void Only_a_negative_previous_balance_becomes_a_credit()
    {
        var afterPayment = VatDeclaration.Calculate(2026, 11, 0m, 1_000m, 0m, previousSolde: 4_000m);
        var firstEver = VatDeclaration.Calculate(2026, 11, 0m, 1_000m, 0m, previousSolde: null);

        Assert.Equal(0m, afterPayment.CreditAnterieur);
        Assert.Equal(1_000m, afterPayment.Solde);
        Assert.Equal(0m, firstEver.CreditAnterieur);
    }

    [Fact]
    public void A_deductible_surplus_leaves_a_negative_balance_to_carry_forward()
    {
        var declaration = VatDeclaration.Calculate(2026, 11, 10_000m, 1_900m, 5_000m, previousSolde: null);

        Assert.Equal(-3_100m, declaration.Solde);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Declaration_month_must_be_a_calendar_month(int month)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VatDeclaration.Calculate(2026, month, 0m, 0m, 0m, null));
    }

    [Fact]
    public void A_declared_period_can_no_longer_be_exported()
    {
        var declaration = VatDeclaration.Calculate(2026, 11, 0m, 0m, 0m, null);
        declaration.MarkDeclared("  G50-2026-11-001  ");

        Assert.Equal("G50-2026-11-001", declaration.DgiReference);
        Assert.Equal(DeclarationStatus.Declaree, declaration.Status);
        Assert.Throws<InvalidOperationException>(declaration.MarkExported);
        Assert.Throws<ArgumentException>(() => VatDeclaration.Calculate(2026, 12, 0m, 0m, 0m, null).MarkDeclared(" "));
    }

    [Theory]
    [InlineData(1_000, 15, 150.00)]
    [InlineData(33.33, 15, 5.00)]      // 4.9995 -> 5.00 : arrondi au centime APRES la division
    [InlineData(10.01, 15, 1.50)]      // 1.5015 -> 1.50
    [InlineData(0.10, 5, 0.01)]        // 0.005 -> 0.01, arrondi commercial
    public void Withholding_amount_is_rounded_to_the_centime(decimal baseHt, decimal rate, decimal expected)
    {
        var entry = new WithholdingTaxEntry("Fournisseur", baseHt, rate, new DateOnly(2026, 11, 30));

        Assert.Equal(expected, entry.MontantRetenu);
        Assert.Equal(expected, WithholdingTaxEntry.ComputeAmount(baseHt, rate));
        Assert.True(decimal.Round(entry.MontantRetenu, 2) == entry.MontantRetenu, "Le montant retenu porte plus de deux décimales.");
    }

    [Fact]
    public void Withholding_defaults_to_15_percent_and_rejects_impossible_rates()
    {
        var entry = new WithholdingTaxEntry("  Fournisseur  ", 2_000m, rate: null, new DateOnly(2026, 11, 30));

        Assert.Equal(WithholdingTaxEntry.DefaultRate, entry.Rate);
        Assert.Equal(300m, entry.MontantRetenu);
        Assert.Equal("Fournisseur", entry.SupplierName);

        Assert.Throws<ArgumentOutOfRangeException>(() => new WithholdingTaxEntry("F", 100m, 0m, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WithholdingTaxEntry("F", 100m, 101m, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WithholdingTaxEntry("F", -1m, 15m, default));
        Assert.Throws<ArgumentException>(() => new WithholdingTaxEntry(" ", 100m, 15m, default));
    }

    [Fact]
    public void Simple_return_has_three_lines_from_the_sales_register()
    {
        var fiscalReturn = FiscalReturn.GenerateSimple(2026, 1_234_567.89m, 234_567.90m);

        Assert.Equal(FiscalReturnKind.Simple, fiscalReturn.Kind);
        Assert.Collection(
            fiscalReturn.Lines,
            line => Assert.Equal(("G50-001", 1_234_567.89m), (line.Code, line.Amount)),
            line => Assert.Equal(("G50-010", 234_567.90m), (line.Code, line.Amount)),
            line => Assert.Equal(("G29-001", 185_185.18m), (line.Code, line.Amount)));
    }

    [Fact]
    public void Advanced_return_crosses_sales_and_purchases_and_estimates_ibs()
    {
        var fiscalReturn = FiscalReturn.GenerateAdvanced(
            2026, caHt: 1_000_000m, achatsHt: 600_000m, tvaCollectee: 190_000m, tvaDeductible: 114_000m, creditTvaAnterieurCumule: 6_000m);

        var lines = fiscalReturn.Lines.ToDictionary(line => line.Code, line => line.Amount);

        Assert.Equal(9, lines.Count);
        Assert.Equal(70_000m, lines["G50-013"]);   // 190 000 - 114 000 - 6 000
        Assert.Equal(400_000m, lines["G4-001"]);   // 1 000 000 - 600 000
        Assert.Equal(104_000m, lines["G29-001"]);  // 26 % de 400 000
        Assert.Equal(296_000m, lines["G29-002"]);
    }

    [Fact]
    public void A_loss_never_gives_a_negative_ibs_estimate()
    {
        var fiscalReturn = FiscalReturn.GenerateAdvanced(2026, 100_000m, 250_000m, 19_000m, 47_500m, 0m);

        var lines = fiscalReturn.Lines.ToDictionary(line => line.Code, line => line.Amount);

        Assert.Equal(-150_000m, lines["G4-001"]);
        Assert.Equal(0m, lines["G29-001"]);
        Assert.Equal(-150_000m, lines["G29-002"]);
    }

    [Fact]
    public void Register_entries_refuse_negative_amounts_and_blank_parties()
    {
        var invoiceId = Guid.NewGuid();
        var date = new DateOnly(2026, 11, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => new VatSalesRegisterEntry(invoiceId, "FAC-1", date, VatMovementType.Avoir, "Client", null, -100m, 19m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VatSalesRegisterEntry(invoiceId, "FAC-1", date, VatMovementType.Vente, "Client", null, 100m, -19m));
        Assert.Throws<ArgumentException>(() => new VatSalesRegisterEntry(invoiceId, " ", date, VatMovementType.Vente, "Client", null, 100m, 19m));
        Assert.Throws<ArgumentException>(() => new VatPurchaseRegisterEntry(null, "BC-1", date, " ", null, 100m, 19m, VatRegisterSource.Manuel));

        var sale = new VatSalesRegisterEntry(invoiceId, " FAC-1 ", date, VatMovementType.Vente, " Client ", null, 100m, 19m);

        Assert.Equal("FAC-1", sale.PieceNumber);
        Assert.Equal(119m, sale.Ttc);
    }

    [Fact]
    public void Sifec_transmission_moves_from_prepared_to_a_final_state()
    {
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var transmission = new SifecTransmission(Guid.NewGuid(), "HASH", "SIFEC|FAC-1", SifecMode.Sandbox);

        Assert.Equal(SifecTransmissionStatus.Prepare, transmission.Status);

        transmission.MarkSubmitted(now);
        Assert.Equal(SifecTransmissionStatus.Soumis, transmission.Status);

        transmission.MarkAccepted(" UID-1 ", now);
        Assert.Equal(SifecTransmissionStatus.Accepte, transmission.Status);
        Assert.Equal("UID-1", transmission.Uid);

        var rejected = new SifecTransmission(Guid.NewGuid(), "HASH", "SIFEC|FAC-2", SifecMode.Production);
        rejected.MarkRejected(" ", now);
        Assert.Equal("Rejete par la DGI.", rejected.ResponseMessage);

        Assert.Throws<ArgumentException>(() => new SifecTransmission(Guid.NewGuid(), " ", "QR", SifecMode.Sandbox));
        Assert.Throws<ArgumentException>(() => transmission.MarkAccepted(" ", now));
    }
}
