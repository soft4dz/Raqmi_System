using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Regles de comptabilisation automatique et etats SCF, sans base : des pieces en entree, des
/// lignes en sortie. L'EQUILIBRE est verifie sur chaque type de piece.
/// </summary>
public sealed class AutomaticPostingRulesTests
{
    private static readonly SalesPostingScheme Scheme = new(
        null, "VE", "411000", "706000", "706000", "706000", "445709", "445719");

    private static AutomaticPostingSettings Settings(string? unallocated = "471000", string? stampDuty = "447000") => new(
        null,
        new AutomaticPostingSettingsValues(
            true, new DateOnly(2026, 1, 1), false, "CA", "BQ", "530000", "512000", "511000", "512000", unallocated,
            "AC", "401000", "607000", "445600", stampDuty));

    [Fact]
    public void Une_facture_equilibre_et_ventile_par_taux()
    {
        var draft = AutomaticPostingRules.Sales(Scheme, "Facture F1", 12_090m,
            [new VatBreakdown(9m, 10_000m, 900m), new VatBreakdown(19m, 1_000m, 190m)], isCreditNote: false);

        Assert.True(draft.CanBeWritten, string.Join(" ", draft.Blocking));
        Assert.Equal("VE", draft.JournalCode);
        Assert.Equal(12_090m, draft.TotalDebit);
        Assert.Equal(draft.TotalDebit, draft.TotalCredit);
        Assert.Contains(draft.Lines, line => line.AccountCode == "411000" && line.Debit == 12_090m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "445719" && line.Credit == 190m);
    }

    [Fact]
    public void Un_avoir_inverse_tous_les_sens()
    {
        var draft = AutomaticPostingRules.Sales(Scheme, "Avoir A1", 1_190m, [new VatBreakdown(19m, 1_000m, 190m)], isCreditNote: true);

        Assert.True(draft.CanBeWritten);
        Assert.Contains(draft.Lines, line => line.AccountCode == "411000" && line.Credit == 1_190m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "706000" && line.Debit == 1_000m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "445719" && line.Debit == 190m);
    }

    [Fact]
    public void Un_ecart_d_un_centime_suspend_la_piece()
    {
        var draft = AutomaticPostingRules.Sales(Scheme, "Facture F2", 1_190.01m, [new VatBreakdown(19m, 1_000m, 190m)], isCreditNote: false);

        Assert.False(draft.CanBeWritten);
        Assert.Contains(draft.Blocking, message => message.Contains("déséquilibrée", StringComparison.Ordinal));
    }

    [Fact]
    public void Sans_schema_la_piece_est_suspendue()
    {
        var draft = AutomaticPostingRules.Sales(null, "Facture F3", 100m, [new VatBreakdown(0m, 100m, 0m)], isCreditNote: false);

        Assert.False(draft.CanBeWritten);
        Assert.Empty(draft.Lines);
    }

    [Fact]
    public void Un_encaissement_par_cheque_va_en_banque_contre_le_client()
    {
        var draft = AutomaticPostingRules.Receipt(Settings(), PaymentMethod.Cheque, 5_000m, "Encaissement", "411000", "?");

        Assert.True(draft.CanBeWritten);
        Assert.Equal("BQ", draft.JournalCode);
        Assert.Contains(draft.Lines, line => line.AccountCode == "511000" && line.Debit == 5_000m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "411000" && line.Credit == 5_000m);
    }

    [Fact]
    public void Un_reglement_en_especes_separe_le_droit_de_timbre_du_client()
    {
        var draft = AutomaticPostingRules.Receipt(Settings(), PaymentMethod.Cash, 12_019m, "Encaissement", "411000", "?", stampDuty: 119m);

        Assert.True(draft.CanBeWritten, string.Join(" ", draft.Blocking));
        Assert.Equal("CA", draft.JournalCode);
        Assert.Contains(draft.Lines, line => line.AccountCode == "530000" && line.Debit == 12_019m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "411000" && line.Credit == 11_900m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "447000" && line.Credit == 119m);
    }

    [Fact]
    public void Un_droit_de_timbre_sans_compte_d_etat_suspend_l_encaissement()
    {
        var draft = AutomaticPostingRules.Receipt(Settings(stampDuty: null), PaymentMethod.Cash, 12_019m, "Encaissement", "411000", "?", stampDuty: 119m);

        Assert.False(draft.CanBeWritten);
        Assert.Contains(draft.Blocking, message => message.Contains("droit de timbre", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_avoir_rend_le_droit_de_timbre_deja_percu()
    {
        var draft = AutomaticPostingRules.Sales(Scheme, "Avoir A2", 1_190m, [new VatBreakdown(19m, 1_000m, 190m)], isCreditNote: true,
            stampDutyRefund: 12m, stampDutyAccountCode: "447000");

        Assert.True(draft.CanBeWritten, string.Join(" ", draft.Blocking));
        Assert.Contains(draft.Lines, line => line.AccountCode == "411000" && line.Credit == 1_202m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "447000" && line.Debit == 12m);
    }

    [Fact]
    public void Un_encaissement_sans_contrepartie_est_suspendu_et_le_dit()
    {
        var draft = AutomaticPostingRules.Receipt(Settings(unallocated: null), PaymentMethod.Cash, 300m, "Ticket", null,
            "compte d'attente des encaissements non renseigné");

        Assert.False(draft.CanBeWritten);
        Assert.Equal("CA", draft.JournalCode);
        Assert.Contains("compte d'attente des encaissements non renseigné", draft.Blocking);
    }

    [Fact]
    public void Une_facture_fournisseur_porte_la_charge_la_tva_deductible_et_le_fournisseur()
    {
        var draft = AutomaticPostingRules.Purchase(Settings(), "FF 123", 2_000m, 380m);

        Assert.True(draft.CanBeWritten);
        Assert.Equal("AC", draft.JournalCode);
        Assert.Contains(draft.Lines, line => line.AccountCode == "607000" && line.Debit == 2_000m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "445600" && line.Debit == 380m);
        Assert.Contains(draft.Lines, line => line.AccountCode == "401000" && line.Credit == 2_380m);
    }

    [Fact]
    public void Les_reglages_exigent_une_date_de_depart()
    {
        Assert.Throws<ArgumentException>(() => new AutomaticPostingSettings(null, new AutomaticPostingSettingsValues(true, default)));
    }

    [Fact]
    public void Un_lien_clos_par_contre_passation_nomme_son_ecriture()
    {
        var link = new AutomaticPosting(AutomaticPostingSource.CashReceipt, Guid.NewGuid(), "ENC-1", "HTL1",
            new DateOnly(2026, 5, 1), 100m, Guid.NewGuid(), DateTimeOffset.UtcNow, "tests");

        Assert.Throws<ArgumentException>(() => link.Close(AutomaticPostingClosure.Reversed, null, DateTimeOffset.UtcNow, "tests"));

        link.Close(AutomaticPostingClosure.Reversed, Guid.NewGuid(), DateTimeOffset.UtcNow, "tests");
        Assert.False(link.IsOpen);
        Assert.Throws<InvalidOperationException>(() => link.Close(AutomaticPostingClosure.DraftCancelled, null, DateTimeOffset.UtcNow, "tests"));
    }

    [Fact]
    public void Le_bilan_scf_est_equilibre_et_porte_le_resultat()
    {
        // Capital 100 000 apporte en banque ; une immobilisation de 60 000 amortie de 6 000 ;
        // ventes 30 000 HT + TVA 5 700 dont 20 000 encaissees ; achats 8 000 + TVA 1 520 dus ;
        // salaires 4 000 payes en banque.
        AccountBalance[] balances =
        [
            new("101000", 0m, 100_000m),
            new("512000", 100_000m + 20_000m, 60_000m + 4_000m),
            new("218000", 60_000m, 0m),
            new("281800", 0m, 6_000m),
            new("681000", 6_000m, 0m),
            new("411000", 35_700m, 20_000m),
            new("706000", 0m, 30_000m),
            new("445719", 0m, 5_700m),
            new("607000", 8_000m, 0m),
            new("445600", 1_520m, 0m),
            new("401000", 0m, 9_520m),
            new("631000", 4_000m, 0m)
        ];

        var sheet = ScfStatementBuilder.BalanceSheet(new DateOnly(2026, 12, 31), balances);

        Assert.True(sheet.IsBalanced, string.Join(" ", sheet.Warnings));
        Assert.Equal(54_000m, sheet.Assets.Single(line => line.Code == "AC").Net);
        Assert.Equal(6_000m, sheet.Assets.Single(line => line.Code == "AC").Depreciation);
        Assert.Equal(15_700m, sheet.Assets.Single(line => line.Code == "AR").Net);
        Assert.Equal(12_000m, sheet.EquityAndLiabilities.Single(line => line.Code == "RE").Net);
        Assert.Equal(9_520m, sheet.EquityAndLiabilities.Single(line => line.Code == "PF").Net);

        var income = ScfStatementBuilder.IncomeStatement(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), balances);

        Assert.Equal(12_000m, income.NetResult);
        Assert.Equal(30_000m, income.Lines.Single(line => line.Code == "I").Net);
        Assert.Equal(22_000m, income.Lines.Single(line => line.Code == "III").Net);
        Assert.Equal(18_000m, income.Lines.Single(line => line.Code == "IV").Net);
        Assert.Equal(12_000m, income.Lines.Single(line => line.Code == "V").Net);
        Assert.Empty(income.Warnings);
    }

    [Fact]
    public void Un_compte_de_gestion_hors_rubrique_est_nomme_mais_reste_au_resultat()
    {
        AccountBalance[] balances = [new("512000", 500m, 0m), new("791000", 0m, 500m)];

        var income = ScfStatementBuilder.IncomeStatement(null, new DateOnly(2026, 12, 31), balances);
        var sheet = ScfStatementBuilder.BalanceSheet(new DateOnly(2026, 12, 31), balances);

        Assert.Equal(500m, income.NetResult);
        Assert.Contains(income.Warnings, warning => warning.Contains("791000", StringComparison.Ordinal));
        Assert.True(sheet.IsBalanced);
    }
}
