namespace RaqmiSystem.Domain.HumanResources;

/// <summary>
/// The complete statutory parameter set used to compute one payslip: social-contribution rates,
/// employer payroll taxes, the IRG abatement and scale, the monthly hour reference and the SMIG
/// compliance threshold.
///
/// WHY THIS IS DATA AND NOT CONSTANTS: every value here is set by Algerian law and moves with the
/// finance act. Compiling them in would mean a code release each time a rate changes, and - worse -
/// would make it impossible to recompute an old period with the rates that actually applied to it.
/// The set is therefore persisted and versioned by effective period (see
/// <see cref="PayrollParameterSet"/>); the engine is a pure function of (facts, parameters).
///
/// The defaults shipped by <see cref="PayrollParameterSet.CreateStatutoryDefault"/> carry the
/// contribution rates of the legacy Hotel Metrics Pro engine and, for the IRG, article 104 of the
/// CIDTA as worded by the 2022 finance act (docs/modules/paie-irg-controle.md). They are a
/// STARTING POINT to be confirmed by a chartered accountant before the first real payroll run,
/// not an assertion that they are current.
/// </summary>
public sealed record PayrollParameters
{
    public required decimal MonthlyReferenceHours { get; init; }

    public required decimal OvertimeMultiplier { get; init; }

    public required int ReferenceDaysPerMonth { get; init; }

    /// <summary>Employee CNAS contribution rate, withheld from gross (0.09 = 9%).</summary>
    public required decimal EmployeeSocialRate { get; init; }

    /// <summary>Employer CNAS contribution rate, borne by the employer (0.26 = 26%).</summary>
    public required decimal EmployerSocialRate { get; init; }

    public required decimal WorkAccidentRate { get; init; }

    public required decimal UnemploymentInsuranceRate { get; init; }

    public required decimal VocationalTrainingRate { get; init; }

    /// <summary>
    /// Montant mensuel retranché du REVENU IMPOSABLE avant le barème - la règle de l'ancien moteur
    /// Hotel Metrics Pro, qui n'existe pas dans l'article 104 du CIDTA (l'abattement légal porte
    /// sur l'IMPÔT, voir <see cref="IncomeTaxRules"/>). Conservé pour recalculer à l'identique les
    /// périodes des jeux qui l'utilisaient ; 0 dans le jeu par défaut.
    /// </summary>
    public required decimal IncomeTaxAbatement { get; init; }

    /// <summary>
    /// Part par enfant à charge du montant ci-dessus, même statut : 0 dans le jeu par défaut,
    /// l'IRG sur salaires ne connaissant pas d'abattement pour enfant à charge.
    /// </summary>
    public required decimal IncomeTaxAbatementPerChild { get; init; }

    /// <summary>
    /// Abattement sur l'impôt, exonération, lissage et régime particulier de l'article 104.
    /// <see cref="IncomeTaxRules.None"/> (la valeur par défaut) les désactive tous.
    /// </summary>
    public IncomeTaxRules IncomeTaxRules { get; init; } = IncomeTaxRules.None;

    /// <summary>Statutory minimum monthly wage, used as a compliance alert threshold only.</summary>
    public required decimal MinimumWage { get; init; }

    /// <summary>
    /// The progressive IRG scale, ordered from the lowest bracket up. The last bracket carries a
    /// null upper bound (open-ended).
    /// </summary>
    public required IReadOnlyList<IncomeTaxBracket> IncomeTaxBrackets { get; init; }
}
