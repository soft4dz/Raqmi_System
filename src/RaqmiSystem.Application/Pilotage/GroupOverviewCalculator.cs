using System.Globalization;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Receivables;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord du PDG (module 24.2), calcule en memoire pure a partir des faits deja
/// rapatries : le service charge, ce calculateur combine, ses tests prouvent chaque regle sans
/// base de donnees - meme partage que <see cref="DirectionalDashboardCalculator"/>.
///
/// AUCUNE DEFINITION NOUVELLE. Chaque indicateur est celui du moteur KPI
/// (<see cref="LodgingKpiCalculator"/>, <see cref="FinanceKpiCalculator"/>,
/// <see cref="FoodBeverageKpiCalculator"/>, <see cref="WorkforceKpiCalculator"/>,
/// <see cref="GuestExperienceKpiCalculator"/>), appele sur les faits restreints au perimetre ET a
/// la fenetre (les calculateurs additionnent ce qu'on leur donne sans relire les dates). Le PDG,
/// le tableau directionnel et la bibliotheque KPI lisent donc les memes chiffres. Le CA valide et
/// sa qualite « partielle » sont ceux du tableau directionnel ; le DSO est calcule par epuisement.
///
/// INDICATEURS GROUPE. Decaissements, flux net, sorties engagees (ordres de paiement) et compte
/// de resultat (ecritures) ne portent pas d'unite : ils ne sont calcules que pour un compte
/// global sans filtre d'unite, et rendus « sans objet » (avec la raison) sinon - les afficher a
/// un compte restreint lui montrerait les chiffres de tout le groupe.
///
/// LES ECARTS sont relatifs (<c>KpiMath.Variation</c>), taux compris ; null quand la reference est
/// absente ou nulle.
/// </summary>
public sealed class GroupOverviewCalculator
{
    /// <summary>Alerte « unite en baisse » : CA valide inferieur de plus de 15 % a N-1 (memes jours).</summary>
    public const decimal RevenueDeclineThresholdPercent = -15m;

    /// <summary>Alerte « budget en retard » : realisation inferieure de plus de 10 points au temps ecoule.</summary>
    public const decimal BudgetLagThresholdPoints = 10m;

    /// <summary>Alerte des recettes soumises : plus de 48 heures sans validation (regle du PDG).</summary>
    public const int PendingValidationAgeHours = 48;

    /// <summary>Seuil du DSO quand la bibliotheque KPI n'en configure aucun.</summary>
    public const decimal DefaultDsoThresholdDays = 60m;

    public const string SubmittedRevenueCode = "REVENUE_SUBMITTED";

    private const string GroupOnlyReason =
        "Indicateur du groupe uniquement : ordres de paiement et écritures comptables ne portent pas "
        + "d'unité hôtelière. Il n'est calculé que pour un compte sans restriction d'unité et sans filtre.";

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private static readonly HashSet<string> GroupOnlyCodes = new(StringComparer.Ordinal)
    {
        KpiCodes.CashOut,
        KpiCodes.OperatingCashFlow,
        KpiCodes.CommittedOutflow7D,
        KpiCodes.CommittedOutflow30D,
        KpiCodes.CommittedOutflow90D,
        KpiCodes.GrossOperatingProfit,
        KpiCodes.Ebitda,
        KpiCodes.GrossMarginRate,
        KpiCodes.OperatingMarginRate,
        KpiCodes.GopPar
    };

    // Projections depuis aujourd'hui : un N-1 n'aurait pas de sens.
    private static readonly HashSet<string> ProjectionCodes = new(StringComparer.Ordinal)
    {
        KpiCodes.CommittedOutflow7D,
        KpiCodes.CommittedOutflow30D,
        KpiCodes.CommittedOutflow90D
    };

    private readonly LodgingKpiCalculator lodging = new();
    private readonly FinanceKpiCalculator finance = new();
    private readonly FoodBeverageKpiCalculator foodBeverage = new();
    private readonly WorkforceKpiCalculator workforce = new();
    private readonly GuestExperienceKpiCalculator guestExperience = new();

    public GroupOverviewResponse Calculate(
        DateOnly from,
        DateOnly to,
        DateOnly today,
        DateTimeOffset nowUtc,
        string? hotelUnitCode,
        GroupOverviewFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (to < from)
        {
            throw new ArgumentException("La fin de période ne peut pas précéder son début.", nameof(to));
        }

        var analysis = GroupOverviewWindows.Analysis(from, to, today);
        var previousYear = GroupOverviewWindows.PreviousYear(analysis);
        var budgetBase = GroupOverviewWindows.BudgetBase(analysis);

        var units = facts.Units.ToArray();
        var codes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeCodes = units.Where(unit => unit.IsActive).Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scopeLabel = facts.IsGroupWide ? null : hotelUnitCode ?? "PERIMETRE";

        var now = Measure(ScopeTo(facts.Current, codes, analysis, facts.IsGroupWide), scopeLabel, analysis, today);
        var lastYear = Measure(ScopeTo(facts.PreviousYear, codes, previousYear, facts.IsGroupWide), scopeLabel, previousYear, today);

        var revenueNow = DirectionalDashboardCalculator.ValidatedRevenue(facts.Current, codes, activeCodes, analysis);
        var revenueLastYear = DirectionalDashboardCalculator.ValidatedRevenue(facts.PreviousYear, codes, activeCodes, previousYear);

        var submitted = facts.SubmittedRevenues
            .Where(revenue => codes.Contains(revenue.HotelUnitCode)
                && revenue.Status == DailyRevenueStatus.Submitted
                && revenue.BusinessDate >= from
                && revenue.BusinessDate <= to)
            .ToArray();

        var elapsed = new GroupBudgetElapsed(
            analysis.DayCount,
            budgetBase.DayCount,
            KpiMath.Round(analysis.DayCount * 100m / budgetBase.DayCount));

        var sections = BuildSections(now, lastYear, revenueNow, revenueLastYear, submitted, facts.IsGroupWide);
        var rows = BuildUnitRows(units, facts, analysis, previousYear, from, to, today, revenueNow.Value);
        var categories = BuildCategories(now);
        var charts = new GroupOverviewCharts(to.Year, BuildMonths(to.Year, today, codes, facts), categories);
        var alerts = BuildAlerts(from, to, nowUtc, analysis, units, codes, facts, now, revenueNow, revenueLastYear, rows, elapsed);

        return new GroupOverviewResponse(
            from,
            to,
            analysis.To,
            to >= today,
            previousYear.From,
            previousYear.To,
            hotelUnitCode,
            facts.IsGroupWide,
            units.Length,
            sections,
            rows,
            alerts,
            charts,
            elapsed,
            PilotageBudgetToDate.Build(revenueNow, PilotageBudgetToDate.TargetFor(facts.Current.BudgetTargets, codes, analysis)));
    }

    // ------------------------------------------------------------------ Sections

    private static IReadOnlyCollection<GroupSection> BuildSections(
        IReadOnlyDictionary<string, KpiMeasure> now,
        IReadOnlyDictionary<string, KpiMeasure> lastYear,
        KpiMeasure revenueNow,
        KpiMeasure revenueLastYear,
        IReadOnlyCollection<GroupRevenueFact> submitted,
        bool isGroupWide)
    {
        KpiMeasure Now(string code) => Read(now, code, isGroupWide);
        KpiMeasure Before(string code) => Read(lastYear, code, isGroupWide);

        GroupIndicator Simple(string code, string label, GroupFigureSource source) =>
            Indicator(code, label, source, Now(code), ProjectionCodes.Contains(code) ? null : Before(code));

        // --- Activite et CA : total valide (qualite « partielle » du directionnel), budget, ventilation.
        var achievement = Now(KpiCodes.RevenueBudgetAchievement);
        var variance = Now(KpiCodes.RevenueBudgetVariance);
        var total = Now(KpiCodes.RevenueTotal);
        decimal? target = variance.Value is { } gap && total.Value is { } sum ? KpiMath.Round(sum - gap) : null;

        var revenue = Indicator(KpiCodes.RevenueTotal, "CA validé", GroupFigureSource.Operations, revenueNow, revenueLastYear) with
        {
            BudgetTarget = target,
            BudgetAchievementPercent = target is null ? null : achievement.Value,
            Notes = target is null
                ? [.. revenueNow.MissingData, .. achievement.MissingData]
                : revenueNow.MissingData
        };

        GroupIndicator Category(string code, string label)
        {
            var indicator = Simple(code, label, GroupFigureSource.Operations);
            return revenueNow.Value is null
                ? indicator with { Value = null, Quality = KpiQuality.MissingData, Notes = revenueNow.MissingData, PreviousYearVariancePercent = null }
                : indicator with { SharePercent = KpiMath.Percent(indicator.Value ?? 0m, revenueNow.Value.Value) };
        }

        var activity = new GroupSection(GroupSectionCodes.Activity, "Activité et chiffre d'affaires",
        [
            revenue,
            Category(KpiCodes.RevenueAccommodation, "Hébergement"),
            Category(KpiCodes.RevenueFood, "Restauration"),
            Category(KpiCodes.RevenueBeverage, "Bar et boissons"),
            Category(KpiCodes.RevenueOther, "Autres recettes"),
            new GroupIndicator(
                SubmittedRevenueCode,
                "Provisoire (soumis, à valider)",
                KpiUnit.Currency,
                KpiPolarity.Neutral,
                GroupFigureSource.Operations,
                KpiMath.Round(submitted.Sum(item => item.Amount)),
                KpiQuality.Valid,
                [string.Format(French, "{0} recette(s) soumise(s) sur la période, pas encore comptées dans le CA validé.", submitted.Count)],
                null,
                null)
        ]);

        var lodgingSection = new GroupSection(GroupSectionCodes.Lodging, "Hébergement",
        [
            Simple(KpiCodes.OccupancyRate, "Occupation", GroupFigureSource.Operations),
            Simple(KpiCodes.Adr, "ADR (prix moyen)", GroupFigureSource.Operations),
            Simple(KpiCodes.RevPar, "RevPAR", GroupFigureSource.Operations),
            Simple(KpiCodes.TRevPar, "TRevPAR", GroupFigureSource.Operations),
            Simple(KpiCodes.RoomsSold, "Nuitées vendues", GroupFigureSource.Operations),
            Simple(KpiCodes.Alos, "Durée moyenne de séjour (ALOS)", GroupFigureSource.Operations),
            Simple(KpiCodes.CancellationRate, "Taux d'annulation", GroupFigureSource.Operations),
            Simple(KpiCodes.NoShowRate, "Taux de no-show", GroupFigureSource.Operations)
        ]);

        var cash = new GroupSection(GroupSectionCodes.Cash, "Trésorerie et créances",
        [
            Simple(KpiCodes.CashIn, "Encaissements", GroupFigureSource.Treasury),
            Simple(KpiCodes.CollectionRate, "Taux d'encaissement", GroupFigureSource.Treasury) with
            {
                Notes = CollectionRateRules.ToRatio(Now(KpiCodes.CollectionRate), revenueNow).Notes
            },
            Simple(KpiCodes.CashOut, "Décaissements", GroupFigureSource.Treasury),
            Simple(KpiCodes.OperatingCashFlow, "Flux net de trésorerie", GroupFigureSource.Treasury),
            Simple(KpiCodes.CommittedOutflow7D, "Sorties engagées à 7 jours", GroupFigureSource.Treasury),
            Simple(KpiCodes.CommittedOutflow30D, "Sorties engagées à 30 jours", GroupFigureSource.Treasury),
            Simple(KpiCodes.CommittedOutflow90D, "Sorties engagées à 90 jours", GroupFigureSource.Treasury),
            Simple(KpiCodes.ReceivablesTotal, "Encours clients", GroupFigureSource.Receivables),
            Simple(KpiCodes.ReceivablesOver90, "Créances de plus de 90 jours", GroupFigureSource.Receivables),
            Simple(KpiCodes.Dso, "DSO (délai de règlement)", GroupFigureSource.Receivables)
        ]);

        var profitability = new GroupSection(GroupSectionCodes.Profitability, "Rentabilité",
        [
            Simple(KpiCodes.GrossOperatingProfit, "GOP (résultat brut d'exploitation)", GroupFigureSource.Accounting),
            Simple(KpiCodes.Ebitda, "EBE", GroupFigureSource.Accounting),
            Simple(KpiCodes.GrossMarginRate, "Marge brute", GroupFigureSource.Accounting),
            Simple(KpiCodes.OperatingMarginRate, "Marge GOP / CA", GroupFigureSource.Accounting),
            Simple(KpiCodes.GopPar, "GOPPAR", GroupFigureSource.Accounting)
        ]);

        var workforceSection = new GroupSection(GroupSectionCodes.Workforce, "Ressources humaines",
        [
            Simple(KpiCodes.HeadcountAverage, "Effectif moyen", GroupFigureSource.HumanResources),
            Simple(KpiCodes.PayrollCost, "Masse salariale (coût employeur)", GroupFigureSource.HumanResources),
            Simple(KpiCodes.PayrollToRevenueRate, "Masse salariale / CA", GroupFigureSource.HumanResources),
            Simple(KpiCodes.AbsenteeismRate, "Absentéisme", GroupFigureSource.HumanResources),
            Simple(KpiCodes.TurnoverRate, "Turnover", GroupFigureSource.HumanResources),
            Simple(KpiCodes.RevenuePerEmployee, "CA par collaborateur", GroupFigureSource.HumanResources)
        ]);

        var guests = new GroupSection(GroupSectionCodes.GuestsAndFood, "Clients et restauration",
        [
            Simple(KpiCodes.GuestSatisfactionScore, "Satisfaction client", GroupFigureSource.Crm),
            Simple(KpiCodes.Nps, "NPS", GroupFigureSource.Crm),
            Simple(KpiCodes.RepeatGuestRate, "Clients fidèles (retour)", GroupFigureSource.Operations),
            Simple(KpiCodes.FoodCostRate, "Food cost", GroupFigureSource.Inventory),
            Simple(KpiCodes.BeverageCostRate, "Beverage cost", GroupFigureSource.Inventory),
            Simple(KpiCodes.TotalCostOfSalesRate, "Coût matière restauration", GroupFigureSource.Inventory)
        ]);

        return [activity, lodgingSection, cash, profitability, workforceSection, guests];
    }

    private static GroupIndicator Indicator(
        string code,
        string label,
        GroupFigureSource source,
        KpiMeasure current,
        KpiMeasure? previousYear)
    {
        var definition = KpiCatalog.Find(code);

        return new GroupIndicator(
            code,
            label,
            definition?.Unit ?? KpiUnit.Currency,
            definition?.Polarity ?? KpiPolarity.Neutral,
            source,
            current.Value,
            current.Quality,
            current.MissingData,
            previousYear?.Value,
            previousYear is null ? null : KpiMath.Variation(previousYear.Value, current.Value));
    }

    /// <summary>
    /// La mesure d'un code ; un indicateur groupe sur un perimetre restreint, ou un code que le
    /// moteur n'a pas rendu, devient « sans objet » avec sa raison - jamais une case muette.
    /// </summary>
    private static KpiMeasure Read(IReadOnlyDictionary<string, KpiMeasure> measures, string code, bool isGroupWide)
    {
        if (!isGroupWide && GroupOnlyCodes.Contains(code))
        {
            return KpiMeasure.NotApplicable(code, null, GroupOnlyReason);
        }

        return measures.TryGetValue(code, out var measure)
            ? measure
            : KpiMeasure.NotApplicable(code, null, "Indicateur non calculé sur ce périmètre.");
    }

    private static IReadOnlyCollection<GroupCategoryShare> BuildCategories(IReadOnlyDictionary<string, KpiMeasure> now)
    {
        var parts = new (string Code, string Label)[]
        {
            (KpiCodes.RevenueAccommodation, "Hébergement"),
            (KpiCodes.RevenueFood, "Restauration"),
            (KpiCodes.RevenueBeverage, "Bar et boissons"),
            (KpiCodes.RevenueOther, "Autres recettes")
        };

        var amounts = parts
            .Select(part => (part.Code, part.Label, Amount: now.TryGetValue(part.Code, out var measure) ? measure.Value ?? 0m : 0m))
            .ToArray();

        var total = amounts.Sum(part => part.Amount);

        return amounts
            .Select(part => new GroupCategoryShare(part.Code, part.Label, part.Amount, KpiMath.Percent(part.Amount, total)))
            .ToArray();
    }

    // ------------------------------------------------------------------ Unites

    private IReadOnlyCollection<GroupOverviewUnitRow> BuildUnitRows(
        IReadOnlyCollection<DirectionalUnitInfo> units,
        GroupOverviewFacts facts,
        DirectionalWindow analysis,
        DirectionalWindow previousYear,
        DateOnly from,
        DateOnly to,
        DateOnly today,
        decimal? groupRevenue)
    {
        var closedByUnit = facts.ClosedDays
            .Where(closing => closing.Status == ClosingStatus.Closed)
            .GroupBy(closing => closing.HotelUnitCode.ToUpperInvariant())
            .ToDictionary(group => group.Key, group => group.Select(closing => closing.BusinessDate).ToHashSet());

        return units
            .Select(unit =>
            {
                var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unit.Code };
                var measures = MeasureOperating(ScopeTo(facts.Current, codes, analysis, false), unit.Code, analysis, today);

                var revenue = SumValidated(facts.Current, codes, analysis);
                var revenueLastYear = SumValidated(facts.PreviousYear, codes, previousYear);

                var total = measures[KpiCodes.RevenueTotal];
                var variance = measures[KpiCodes.RevenueBudgetVariance];
                decimal? target = variance.Value is { } gap && total.Value is { } sum ? KpiMath.Round(sum - gap) : null;

                var occupancy = measures[KpiCodes.OccupancyRate];
                var adr = measures[KpiCodes.Adr];
                var revPar = measures[KpiCodes.RevPar];
                var tRevPar = measures[KpiCodes.TRevPar];

                return new GroupOverviewUnitRow(
                    unit.Code,
                    unit.Name,
                    unit.IsActive,
                    revenue,
                    revenue is { } value && groupRevenue is { } group ? KpiMath.Percent(value, group) : null,
                    revenueLastYear,
                    KpiMath.Variation(revenueLastYear, revenue),
                    occupancy.Value,
                    adr.Value,
                    revPar.Value,
                    tRevPar.Value,
                    target,
                    target is null ? null : measures[KpiCodes.RevenueBudgetAchievement].Value,
                    measures[KpiCodes.CashIn].Value,
                    unit.IsActive
                        ? GroupDashboardCalculator.CountUnclosedDays(from, to, today, closedByUnit.GetValueOrDefault(unit.Code.ToUpperInvariant()))
                        : 0,
                    new[] { occupancy, adr, revPar, tRevPar }
                        .SelectMany(measure => measure.MissingData)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray(),
                    measures[KpiCodes.CollectionRate].Value);
            })
            .OrderByDescending(row => row.ValidatedRevenue ?? decimal.MinValue)
            .ThenBy(row => row.HotelUnitCode, StringComparer.Ordinal)
            .ToArray();
    }

    // ------------------------------------------------------------------ Graphes

    private IReadOnlyCollection<GroupMonthPoint> BuildMonths(
        int year,
        DateOnly today,
        IReadOnlySet<string> codes,
        GroupOverviewFacts facts)
    {
        var cut = today.AddDays(-1);
        var points = new List<GroupMonthPoint>(12);

        for (var month = 1; month <= 12; month++)
        {
            var first = new DateOnly(year, month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            var whole = new DirectionalWindow(first, last);
            var actual = first > cut ? null : new DirectionalWindow(first, last < cut ? last : cut);
            var previous = new DirectionalWindow(first.AddYears(-1), first.AddYears(-1).AddMonths(1).AddDays(-1));

            // Objectif du mois entier, tel que le moteur le rend (CA - ecart), sans regle propre.
            var budget = MeasureOperating(ScopeTo(facts.Year, codes, whole, false), null, whole, today);
            var variance = budget[KpiCodes.RevenueBudgetVariance];
            var total = budget[KpiCodes.RevenueTotal];
            decimal? target = variance.Value is { } gap && total.Value is { } sum ? KpiMath.Round(sum - gap) : null;

            points.Add(new GroupMonthPoint(
                month,
                actual is null ? null : SumValidated(facts.Year, codes, actual),
                SumValidated(facts.PreviousYearSeries, codes, previous),
                target,
                actual is null ? null : Occupancy(facts.Year, codes, actual),
                Occupancy(facts.PreviousYearSeries, codes, previous),
                actual is not null && actual.To < last));
        }

        return points;
    }

    private decimal? Occupancy(KpiFactSet facts, IReadOnlySet<string> codes, DirectionalWindow window)
    {
        return lodging
            .Compute(KpiPeriod.Create(window.From, window.To), null, ScopeTo(facts, codes, window, false))
            .First(measure => measure.Code == KpiCodes.OccupancyRate)
            .Value;
    }

    // ------------------------------------------------------------------ Alertes

    private static IReadOnlyCollection<GroupOverviewAlert> BuildAlerts(
        DateOnly from,
        DateOnly to,
        DateTimeOffset nowUtc,
        DirectionalWindow analysis,
        IReadOnlyCollection<DirectionalUnitInfo> units,
        IReadOnlySet<string> codes,
        GroupOverviewFacts facts,
        IReadOnlyDictionary<string, KpiMeasure> now,
        KpiMeasure revenueNow,
        KpiMeasure revenueLastYear,
        IReadOnlyCollection<GroupOverviewUnitRow> rows,
        GroupBudgetElapsed elapsed)
    {
        var alerts = new List<GroupOverviewAlert>();
        var names = units.ToDictionary(unit => unit.Code, unit => unit.Name, StringComparer.OrdinalIgnoreCase);

        // 1. Journees non cloturees (regle du PDG : jours strictement passes sans cloture Cloturee).
        foreach (var row in rows.Where(row => row.UnclosedDayCount > 0))
        {
            alerts.Add(new GroupOverviewAlert(
                GroupOverviewAlertType.UnclosedDays,
                GroupAlertSeverity.Attention,
                row.HotelUnitCode,
                row.HotelUnitName,
                string.Format(French, "{0} journée(s) non clôturée(s) sur la période.", row.UnclosedDayCount),
                row.UnclosedDayCount,
                null));
        }

        // 2. Recettes soumises depuis plus de 48 heures (stricte : 48 h pile ne declenche pas).
        var threshold = nowUtc.AddHours(-PendingValidationAgeHours);

        foreach (var group in facts.SubmittedRevenues
            .Where(revenue => codes.Contains(revenue.HotelUnitCode)
                && revenue.Status == DailyRevenueStatus.Submitted
                && revenue.BusinessDate >= from
                && revenue.BusinessDate <= to
                && revenue.SubmittedAt is { } submittedAt
                && submittedAt < threshold)
            .GroupBy(revenue => revenue.HotelUnitCode, StringComparer.OrdinalIgnoreCase))
        {
            var count = group.Count();

            alerts.Add(new GroupOverviewAlert(
                GroupOverviewAlertType.PendingValidation,
                GroupAlertSeverity.Info,
                group.Key,
                names.GetValueOrDefault(group.Key, group.Key),
                string.Format(
                    French,
                    "{0} recette(s) soumise(s) depuis plus de 48 h, la plus ancienne du {1:dd/MM/yyyy} ; {2:N2} en attente de validation.",
                    count,
                    group.Min(revenue => revenue.BusinessDate).ToDateTime(TimeOnly.MinValue),
                    group.Sum(revenue => revenue.Amount)),
                count,
                KpiMath.Round(group.Sum(revenue => revenue.Amount))));
        }

        // 3. Factures emises de plus de 60 jours a la fin de la fenetre (tranches de la balance agee).
        foreach (var group in facts.Current.Invoices
            .Where(invoice => codes.Contains(invoice.HotelUnitCode)
                && invoice.Status == InvoiceStatus.Issued
                && invoice.InvoiceDate <= analysis.To
                && AgingCalculator.ClassifyAge(AgingCalculator.AgeInDays(invoice.InvoiceDate, analysis.To))
                    is AgingBucket.Days61To90 or AgingBucket.Over90)
            .GroupBy(invoice => invoice.HotelUnitCode, StringComparer.OrdinalIgnoreCase))
        {
            var count = group.Count();
            var amount = KpiMath.Round(group.Sum(invoice => invoice.TotalInclVat));

            alerts.Add(new GroupOverviewAlert(
                GroupOverviewAlertType.OverdueInvoices,
                GroupAlertSeverity.Attention,
                group.Key,
                names.GetValueOrDefault(group.Key, group.Key),
                string.Format(French, "{0} facture(s) émise(s) de plus de 60 jours non réglée(s) : {1:N2}.", count, amount),
                count,
                amount));
        }

        // 4. Budget en retard : realisation inferieure de plus de 10 points au temps ecoule de la
        // base budgetaire (mois entiers). Perimetre entier, puis chaque unite budgetee.
        if (now.TryGetValue(KpiCodes.RevenueBudgetAchievement, out var budget)
            && budget.Value is { } groupAchievement
            && groupAchievement < elapsed.ElapsedSharePercent - BudgetLagThresholdPoints)
        {
            alerts.Add(BudgetAlert(null, null, groupAchievement, elapsed));
        }

        foreach (var row in rows.Where(row => row.BudgetAchievementPercent is { } achieved
            && achieved < elapsed.ElapsedSharePercent - BudgetLagThresholdPoints))
        {
            alerts.Add(BudgetAlert(row.HotelUnitCode, row.HotelUnitName, row.BudgetAchievementPercent!.Value, elapsed));
        }

        // 5. Baisse de plus de 15 % du CA valide contre N-1 (memes jours) : perimetre et unites.
        var groupDecline = KpiMath.Variation(revenueLastYear.Value, revenueNow.Value);

        if (groupDecline is { } drop && drop < RevenueDeclineThresholdPercent)
        {
            alerts.Add(DeclineAlert(null, null, drop, revenueNow.Value, revenueLastYear.Value));
        }

        foreach (var row in rows.Where(row => row.PreviousYearVariancePercent is { } change && change < RevenueDeclineThresholdPercent))
        {
            alerts.Add(DeclineAlert(row.HotelUnitCode, row.HotelUnitName, row.PreviousYearVariancePercent!.Value, row.ValidatedRevenue, row.PreviousYearValidatedRevenue));
        }

        // 6. DSO au-dessus du seuil (seuil critique de la bibliotheque KPI, sinon 60 jours).
        if (now.TryGetValue(KpiCodes.Dso, out var dso) && dso.Value is { } days && days > facts.DsoThresholdDays)
        {
            alerts.Add(new GroupOverviewAlert(
                GroupOverviewAlertType.DsoAboveThreshold,
                GroupAlertSeverity.Attention,
                null,
                null,
                string.Format(French, "DSO de {0:N0} jours, au-dessus du seuil de {1:N0} jours.", days, facts.DsoThresholdDays),
                null,
                days));
        }

        // 7. Tresorerie : sorties engagees a 30 jours superieures aux encaissements attendus, estimes
        // au rythme des encaissements confirmes de la fenetre ramene a 30 jours.
        if (facts.IsGroupWide
            && now.TryGetValue(KpiCodes.CommittedOutflow30D, out var committed) && committed.Value is { } outflow
            && now.TryGetValue(KpiCodes.CashIn, out var cashIn) && cashIn.Value is { } inflow)
        {
            var expected = KpiMath.Round(inflow / analysis.DayCount * 30m);

            if (outflow > expected)
            {
                alerts.Add(new GroupOverviewAlert(
                    GroupOverviewAlertType.CommittedOutflowAboveInflow,
                    GroupAlertSeverity.Attention,
                    null,
                    null,
                    string.Format(
                        French,
                        "Sorties engagées à 30 jours ({0:N2}) supérieures aux encaissements attendus ({1:N2}, rythme des encaissements confirmés de la période ramené à 30 jours).",
                        outflow,
                        expected),
                    null,
                    KpiMath.Round(outflow - expected)));
            }
        }

        // 8. Ecart CA valide / encaissements de plus de 25 % (CollectionRateRules) : chaque unite dont
        // le taux est mesurable, puis le perimetre entier quand il compte plusieurs unites.
        foreach (var row in rows.Where(row => CollectionRateRules.IsGapAlert(row.CollectionRatePercent)))
        {
            alerts.Add(CollectionGapAlert(row.HotelUnitCode, row.HotelUnitName, row.CollectionRatePercent!.Value, row.ValidatedRevenue, row.ConfirmedReceipts));
        }

        if (rows.Count > 1
            && now.TryGetValue(KpiCodes.CollectionRate, out var collection)
            && CollectionRateRules.IsGapAlert(collection.Value))
        {
            alerts.Add(CollectionGapAlert(null, null, collection.Value!.Value, collection.Denominator, collection.Numerator));
        }

        return alerts
            .OrderByDescending(alert => alert.Severity)
            .ThenBy(alert => alert.Type)
            .ThenBy(alert => alert.HotelUnitCode ?? string.Empty, StringComparer.Ordinal)
            .ToArray();
    }

    private static GroupOverviewAlert BudgetAlert(string? code, string? name, decimal achievement, GroupBudgetElapsed elapsed)
    {
        return new GroupOverviewAlert(
            GroupOverviewAlertType.BudgetBehind,
            GroupAlertSeverity.Attention,
            code,
            name,
            string.Format(
                French,
                "Budget réalisé à {0:N1} % pour {1:N1} % du temps écoulé ({2} jour(s) sur {3}) : retard de {4:N1} points.",
                achievement,
                elapsed.ElapsedSharePercent,
                elapsed.ElapsedDays,
                elapsed.BudgetDays,
                elapsed.ElapsedSharePercent - achievement),
            null,
            achievement);
    }

    private static GroupOverviewAlert CollectionGapAlert(string? code, string? name, decimal rate, decimal? revenue, decimal? receipts)
    {
        return new GroupOverviewAlert(
            GroupOverviewAlertType.CollectionGap,
            GroupAlertSeverity.Attention,
            code,
            name,
            CollectionRateRules.GapMessage(rate, revenue, receipts),
            null,
            CollectionRateRules.GapPercent(rate));
    }

    private static GroupOverviewAlert DeclineAlert(string? code, string? name, decimal change, decimal? current, decimal? previous)
    {
        return new GroupOverviewAlert(
            GroupOverviewAlertType.RevenueDecline,
            GroupAlertSeverity.Attention,
            code,
            name,
            string.Format(
                French,
                "CA validé en baisse de {0:N1} % contre N-1 sur les mêmes jours ({1:N2} contre {2:N2}).",
                Math.Abs(change),
                current ?? 0m,
                previous ?? 0m),
            null,
            change);
    }

    // ------------------------------------------------------------------ Moteur KPI

    /// <summary>Toutes les familles du moteur, dans son ordre (la capacite est pretee aux autres).</summary>
    private Dictionary<string, KpiMeasure> Measure(KpiFactSet facts, string? unitCode, DirectionalWindow window, DateOnly today)
    {
        var period = KpiPeriod.Create(window.From, window.To);
        var produced = lodging.Compute(period, unitCode, facts).ToList();
        var capacity = Capacity(produced);

        produced.AddRange(finance.Compute(period, unitCode, facts, capacity, today, KpiDsoMethod.CountBack));
        produced.AddRange(foodBeverage.Compute(period, unitCode, facts));
        produced.AddRange(workforce.Compute(period, unitCode, facts, capacity));
        produced.AddRange(guestExperience.Compute(period, unitCode, facts));

        return ToDictionary(produced);
    }

    /// <summary>Hebergement et finance seulement : ce que la ligne d'unite et les mois lisent.</summary>
    private Dictionary<string, KpiMeasure> MeasureOperating(KpiFactSet facts, string? unitCode, DirectionalWindow window, DateOnly today)
    {
        var period = KpiPeriod.Create(window.From, window.To);
        var produced = lodging.Compute(period, unitCode, facts).ToList();

        produced.AddRange(finance.Compute(period, unitCode ?? "PERIMETRE", facts, Capacity(produced), today, KpiDsoMethod.CountBack));

        return ToDictionary(produced);
    }

    private static KpiCapacity Capacity(IReadOnlyCollection<KpiMeasure> lodgingMeasures)
    {
        var available = lodgingMeasures.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsAvailable)?.Value ?? 0m;
        var occupied = lodgingMeasures.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsOccupied)?.Value ?? 0m;
        return new KpiCapacity((int)available, (int)occupied);
    }

    private static Dictionary<string, KpiMeasure> ToDictionary(IEnumerable<KpiMeasure> measures)
    {
        var result = new Dictionary<string, KpiMeasure>(StringComparer.Ordinal);

        foreach (var measure in measures)
        {
            result.TryAdd(measure.Code, measure);
        }

        return result;
    }

    /// <summary>
    /// Restreint les faits du moteur aux unites lues et a la fenetre. Les ordres de paiement et
    /// les ecritures comptables (sans unite) ne sont gardes que pour une lecture du groupe entier ;
    /// les referentiels (articles, regles de comptes) restent complets, comme dans le moteur.
    /// </summary>
    internal static KpiFactSet ScopeTo(KpiFactSet facts, IReadOnlySet<string> unitCodes, DirectionalWindow window, bool isGroupWide)
    {
        bool InScope(string code) => unitCodes.Contains(code);

        return facts with
        {
            Units = facts.Units.Where(unit => InScope(unit.Code)).ToArray(),
            Rooms = facts.Rooms.Where(room => InScope(room.HotelUnitCode)).ToArray(),
            RoomOutages = facts.RoomOutages.Where(outage => InScope(outage.HotelUnitCode)).ToArray(),
            Stays = facts.Stays.Where(stay => InScope(stay.HotelUnitCode)).ToArray(),
            Revenues = facts.Revenues
                .Where(revenue => InScope(revenue.HotelUnitCode) && window.Contains(revenue.BusinessDate))
                .ToArray(),
            Receipts = facts.Receipts
                .Where(receipt => InScope(receipt.HotelUnitCode) && window.Contains(receipt.ReceiptDate))
                .ToArray(),
            Invoices = facts.Invoices
                .Where(invoice => InScope(invoice.HotelUnitCode) && invoice.InvoiceDate <= window.To)
                .ToArray(),
            BudgetTargets = facts.BudgetTargets.Where(target => InScope(target.HotelUnitCode)).ToArray(),
            PaymentOrders = isGroupWide ? facts.PaymentOrders : [],
            LedgerLines = isGroupWide ? facts.LedgerLines.Where(line => window.Contains(line.EntryDate)).ToArray() : [],
            StockMovements = facts.StockMovements
                .Where(movement => InScope(movement.HotelUnitCode) && window.Contains(movement.MovementDate))
                .ToArray(),
            OpeningStockMovements = facts.OpeningStockMovements.Where(movement => InScope(movement.HotelUnitCode)).ToArray(),
            Payslips = facts.Payslips.Where(payslip => InScope(payslip.HotelUnitCode)).ToArray(),
            Employees = facts.Employees.Where(employee => InScope(employee.HotelUnitCode)).ToArray(),
            Absences = facts.Absences.Where(absence => InScope(absence.HotelUnitCode)).ToArray(),
            TimeEntries = facts.TimeEntries.Where(entry => InScope(entry.HotelUnitCode)).ToArray(),
            HousekeepingTasks = facts.HousekeepingTasks.Where(task => InScope(task.HotelUnitCode)).ToArray(),
            Satisfaction = facts.Satisfaction.Where(entry => InScope(entry.HotelUnitCode)).ToArray()
        };
    }

    private static decimal? SumValidated(KpiFactSet facts, IReadOnlySet<string> unitCodes, DirectionalWindow window)
    {
        var rows = facts.Revenues
            .Where(revenue => unitCodes.Contains(revenue.HotelUnitCode)
                && window.Contains(revenue.BusinessDate)
                && revenue.Status == DailyRevenueStatus.Validated)
            .ToArray();

        return rows.Length == 0 ? null : KpiMath.Round(rows.Sum(revenue => revenue.Total));
    }
}
