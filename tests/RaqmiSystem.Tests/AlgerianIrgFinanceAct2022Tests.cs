using RaqmiSystem.Domain.HumanResources;

namespace RaqmiSystem.Tests;

/// <summary>
/// IRG sur salaires selon l'article 104 du CIDTA (rédaction de la loi de finances 2022), contrôle
/// P1-4. Chaque cas est un bulletin mensuel ordinaire (base contractuelle, heures de référence,
/// sans prime ni absence) dont le calcul est détaillé à la main dans
/// docs/modules/paie-irg-controle.md : la note et ces tests doivent rester d'accord.
///
/// Rappel de la règle : R = brut - CNAS 9 %, arrondi à la dizaine inférieure ; IRG nul si
/// R ≤ 30 000 ; sinon barème mensuel 0 / 23 / 27 / 30 / 33 / 35 %, moins un abattement de 40 %
/// de l'impôt borné à [1 000 ; 1 500] ; si R &lt; 35 000, IRG = IRG × 137/51 - 27 925/8 ; pour un
/// travailleur handicapé ou un retraité, si R &lt; 42 500, IRG = IRG × 93/61 - 81 213/41.
/// </summary>
public sealed class AlgerianIrgFinanceAct2022Tests
{
    private static PayrollParameters Parameters =>
        PayrollParameterSet
            .CreateStatutoryDefault(PayrollMonth.Parse("2026-01"), "LF 2022")
            .ToParameters();

    [Theory]
    // brut, revenu imposable R, IRG barème, abattement, lissé ?, IRG retenu, net à payer
    // 30 000 : R = 27 300 ≤ 30 000, exonéré.
    [InlineData(30_000, 27_300, 0, 0, false, 0, 27_300)]
    // 33 000 : R = 30 030 ; barème 10 030 x 23 % = 2 306,90 ; 40 % = 922,76 relevé au plancher
    // 1 000 ; 1 306,90 x 137/51 - 3 490,625 = 20,07.
    [InlineData(33_000, 30_030, 2_306.90, 1_000, true, 20.07, 30_009.93)]
    // 35 000 : R = 31 850 ; barème 2 725,50 ; abattement 1 090,20 ; 1 635,30 x 137/51 - 3 490,625 = 902,24.
    [InlineData(35_000, 31_850, 2_725.50, 1_090.20, true, 902.24, 30_947.76)]
    // 40 000 : R = 36 400 ≥ 35 000, pas de lissage ; barème 3 772 ; 40 % = 1 508,80 plafonné à 1 500.
    [InlineData(40_000, 36_400, 3_772, 1_500, false, 2_272, 34_128)]
    // 100 000 : R = 91 000 ; 4 600 + 10 800 + 11 000 x 30 % = 18 700 ; abattement 1 500.
    [InlineData(100_000, 91_000, 18_700, 1_500, false, 17_200, 73_800)]
    // 400 000 : R = 364 000 ; 92 200 + 44 000 x 35 % = 107 600 ; abattement 1 500.
    [InlineData(400_000, 364_000, 107_600, 1_500, false, 106_100, 257_900)]
    public void A_monthly_payslip_follows_article_104(
        decimal gross,
        decimal expectedBase,
        decimal expectedScaleTax,
        decimal expectedAbatement,
        bool expectedSmoothed,
        decimal expectedIncomeTax,
        decimal expectedNet)
    {
        var result = AlgerianPayrollEngine.Compute(gross, 173.33m, 0m, 0m, 0, Parameters);

        Assert.Equal(expectedBase, result.IncomeTaxBase);
        Assert.Equal(expectedScaleTax, result.IncomeTaxBeforeAbatement);
        Assert.Equal(expectedAbatement, result.IncomeTaxAbatement);
        Assert.Equal(expectedSmoothed, result.IncomeTaxSmoothed);
        Assert.Equal(expectedIncomeTax, result.IncomeTax);
        Assert.Equal(expectedNet, result.NetPay);
    }

    [Fact]
    public void The_taxable_income_is_rounded_down_to_the_ten_dinars()
    {
        // 41 111 brut : CNAS 3 699,99 ; R = 37 411,01 ramené à 37 410 ;
        // barème 17 410 x 23 % = 4 004,30 ; abattement 1 500 ; IRG 2 504,30.
        var result = AlgerianPayrollEngine.Compute(41_111m, 173.33m, 0m, 0m, 0, Parameters);

        Assert.Equal(3_699.99m, result.EmployeeSocialContribution);
        Assert.Equal(37_410m, result.IncomeTaxBase);
        Assert.Equal(4_004.30m, result.IncomeTaxBeforeAbatement);
        Assert.Equal(2_504.30m, result.IncomeTax);
        Assert.Equal(34_906.71m, result.NetPay);
    }

    [Fact]
    public void The_rounding_step_is_a_parameter_and_zero_disables_it()
    {
        var unrounded = Parameters with
        {
            IncomeTaxRules = IncomeTaxRules.FinanceAct2022 with { BaseRoundingStep = 0m }
        };

        // R = 37 411,01 gardé tel quel : 17 411,01 x 23 % = 4 004,5323 → 4 004,53 ; IRG 2 504,53.
        var result = AlgerianPayrollEngine.Compute(41_111m, 173.33m, 0m, 0m, 0, unrounded);

        Assert.Equal(37_411.01m, result.IncomeTaxBase);
        Assert.Equal(2_504.53m, result.IncomeTax);
    }

    [Fact]
    public void A_disabled_worker_or_a_retiree_is_smoothed_up_to_42_500()
    {
        // 45 000 brut : CNAS 4 050 ; R = 40 950 ; barème 4 600 + 950 x 27 % = 4 856,50 ;
        // abattement plafonné 1 500 → 3 356,50.
        var standard = AlgerianPayrollEngine.Compute(45_000m, 173.33m, 0m, 0m, 0, Parameters);

        Assert.False(standard.IncomeTaxSmoothed);
        Assert.Equal(3_356.50m, standard.IncomeTax);
        Assert.Equal(37_593.50m, standard.NetPay);

        // Régime particulier : 3 356,50 x 93/61 - 81 213/41 = 5 117,2869 - 1 980,8049 = 3 136,48.
        var special = AlgerianPayrollEngine.Compute(
            45_000m,
            173.33m,
            0m,
            0m,
            0,
            Parameters,
            irgSpecialRegime: true);

        Assert.True(special.IncomeTaxSmoothed);
        Assert.Equal(3_136.48m, special.IncomeTax);
        Assert.Equal(37_813.52m, special.NetPay);
    }

    [Fact]
    public void The_special_regime_replaces_the_general_smoothing_below_35_000()
    {
        // 35 000 brut, R = 31 850, IRG après abattement 1 635,30 (voir la théorie ci-dessus).
        // Régime particulier : 1 635,30 x 93/61 - 81 213/41 = 2 493,1623 - 1 980,8049 = 512,36,
        // au lieu de 902,24 au régime général : les deux lissages ne se cumulent pas.
        var special = AlgerianPayrollEngine.Compute(
            35_000m,
            173.33m,
            0m,
            0m,
            0,
            Parameters,
            irgSpecialRegime: true);

        Assert.Equal(512.36m, special.IncomeTax);
    }

    [Fact]
    public void Above_42_500_the_special_regime_pays_the_general_irg()
    {
        // 50 000 brut : R = 45 500 ; barème 4 600 + 5 500 x 27 % = 6 085 ; IRG 4 585 dans les
        // deux régimes.
        var standard = AlgerianPayrollEngine.Compute(50_000m, 173.33m, 0m, 0m, 0, Parameters);
        var special = AlgerianPayrollEngine.Compute(50_000m, 173.33m, 0m, 0m, 0, Parameters, irgSpecialRegime: true);

        Assert.Equal(4_585m, standard.IncomeTax);
        Assert.Equal(standard.IncomeTax, special.IncomeTax);
    }

    [Fact]
    public void The_smoothing_joins_the_scale_at_its_upper_bound()
    {
        // Les formules de lissage sont construites pour rejoindre l'IRG du barème à la borne :
        // à R = 34 990 (dernier revenu lissé au pas de 10 DA) l'écart avec l'IRG non lissé doit
        // rester de l'ordre de quelques dinars, sans saut.
        var rules = IncomeTaxRules.FinanceAct2022;
        var brackets = PayrollParameterSet.FinanceAct2022MonthlyScale;

        var lastSmoothed = AlgerianPayrollEngine.ComputeIncomeTax(34_990m, brackets, rules);
        var firstUnsmoothed = AlgerianPayrollEngine.ComputeIncomeTax(35_000m, brackets, rules);

        Assert.True(lastSmoothed.Smoothed);
        Assert.False(firstUnsmoothed.Smoothed);
        Assert.InRange(firstUnsmoothed.Amount - lastSmoothed.Amount, 0m, 30m);

        var lastSpecial = AlgerianPayrollEngine.ComputeIncomeTax(42_490m, brackets, rules, irgSpecialRegime: true);
        var firstSpecialUnsmoothed = AlgerianPayrollEngine.ComputeIncomeTax(42_500m, brackets, rules, irgSpecialRegime: true);

        Assert.True(lastSpecial.Smoothed);
        Assert.False(firstSpecialUnsmoothed.Smoothed);
        Assert.InRange(firstSpecialUnsmoothed.Amount - lastSpecial.Amount, 0m, 30m);
    }

    [Fact]
    public void The_income_tax_never_decreases_when_the_taxable_income_rises()
    {
        // Propriété attendue d'un barème lissé : pas de « trou » où gagner plus fait payer moins
        // d'impôt, de l'exonération jusqu'au-delà des deux bornes de lissage.
        var rules = IncomeTaxRules.FinanceAct2022;
        var brackets = PayrollParameterSet.FinanceAct2022MonthlyScale;

        foreach (var special in new[] { false, true })
        {
            var previous = 0m;

            for (var income = 29_000m; income <= 50_000m; income += 10m)
            {
                var tax = AlgerianPayrollEngine.ComputeIncomeTax(income, brackets, rules, special).Amount;

                Assert.True(
                    tax >= previous,
                    $"IRG {tax} at {income} is below {previous} at {income - 10m} (special regime: {special}).");

                previous = tax;
            }
        }
    }

    [Fact]
    public void Inconsistent_rules_are_refused()
    {
        var set = PayrollParameterSet.CreateStatutoryDefault(PayrollMonth.Parse("2026-01"), "LF 2022");

        Assert.Throws<ArgumentException>(() => set.SetIncomeTaxRules(
            IncomeTaxRules.FinanceAct2022 with { TaxAbatementMaximum = 500m }));

        Assert.Throws<ArgumentException>(() => set.SetIncomeTaxRules(
            IncomeTaxRules.FinanceAct2022 with { SmoothingMultiplier = 0m }));

        Assert.Throws<ArgumentException>(() => set.SetIncomeTaxRules(
            IncomeTaxRules.FinanceAct2022 with { SmoothingUpperBound = 25_000m }));

        Assert.Throws<ArgumentOutOfRangeException>(() => set.SetIncomeTaxRules(
            IncomeTaxRules.FinanceAct2022 with { TaxAbatementRate = 1.4m }));

        // Les refus ont laissé les règles valides en place.
        Assert.Equal(IncomeTaxRules.FinanceAct2022, set.IncomeTaxRules);
    }
}
