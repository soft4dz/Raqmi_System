using System.Globalization;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord directionnel (module 24), calcule en memoire pure a partir des faits deja
/// rapatries - meme partage des roles que <see cref="GroupDashboardCalculator"/> : le service
/// charge, ce calculateur combine, ses tests prouvent chaque regle sans base de donnees.
///
/// AUCUNE DEFINITION NOUVELLE. Occupation, ADR, RevPAR, encaissements, DSO et taux de
/// realisation du budget sont ceux du moteur KPI : ce calculateur appelle
/// <see cref="LodgingKpiCalculator"/> et <see cref="FinanceKpiCalculator"/> sur les faits
/// restreints au perimetre et a la fenetre, exactement comme <see cref="KpiEngine"/> le fait pour
/// la bibliotheque d'indicateurs. Le tableau directionnel, la bibliotheque KPI et le PDG lisent
/// donc les memes chiffres. Le DSO est calcule par epuisement (<see cref="KpiDsoMethod.CountBack"/>) :
/// la methode simple divise par le chiffre facture de la periode, qui ne veut rien dire sur une
/// seule journee.
///
/// LE CA VALIDE est la somme des recettes au statut Validee (regle du budget, du PDG et du
/// moteur). Il vaut null - « — » - quand aucune recette validee n'existe dans la fenetre, et il
/// est « partiel » quand des journees d'unites actives n'ont pas encore de recette validee :
/// un CA de 3 unites sur 5 ne doit pas se lire comme le CA du groupe.
///
/// LES ECARTS sont relatifs (<c>KpiMath.Variation</c>), occupation comprise (meme lecture que le
/// PDG) ; null quand la reference est nulle ou absente.
/// </summary>
public sealed class DirectionalDashboardCalculator
{
    /// <summary>Seuil de l'alerte de baisse : plus de 30 % sous la recette declaree de J-7.</summary>
    public const decimal RevenueDropThresholdPercent = -30m;

    private const string NoValidatedRevenue = "Aucune recette validée sur la période : brouillons, soumises et rejetées ne comptent pas.";

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private readonly LodgingKpiCalculator lodging = new();
    private readonly FinanceKpiCalculator finance = new();

    public DirectionalDashboardResponse Calculate(
        DateOnly date,
        DirectionalPeriod period,
        DateOnly today,
        string? hotelUnitCode,
        DirectionalDashboardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var current = DirectionalWindows.Current(date, period);
        var comparison = DirectionalWindows.Comparison(date, period);
        var previousYear = DirectionalWindows.PreviousYear(current);
        var budgetMonth = DirectionalWindows.BudgetMonth(date);
        var series = DirectionalWindows.Series(date);

        var units = facts.Units.ToArray();
        var scopeCodes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeCodes = units.Where(unit => unit.IsActive)
            .Select(unit => unit.Code)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tiles = BuildTiles(facts, scopeCodes, activeCodes, current, comparison, previousYear, today, out var collectionRate, out var revenueNow);
        var budgetToDate = PilotageBudgetToDate.Build(
            revenueNow,
            PilotageBudgetToDate.TargetFor(facts.Recent.BudgetTargets, scopeCodes, current));

        var rows = units
            .Select(unit => BuildUnitRow(unit, date, today, current, comparison, budgetMonth, series, facts))
            .ToArray();

        var alerts = BuildAlerts(date, today, current, units, facts, rows, collectionRate);

        var chart = BuildGroupSeries(series, scopeCodes, facts);

        var daysInMonth = DateTime.DaysInMonth(date.Year, date.Month);

        return new DirectionalDashboardResponse(
            date,
            period,
            current.From,
            current.To,
            DirectionalWindows.ComparisonLabel(period),
            comparison.From,
            comparison.To,
            previousYear.From,
            previousYear.To,
            hotelUnitCode,
            rows.Length,
            tiles,
            alerts,
            rows,
            chart,
            new DirectionalBudgetMonth(budgetMonth.From, date.Day, daysInMonth, date.Day == daysInMonth),
            collectionRate,
            budgetToDate);
    }

    /// <summary>Le detail d'une unite a la date : indicateurs du jour et serie de 30 jours.</summary>
    public DirectionalUnitDetailResponse CalculateUnitDetail(
        DateOnly date,
        DateOnly today,
        DirectionalUnitInfo unit,
        KpiFactSet recent,
        IReadOnlyCollection<DirectionalEntryFact> entries,
        string? rejectionReason,
        IReadOnlyCollection<DirectionalCategoryAmount> categories)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(recent);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(categories);

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unit.Code };
        var day = new DirectionalWindow(date, date);
        var measures = Measure(Slice(recent, codes, day), unit.Code, day, today);
        var entry = entries.FirstOrDefault(fact => Same(fact.HotelUnitCode, unit.Code) && fact.BusinessDate == date);

        var occupancy = measures[KpiCodes.OccupancyRate];
        var adr = measures[KpiCodes.Adr];
        var revPar = measures[KpiCodes.RevPar];

        return new DirectionalUnitDetailResponse(
            date,
            unit.Code,
            unit.Name,
            ToState(entry),
            entry?.Total,
            entry?.Status == DailyRevenueStatus.Rejected ? rejectionReason : null,
            categories,
            occupancy.Value,
            adr.Value,
            revPar.Value,
            Notes(occupancy, adr, revPar),
            BuildUnitSeries(unit.Code, DirectionalWindows.Series(date), recent, today));
    }

    // ------------------------------------------------------------------ Tuiles

    private IReadOnlyCollection<DirectionalTile> BuildTiles(
        DirectionalDashboardFacts facts,
        IReadOnlySet<string> scopeCodes,
        IReadOnlySet<string> activeCodes,
        DirectionalWindow current,
        DirectionalWindow comparison,
        DirectionalWindow previousYear,
        DateOnly today,
        out PilotageRatio collectionRate,
        out KpiMeasure revenue)
    {
        var now = Measure(Slice(facts.Recent, scopeCodes, current), null, current, today);
        var before = Measure(Slice(facts.Recent, scopeCodes, comparison), null, comparison, today);
        var lastYear = Measure(Slice(facts.PreviousYear, scopeCodes, previousYear), null, previousYear, today);

        var revenueNow = ValidatedRevenue(facts.Recent, scopeCodes, activeCodes, current);
        var revenueBefore = ValidatedRevenue(facts.Recent, scopeCodes, activeCodes, comparison);
        var revenueLastYear = ValidatedRevenue(facts.PreviousYear, scopeCodes, activeCodes, previousYear);

        // Taux d'encaissement du moteur sur les memes faits que les tuiles, avec ses comparaisons.
        collectionRate = CollectionRateRules.ToRatio(now[KpiCodes.CollectionRate], revenueNow) with
        {
            ComparisonValue = before[KpiCodes.CollectionRate].Value,
            PreviousYearValue = lastYear[KpiCodes.CollectionRate].Value
        };
        revenue = revenueNow;

        return
        [
            Tile(DirectionalTileCodes.Revenue, "CA validé", DirectionalValueKind.Amount, KpiPolarity.HigherIsBetter,
                revenueNow, revenueBefore, revenueLastYear),
            Tile(DirectionalTileCodes.Occupancy, "Occupation", DirectionalValueKind.Percent, KpiPolarity.HigherIsBetter,
                now[KpiCodes.OccupancyRate], before[KpiCodes.OccupancyRate], lastYear[KpiCodes.OccupancyRate]),
            Tile(DirectionalTileCodes.Adr, "ADR", DirectionalValueKind.Amount, KpiPolarity.HigherIsBetter,
                now[KpiCodes.Adr], before[KpiCodes.Adr], lastYear[KpiCodes.Adr]),
            Tile(DirectionalTileCodes.RevPar, "RevPAR", DirectionalValueKind.Amount, KpiPolarity.HigherIsBetter,
                now[KpiCodes.RevPar], before[KpiCodes.RevPar], lastYear[KpiCodes.RevPar]),
            Tile(DirectionalTileCodes.CashIn, "Encaissements", DirectionalValueKind.Amount, KpiPolarity.HigherIsBetter,
                now[KpiCodes.CashIn], before[KpiCodes.CashIn], lastYear[KpiCodes.CashIn]),
            Tile(DirectionalTileCodes.Dso, "DSO", DirectionalValueKind.Days, KpiPolarity.LowerIsBetter,
                now[KpiCodes.Dso], before[KpiCodes.Dso], lastYear[KpiCodes.Dso])
        ];
    }

    private static DirectionalTile Tile(
        string code,
        string label,
        DirectionalValueKind kind,
        KpiPolarity polarity,
        KpiMeasure current,
        KpiMeasure comparison,
        KpiMeasure previousYear)
    {
        return new DirectionalTile(
            code,
            label,
            kind,
            polarity,
            current.Value,
            current.Quality,
            current.MissingData,
            comparison.Value,
            KpiMath.Variation(comparison.Value, current.Value),
            previousYear.Value,
            KpiMath.Variation(previousYear.Value, current.Value));
    }

    /// <summary>
    /// CA valide du perimetre sur la fenetre, sous forme de mesure pour porter sa qualite : null
    /// (« donnee manquante ») sans aucune recette validee, « partiel » quand des journees d'unites
    /// actives n'en ont pas encore.
    /// </summary>
    internal static KpiMeasure ValidatedRevenue(
        KpiFactSet facts,
        IReadOnlySet<string> scopeCodes,
        IReadOnlySet<string> activeCodes,
        DirectionalWindow window)
    {
        var validated = facts.Revenues
            .Where(revenue => scopeCodes.Contains(revenue.HotelUnitCode)
                && window.Contains(revenue.BusinessDate)
                && revenue.Status == DailyRevenueStatus.Validated)
            .ToArray();

        if (validated.Length == 0)
        {
            return KpiMeasure.Missing(KpiCodes.RevenueTotal, null, NoValidatedRevenue);
        }

        var measure = KpiMeasure.Amount(KpiCodes.RevenueTotal, null, validated.Sum(revenue => revenue.Total));

        var covered = validated
            .Select(revenue => (Code: revenue.HotelUnitCode.ToUpperInvariant(), revenue.BusinessDate))
            .ToHashSet();

        var missing = 0;

        foreach (var code in activeCodes)
        {
            for (var day = window.From; day <= window.To; day = day.AddDays(1))
            {
                if (!covered.Contains((code.ToUpperInvariant(), day)))
                {
                    missing++;
                }
            }
        }

        return missing == 0
            ? measure
            : measure.WithWarning(string.Format(
                French,
                "{0} journée(s) d'unité sans recette validée sur la période : le CA est partiel.",
                missing));
    }

    // ------------------------------------------------------------------ Unites

    private DirectionalUnitRow BuildUnitRow(
        DirectionalUnitInfo unit,
        DateOnly date,
        DateOnly today,
        DirectionalWindow current,
        DirectionalWindow comparison,
        DirectionalWindow budgetMonth,
        DirectionalWindow series,
        DirectionalDashboardFacts facts)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unit.Code };
        var measures = Measure(Slice(facts.Recent, codes, current), unit.Code, current, today);
        var budget = Measure(Slice(facts.Recent, codes, budgetMonth), unit.Code, budgetMonth, today);

        var validated = SumValidated(facts.Recent, unit.Code, current);
        var comparisonValidated = SumValidated(facts.Recent, unit.Code, comparison);

        var submitted = facts.Entries
            .Where(entry => Same(entry.HotelUnitCode, unit.Code)
                && current.Contains(entry.BusinessDate)
                && entry.Status == DailyRevenueStatus.Submitted)
            .Sum(entry => entry.Total);

        var entryAtDate = facts.Entries.FirstOrDefault(entry =>
            Same(entry.HotelUnitCode, unit.Code) && entry.BusinessDate == date);

        // Objectif du mois = CA du mois a date - ecart, les deux tels que le moteur les rend : la
        // colonne n'a pas de regle budgetaire propre.
        var achievement = budget[KpiCodes.RevenueBudgetAchievement];
        var variance = budget[KpiCodes.RevenueBudgetVariance];
        var monthRevenue = budget[KpiCodes.RevenueTotal];
        decimal? target = variance.Value is { } gap && monthRevenue.Value is { } total
            ? KpiMath.Round(total - gap)
            : null;

        // Budget a date de la fenetre affichee (regle du cockpit), pour la jauge et le rapport J-1.
        var budgetToDate = PilotageBudgetToDate.TargetFor(facts.Recent.BudgetTargets, codes, current);

        var occupancy = measures[KpiCodes.OccupancyRate];
        var adr = measures[KpiCodes.Adr];
        var revPar = measures[KpiCodes.RevPar];

        return new DirectionalUnitRow(
            unit.Code,
            unit.Name,
            unit.IsActive,
            ToState(entryAtDate),
            validated,
            KpiMath.Round(submitted),
            occupancy.Value,
            adr.Value,
            revPar.Value,
            Notes(occupancy, adr, revPar),
            comparisonValidated,
            KpiMath.Variation(comparisonValidated, validated),
            target,
            target is null ? null : monthRevenue.Value,
            target is null ? null : achievement.Value,
            BuildUnitSeries(unit.Code, series, facts.Recent, today),
            measures[KpiCodes.CashIn].Value,
            measures[KpiCodes.CollectionRate].Value,
            budgetToDate,
            budgetToDate is > 0m && validated is { } done ? KpiMath.Percent(done, budgetToDate.Value) : null);
    }

    private IReadOnlyCollection<DirectionalSeriesPoint> BuildUnitSeries(
        string unitCode,
        DirectionalWindow series,
        KpiFactSet facts,
        DateOnly today)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unitCode };
        var unitFacts = Slice(facts, codes, series);
        var points = new List<DirectionalSeriesPoint>(series.DayCount);

        for (var day = series.From; day <= series.To; day = day.AddDays(1))
        {
            var window = new DirectionalWindow(day, day);
            var occupancy = lodging
                // Faits recoupes au jour : le calculateur ne filtre pas les recettes par date, il
                // prend celles qu'on lui donne pour la periode demandee.
                .Compute(KpiPeriod.Create(day, day), unitCode, Slice(unitFacts, codes, window))
                .First(measure => measure.Code == KpiCodes.OccupancyRate);

            points.Add(new DirectionalSeriesPoint(day, SumValidated(unitFacts, unitCode, window), occupancy.Value));
        }

        return points;
    }

    private static IReadOnlyCollection<DirectionalChartPoint> BuildGroupSeries(
        DirectionalWindow series,
        IReadOnlySet<string> scopeCodes,
        DirectionalDashboardFacts facts)
    {
        var points = new List<DirectionalChartPoint>(series.DayCount);

        for (var day = series.From; day <= series.To; day = day.AddDays(1))
        {
            points.Add(new DirectionalChartPoint(
                day,
                SumValidated(facts.Recent, scopeCodes, day),
                SumValidated(facts.Recent, scopeCodes, day.AddDays(-DirectionalWindows.WeekShiftDays)),
                SumValidated(facts.PreviousYear, scopeCodes, day.AddYears(-1))));
        }

        return points;
    }

    // ------------------------------------------------------------------ Alertes

    private static IReadOnlyCollection<DirectionalAlert> BuildAlerts(
        DateOnly date,
        DateOnly today,
        DirectionalWindow current,
        IReadOnlyCollection<DirectionalUnitInfo> units,
        DirectionalDashboardFacts facts,
        IReadOnlyCollection<DirectionalUnitRow> rows,
        PilotageRatio collectionRate)
    {
        var alerts = new List<DirectionalAlert>();
        var weekBefore = date.AddDays(-DirectionalWindows.WeekShiftDays);

        var closedByUnit = facts.ClosedDays
            .Where(closing => closing.Status == ClosingStatus.Closed)
            .GroupBy(closing => closing.HotelUnitCode.ToUpperInvariant())
            .ToDictionary(group => group.Key, group => group.Select(closing => closing.BusinessDate).ToHashSet());

        foreach (var unit in units)
        {
            var entries = facts.Entries.Where(entry => Same(entry.HotelUnitCode, unit.Code)).ToArray();
            var entryAtDate = entries.FirstOrDefault(entry => entry.BusinessDate == date);

            // 1. Aucune saisie a la date : seules les unites actives sont attendues.
            if (unit.IsActive && entryAtDate is null)
            {
                alerts.Add(new DirectionalAlert(
                    DirectionalAlertType.MissingEntry,
                    unit.Code,
                    unit.Name,
                    string.Format(French, "Aucune recette saisie pour le {0:dd/MM/yyyy}.", date.ToDateTime(TimeOnly.MinValue)),
                    null,
                    null));
            }

            // 2. Baisse de plus de 30 % de la recette DECLAREE (validee ou soumise) contre J-7 :
            // la recette soumise compte, sinon une validation simplement en retard declencherait
            // une fausse alerte de baisse.
            var declared = Declared(entryAtDate);
            var declaredWeekBefore = Declared(entries.FirstOrDefault(entry => entry.BusinessDate == weekBefore));

            if (declared is not null && declaredWeekBefore is > 0m)
            {
                var variation = KpiMath.Variation(declaredWeekBefore, declared);

                if (variation is { } drop && drop < RevenueDropThresholdPercent)
                {
                    alerts.Add(new DirectionalAlert(
                        DirectionalAlertType.RevenueDrop,
                        unit.Code,
                        unit.Name,
                        string.Format(
                            French,
                            "Recette déclarée (validée ou soumise) en baisse de {0:N1} % contre J-7 ({1:N2} contre {2:N2}).",
                            Math.Abs(drop),
                            declared.Value,
                            declaredWeekBefore.Value),
                        null,
                        drop));
                }
            }

            // 3. Recettes rejetees pas encore resoumises, toutes dates jusqu'a la date choisie.
            var rejected = facts.RejectedEntries
                .Where(entry => Same(entry.HotelUnitCode, unit.Code)
                    && entry.Status == DailyRevenueStatus.Rejected
                    && entry.BusinessDate <= date)
                .ToArray();

            if (rejected.Length > 0)
            {
                var oldest = rejected.Min(entry => entry.BusinessDate);

                alerts.Add(new DirectionalAlert(
                    DirectionalAlertType.RejectedRevenue,
                    unit.Code,
                    unit.Name,
                    string.Format(
                        French,
                        "{0} recette(s) rejetée(s) non resoumise(s), la plus ancienne du {1:dd/MM/yyyy}.",
                        rejected.Length,
                        oldest.ToDateTime(TimeOnly.MinValue)),
                    rejected.Length,
                    null));
            }

            // 4. Journees non cloturees de la periode : regle du PDG (jours strictement passes
            // sans cloture au statut Cloturee ; une journee rouverte est ouverte).
            if (unit.IsActive)
            {
                var unclosed = GroupDashboardCalculator.CountUnclosedDays(
                    current.From,
                    current.To,
                    today,
                    closedByUnit.GetValueOrDefault(unit.Code.ToUpperInvariant()));

                if (unclosed > 0)
                {
                    alerts.Add(new DirectionalAlert(
                        DirectionalAlertType.UnclosedDays,
                        unit.Code,
                        unit.Name,
                        string.Format(French, "{0} journée(s) non clôturée(s) sur la période.", unclosed),
                        unclosed,
                        null));
                }
            }
        }

        // 5. Ecart CA valide / encaissements de plus de 25 % (regle CollectionRateRules) : chaque
        // unite dont le taux est mesurable, puis le perimetre entier quand il compte plusieurs unites.
        foreach (var row in rows.Where(row => CollectionRateRules.IsGapAlert(row.CollectionRatePercent)))
        {
            alerts.Add(new DirectionalAlert(
                DirectionalAlertType.CollectionGap,
                row.HotelUnitCode,
                row.HotelUnitName,
                CollectionRateRules.GapMessage(row.CollectionRatePercent!.Value, row.ValidatedRevenue, row.ConfirmedReceipts),
                null,
                CollectionRateRules.GapPercent(row.CollectionRatePercent)));
        }

        if (units.Count > 1 && CollectionRateRules.IsGapAlert(collectionRate.Value))
        {
            alerts.Add(new DirectionalAlert(
                DirectionalAlertType.CollectionGap,
                null,
                null,
                CollectionRateRules.GapMessage(collectionRate.Value!.Value, collectionRate.Denominator, collectionRate.Numerator),
                null,
                CollectionRateRules.GapPercent(collectionRate.Value)));
        }

        return alerts
            .OrderBy(alert => alert.Type)
            .ThenBy(alert => alert.HotelUnitCode, StringComparer.Ordinal)
            .ToArray();
    }

    private static decimal? Declared(DirectionalEntryFact? entry)
    {
        return entry is { Status: DailyRevenueStatus.Validated or DailyRevenueStatus.Submitted }
            ? entry.Total
            : null;
    }

    // ------------------------------------------------------------------ Moteur KPI

    /// <summary>
    /// Les mesures d'hebergement puis de finance d'un perimetre, dans l'ordre du moteur
    /// (<see cref="KpiEngine"/> : la capacite de l'hebergement est pretee a la finance).
    /// </summary>
    private Dictionary<string, KpiMeasure> Measure(
        KpiFactSet facts,
        string? unitCode,
        DirectionalWindow window,
        DateOnly today)
    {
        var period = KpiPeriod.Create(window.From, window.To);
        var produced = lodging.Compute(period, unitCode, facts).ToList();

        var available = produced.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsAvailable)?.Value ?? 0m;
        var occupied = produced.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsOccupied)?.Value ?? 0m;

        produced.AddRange(finance.Compute(
            period,
            unitCode,
            facts,
            new KpiCapacity((int)available, (int)occupied),
            today,
            KpiDsoMethod.CountBack));

        var measures = new Dictionary<string, KpiMeasure>(StringComparer.Ordinal);

        foreach (var measure in produced)
        {
            measures.TryAdd(measure.Code, measure);
        }

        return measures;
    }

    /// <summary>
    /// Restreint les faits du moteur aux unites lues et a la fenetre - meme restriction que
    /// <c>KpiEngine.ScopeTo</c>, plus la fenetre : les calculateurs du moteur additionnent les
    /// recettes et les encaissements qu'ils recoivent, sans relire les dates.
    /// </summary>
    internal static KpiFactSet Slice(KpiFactSet facts, IReadOnlySet<string> unitCodes, DirectionalWindow window)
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
            PaymentOrders = [],
            LedgerLines = [],
            StockMovements = [],
            OpeningStockMovements = [],
            Payslips = [],
            Employees = [],
            Absences = [],
            TimeEntries = [],
            HousekeepingTasks = [],
            Satisfaction = []
        };
    }

    private static decimal? SumValidated(KpiFactSet facts, string unitCode, DirectionalWindow window)
    {
        var rows = facts.Revenues
            .Where(revenue => Same(revenue.HotelUnitCode, unitCode)
                && window.Contains(revenue.BusinessDate)
                && revenue.Status == DailyRevenueStatus.Validated)
            .ToArray();

        return rows.Length == 0 ? null : KpiMath.Round(rows.Sum(revenue => revenue.Total));
    }

    private static decimal? SumValidated(KpiFactSet facts, IReadOnlySet<string> unitCodes, DateOnly day)
    {
        var rows = facts.Revenues
            .Where(revenue => unitCodes.Contains(revenue.HotelUnitCode)
                && revenue.BusinessDate == day
                && revenue.Status == DailyRevenueStatus.Validated)
            .ToArray();

        return rows.Length == 0 ? null : KpiMath.Round(rows.Sum(revenue => revenue.Total));
    }

    private static IReadOnlyCollection<string> Notes(params KpiMeasure[] measures)
    {
        return measures
            .SelectMany(measure => measure.MissingData)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static DirectionalEntryState ToState(DirectionalEntryFact? entry)
    {
        return entry?.Status switch
        {
            null => DirectionalEntryState.Missing,
            DailyRevenueStatus.Draft => DirectionalEntryState.Draft,
            DailyRevenueStatus.Submitted => DirectionalEntryState.Submitted,
            DailyRevenueStatus.Validated => DirectionalEntryState.Validated,
            DailyRevenueStatus.Rejected => DirectionalEntryState.Rejected,
            _ => DirectionalEntryState.Missing
        };
    }

    private static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
