namespace RaqmiSystem.Domain.HumanResources;

/// <summary>
/// Les règles de l'IRG sur salaires qui s'ajoutent au barème progressif : abattement sur
/// l'impôt, exonération des bas salaires et lissage, régime particulier des travailleurs
/// handicapés et des retraités. Article 104 du CIDTA dans sa rédaction issue de la loi de
/// finances 2022 (loi n° 21-16 du 30 décembre 2021), reconduite depuis ; voir
/// docs/modules/paie-irg-controle.md.
///
/// POURQUOI CES VALEURS SONT DES DONNÉES. Comme le reste de <see cref="PayrollParameters"/>, ces
/// seuils et coefficients changent avec une loi de finances. Ils sont donc portés par le jeu de
/// paramètres versionné, et un jeu ancien qui les laisse à zéro (<see cref="None"/>) reproduit
/// exactement le calcul d'avant leur introduction.
///
/// Forme du calcul, que le code fixe et dont seules les valeurs varient :
/// <list type="number">
///   <item>R = revenu imposable (brut - retenue CNAS), arrondi au multiple inférieur de
///   <see cref="BaseRoundingStep"/> ;</item>
///   <item>si R ≤ <see cref="ExemptionThreshold"/>, IRG = 0 ;</item>
///   <item>sinon IRG barème = barème progressif appliqué à R, puis
///   abattement = <see cref="TaxAbatementRate"/> × IRG barème, borné entre
///   <see cref="TaxAbatementMinimum"/> et <see cref="TaxAbatementMaximum"/> ;</item>
///   <item>si R &lt; <see cref="SmoothingUpperBound"/> (ou
///   <see cref="SpecialSmoothingUpperBound"/> pour un salarié du régime particulier),
///   IRG = (IRG barème - abattement) × multiplicateur - déduction, sans descendre sous zéro.</item>
/// </list>
/// </summary>
public sealed record IncomeTaxRules
{
    /// <summary>
    /// Règles neutres : aucun abattement sur l'impôt, aucune exonération, aucun lissage, aucun
    /// arrondi. C'est la valeur des jeux enregistrés avant la migration 20261211000300_PayrollIrg.
    /// </summary>
    public static IncomeTaxRules None { get; } = new();

    /// <summary>
    /// Article 104 du CIDTA, rédaction de la loi de finances 2022 : abattement de 40 % de l'impôt
    /// borné à 1 000 / 1 500 DA par mois, exonération jusqu'à 30 000 DA, lissage jusqu'à
    /// 35 000 DA (× 137/51 - 27 925/8) et, pour les travailleurs handicapés et les retraités du
    /// régime général, jusqu'à 42 500 DA (× 93/61 - 81 213/41). L'arrondi de la base à la dizaine
    /// inférieure est la pratique des barèmes mensuels de retenue à la source ; il est à
    /// confirmer par l'expert-comptable, comme toute cette valeur par défaut.
    /// </summary>
    public static IncomeTaxRules FinanceAct2022 { get; } = new()
    {
        BaseRoundingStep = 10m,
        TaxAbatementRate = 0.40m,
        TaxAbatementMinimum = 1_000m,
        TaxAbatementMaximum = 1_500m,
        ExemptionThreshold = 30_000m,
        SmoothingUpperBound = 35_000m,
        SmoothingMultiplier = Coefficient(137m, 51m),
        SmoothingDeduction = Deduction(27_925m, 8m),
        SpecialSmoothingUpperBound = 42_500m,
        SpecialSmoothingMultiplier = Coefficient(93m, 61m),
        SpecialSmoothingDeduction = Deduction(81_213m, 41m)
    };

    /// <summary>Nombre de décimales conservées pour un multiplicateur de lissage (colonne numeric(18,12)).</summary>
    public const int MultiplierScale = 12;

    /// <summary>Nombre de décimales conservées pour une déduction de lissage (colonne numeric(18,6)).</summary>
    public const int DeductionScale = 6;

    /// <summary>
    /// Pas d'arrondi du revenu imposable, vers le bas (10 = dizaine de dinars inférieure).
    /// 0 : pas d'arrondi.
    /// </summary>
    public decimal BaseRoundingStep { get; init; }

    /// <summary>Taux de l'abattement appliqué à l'impôt issu du barème (0.40 = 40 %).</summary>
    public decimal TaxAbatementRate { get; init; }

    /// <summary>Plancher mensuel de l'abattement sur l'impôt.</summary>
    public decimal TaxAbatementMinimum { get; init; }

    /// <summary>Plafond mensuel de l'abattement sur l'impôt. 0 avec un taux nul : pas d'abattement.</summary>
    public decimal TaxAbatementMaximum { get; init; }

    /// <summary>Revenu imposable mensuel jusqu'auquel (inclus) l'IRG est nul. 0 : pas d'exonération.</summary>
    public decimal ExemptionThreshold { get; init; }

    /// <summary>Borne haute (exclue) du lissage du régime général. 0 : pas de lissage.</summary>
    public decimal SmoothingUpperBound { get; init; }

    public decimal SmoothingMultiplier { get; init; }

    public decimal SmoothingDeduction { get; init; }

    /// <summary>
    /// Borne haute (exclue) du lissage réservé aux travailleurs handicapés (moteurs, mentaux,
    /// non-voyants, sourds-muets) et aux retraités du régime général. 0 : pas de régime
    /// particulier, ces salariés suivent le régime général.
    /// </summary>
    public decimal SpecialSmoothingUpperBound { get; init; }

    public decimal SpecialSmoothingMultiplier { get; init; }

    public decimal SpecialSmoothingDeduction { get; init; }

    /// <summary>
    /// Refuse un jeu de règles incohérent. Une règle à moitié saisie (un plafond sous le
    /// plancher, un lissage sans multiplicateur) ne se voit pas : elle fausse l'IRG de chaque
    /// bulletin du mois.
    /// </summary>
    public void Validate()
    {
        RequireNotNegative(BaseRoundingStep, nameof(BaseRoundingStep));
        RequireNotNegative(TaxAbatementMinimum, nameof(TaxAbatementMinimum));
        RequireNotNegative(TaxAbatementMaximum, nameof(TaxAbatementMaximum));
        RequireNotNegative(ExemptionThreshold, nameof(ExemptionThreshold));
        RequireNotNegative(SmoothingUpperBound, nameof(SmoothingUpperBound));
        RequireNotNegative(SmoothingMultiplier, nameof(SmoothingMultiplier));
        RequireNotNegative(SmoothingDeduction, nameof(SmoothingDeduction));
        RequireNotNegative(SpecialSmoothingUpperBound, nameof(SpecialSmoothingUpperBound));
        RequireNotNegative(SpecialSmoothingMultiplier, nameof(SpecialSmoothingMultiplier));
        RequireNotNegative(SpecialSmoothingDeduction, nameof(SpecialSmoothingDeduction));

        if (TaxAbatementRate is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TaxAbatementRate),
                "The IRG abatement rate must be a fraction between 0 and 1.");
        }

        if (TaxAbatementMaximum < TaxAbatementMinimum)
        {
            throw new ArgumentException(
                "The IRG abatement ceiling cannot be lower than its floor.",
                nameof(TaxAbatementMaximum));
        }

        RequireSmoothing(SmoothingUpperBound, SmoothingMultiplier, nameof(SmoothingUpperBound));
        RequireSmoothing(SpecialSmoothingUpperBound, SpecialSmoothingMultiplier, nameof(SpecialSmoothingUpperBound));
    }

    private void RequireSmoothing(decimal upperBound, decimal multiplier, string argumentName)
    {
        if (upperBound <= 0m)
        {
            return;
        }

        if (upperBound <= ExemptionThreshold)
        {
            throw new ArgumentException(
                "An IRG smoothing band must end above the exemption threshold.",
                argumentName);
        }

        if (multiplier <= 0m)
        {
            throw new ArgumentException(
                "An IRG smoothing band needs a multiplier greater than zero.",
                argumentName);
        }
    }

    private static void RequireNotNegative(decimal value, string argumentName)
    {
        if (value < 0m)
        {
            throw new ArgumentOutOfRangeException(argumentName, "Value cannot be negative.");
        }
    }

    private static decimal Coefficient(decimal numerator, decimal denominator)
    {
        return Math.Round(numerator / denominator, MultiplierScale, MidpointRounding.AwayFromZero);
    }

    private static decimal Deduction(decimal numerator, decimal denominator)
    {
        return Math.Round(numerator / denominator, DeductionScale, MidpointRounding.AwayFromZero);
    }
}
