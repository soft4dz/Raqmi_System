namespace RaqmiSystem.Domain.HumanResources;

/// <summary>
/// The Algerian payroll calculation, as a pure function of (facts, statutory parameters).
///
/// It is deliberately static and dependency-free: no database, no clock, no service. A payslip is
/// the one artefact of this ERP that an employee, a CNAS inspector or a labour inspector may
/// contest years later, so the calculation has to be reproducible from its inputs alone and
/// testable line by line without a host. Every rate, threshold and bracket arrives through
/// <see cref="PayrollParameters"/> - the engine encodes the SHAPE of Algerian payroll (gross,
/// then contributions, then progressive tax on the abated remainder), never the values of a
/// given year.
///
/// Order of operations, which is the part the law fixes:
/// <list type="number">
///   <item>gross = contractual base + overtime + bonuses - unpaid-absence deduction;</item>
///   <item>the employee social contribution is withheld on that gross;</item>
///   <item>the IRG base is the gross MINUS that contribution (minus the legacy base abatement,
///   0 by default), rounded down to the step of <see cref="IncomeTaxRules.BaseRoundingStep"/>;</item>
///   <item>the progressive scale applies to that base, then article 104 of the CIDTA: exemption,
///   abatement on the TAX (40% bounded), smoothing of low wages (<see cref="ComputeIncomeTax"/>);</item>
///   <item>net = gross - contribution - IRG.</item>
/// </list>
/// Employer charges are computed on the same gross and never touch the net.
/// </summary>
public static class AlgerianPayrollEngine
{
    /// <summary>
    /// Money is rounded half-away-from-zero to the centime, the convention payroll documents use.
    /// Rounding happens on each published line and the totals are then derived FROM the rounded
    /// lines, so the payslip adds up exactly as printed (see <see cref="PayslipComputation"/>).
    /// </summary>
    private const int MoneyScale = 2;

    private const int HoursScale = 2;

    public static PayslipComputation Compute(
        decimal contractualGrossSalary,
        decimal hoursWorked,
        decimal unpaidAbsenceDays,
        decimal bonusTotal,
        int dependentChildren,
        PayrollParameters parameters,
        bool irgSpecialRegime = false)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        RequireNotNegative(contractualGrossSalary, nameof(contractualGrossSalary));
        RequireNotNegative(hoursWorked, nameof(hoursWorked));
        RequireNotNegative(unpaidAbsenceDays, nameof(unpaidAbsenceDays));
        RequireNotNegative(bonusTotal, nameof(bonusTotal));

        if (dependentChildren < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dependentChildren),
                "Dependent children cannot be negative.");
        }

        RequireParameters(parameters);

        var baseGross = RoundMoney(contractualGrossSalary);
        var hours = RoundHours(hoursWorked);
        var absenceDays = RoundHours(unpaidAbsenceDays);
        var bonuses = RoundMoney(bonusTotal);

        // Overtime is only what exceeds the monthly reference; the hourly rate is derived from the
        // contractual base, not from the gross, so a bonus never inflates the overtime rate.
        var hourlyRate = baseGross / parameters.MonthlyReferenceHours;
        var overtimeHours = RoundHours(Math.Max(0m, hours - parameters.MonthlyReferenceHours));
        var overtimeAmount = RoundMoney(overtimeHours * hourlyRate * parameters.OvertimeMultiplier);

        // Unpaid leave is deducted on the reference calendar month, not on the actual number of
        // days in the month: the daily value of a salary must not depend on whether the employee
        // was absent in February or in March.
        var dailyRate = baseGross / parameters.ReferenceDaysPerMonth;
        var absenceDeduction = RoundMoney(absenceDays * dailyRate);

        // Floored at zero: deductions can exceed the base on a month almost entirely unpaid, and a
        // negative gross would propagate a negative contribution and a negative net.
        var taxableGross = Math.Max(0m, baseGross + overtimeAmount + bonuses - absenceDeduction);

        var employeeSocial = RoundMoney(taxableGross * parameters.EmployeeSocialRate);
        var employerSocial = RoundMoney(taxableGross * parameters.EmployerSocialRate);
        var workAccident = RoundMoney(taxableGross * parameters.WorkAccidentRate);
        var unemployment = RoundMoney(taxableGross * parameters.UnemploymentInsuranceRate);
        var training = RoundMoney(taxableGross * parameters.VocationalTrainingRate);
        var employerPayrollTaxes = workAccident + unemployment + training;

        // Legacy base abatement (0 in the statutory default since P1-4, kept so that a parameter set
        // that used it still recomputes to the centime).
        var baseAbatement = parameters.IncomeTaxAbatement
            + (parameters.IncomeTaxAbatementPerChild * dependentChildren);

        // The IRG base is computed from the ALREADY ROUNDED contribution, so the figure can be
        // recomputed by hand from the printed lines of the payslip.
        var incomeTaxBase = RoundDown(
            Math.Max(0m, taxableGross - employeeSocial - baseAbatement),
            parameters.IncomeTaxRules.BaseRoundingStep);
        var incomeTax = ComputeIncomeTax(
            incomeTaxBase,
            parameters.IncomeTaxBrackets,
            parameters.IncomeTaxRules,
            irgSpecialRegime);

        return new PayslipComputation
        {
            BaseGross = baseGross,
            HoursWorked = hours,
            OvertimeHours = overtimeHours,
            OvertimeAmount = overtimeAmount,
            UnpaidAbsenceDays = absenceDays,
            AbsenceDeduction = absenceDeduction,
            BonusTotal = bonuses,
            TaxableGross = taxableGross,
            EmployeeSocialContribution = employeeSocial,
            IncomeTaxBase = RoundMoney(incomeTaxBase),
            IncomeTaxBeforeAbatement = incomeTax.BeforeAbatement,
            IncomeTaxAbatement = incomeTax.Abatement,
            IncomeTaxSmoothed = incomeTax.Smoothed,
            IncomeTax = incomeTax.Amount,
            NetPay = taxableGross - employeeSocial - incomeTax.Amount,
            EmployerSocialContribution = employerSocial,
            EmployerWorkAccident = workAccident,
            EmployerUnemploymentInsurance = unemployment,
            EmployerVocationalTraining = training,
            EmployerPayrollTaxes = employerPayrollTaxes,
            EmployerCost = taxableGross + employerSocial + employerPayrollTaxes,
            BelowMinimumWage = baseGross < parameters.MinimumWage
        };
    }

    /// <summary>
    /// IRG du mois sur un revenu imposable R déjà arrondi : exonération, barème, abattement sur
    /// l'impôt borné, puis lissage (régime général ou régime particulier des travailleurs
    /// handicapés et des retraités). Chaque étape publiée est arrondie au centime, pour que le
    /// détail se refasse à la main ligne à ligne. Voir <see cref="IncomeTaxRules"/>.
    /// </summary>
    public static IncomeTaxResult ComputeIncomeTax(
        decimal taxableIncome,
        IReadOnlyList<IncomeTaxBracket> brackets,
        IncomeTaxRules rules,
        bool irgSpecialRegime = false)
    {
        ArgumentNullException.ThrowIfNull(brackets);
        ArgumentNullException.ThrowIfNull(rules);

        if (taxableIncome <= 0m || (rules.ExemptionThreshold > 0m && taxableIncome <= rules.ExemptionThreshold))
        {
            return IncomeTaxResult.Zero;
        }

        var beforeAbatement = RoundMoney(ComputeProgressiveTax(taxableIncome, brackets));

        // L'abattement porte sur l'IMPÔT, pas sur la base : 40 % de l'IRG du barème, ramené dans
        // [plancher ; plafond], et jamais plus que l'impôt lui-même.
        var abatement = RoundMoney(Math.Clamp(
            beforeAbatement * rules.TaxAbatementRate,
            rules.TaxAbatementMinimum,
            rules.TaxAbatementMaximum));
        abatement = Math.Min(abatement, beforeAbatement);

        var afterAbatement = beforeAbatement - abatement;

        var (upperBound, multiplier, deduction) = irgSpecialRegime && rules.SpecialSmoothingUpperBound > 0m
            ? (rules.SpecialSmoothingUpperBound, rules.SpecialSmoothingMultiplier, rules.SpecialSmoothingDeduction)
            : (rules.SmoothingUpperBound, rules.SmoothingMultiplier, rules.SmoothingDeduction);

        if (upperBound > 0m && taxableIncome < upperBound)
        {
            var smoothed = RoundMoney(Math.Max(0m, (afterAbatement * multiplier) - deduction));
            return new IncomeTaxResult(beforeAbatement, abatement, Smoothed: true, smoothed);
        }

        return new IncomeTaxResult(beforeAbatement, abatement, Smoothed: false, afterAbatement);
    }

    /// <summary>
    /// Walks the scale from the bottom bracket up, taxing the fraction of the base that falls
    /// inside each bracket at the marginal rate of that bracket. The cumulative fixed amounts of
    /// the published scale ("6 900 + 27% above 30 000") come out of this walk instead of being
    /// stored alongside the rates, where they could contradict them.
    /// </summary>
    public static decimal ComputeProgressiveTax(
        decimal taxableBase,
        IReadOnlyList<IncomeTaxBracket> brackets)
    {
        ArgumentNullException.ThrowIfNull(brackets);

        if (taxableBase <= 0m)
        {
            return 0m;
        }

        var tax = 0m;
        var lowerBound = 0m;

        foreach (var bracket in brackets)
        {
            var upperBound = bracket.UpperBound ?? decimal.MaxValue;
            var fraction = Math.Min(taxableBase, upperBound) - lowerBound;

            if (fraction <= 0m)
            {
                break;
            }

            tax += fraction * bracket.Rate;
            lowerBound = upperBound;

            if (taxableBase <= upperBound)
            {
                break;
            }
        }

        return tax;
    }

    private static void RequireParameters(PayrollParameters parameters)
    {
        if (parameters.MonthlyReferenceHours <= 0m)
        {
            throw new ArgumentException(
                "Monthly reference hours must be greater than zero.",
                nameof(parameters));
        }

        if (parameters.ReferenceDaysPerMonth <= 0)
        {
            throw new ArgumentException(
                "Reference days per month must be greater than zero.",
                nameof(parameters));
        }

        if (parameters.IncomeTaxBrackets.Count == 0)
        {
            throw new ArgumentException(
                "At least one income tax bracket is required.",
                nameof(parameters));
        }
    }

    private static void RequireNotNegative(decimal value, string argumentName)
    {
        if (value < 0m)
        {
            throw new ArgumentOutOfRangeException(argumentName, "Value cannot be negative.");
        }
    }

    private static decimal RoundMoney(decimal value)
    {
        return Math.Round(value, MoneyScale, MidpointRounding.AwayFromZero);
    }

    private static decimal RoundDown(decimal value, decimal step)
    {
        return step <= 0m ? value : Math.Floor(value / step) * step;
    }

    private static decimal RoundHours(decimal value)
    {
        return Math.Round(value, HoursScale, MidpointRounding.AwayFromZero);
    }
}
