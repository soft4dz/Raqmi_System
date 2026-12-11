using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le calculateur du tableau directionnel (module 24), sans base : les six tuiles et leurs deux
/// comparaisons, les donnees manquantes ou partielles, les trois periodes, le budget du mois, les
/// quatre alertes et les series des graphes. Les definitions (occupation, ADR, RevPAR, DSO,
/// budget) sont celles du moteur KPI : les attendus ci-dessous sont ceux du moteur.
/// </summary>
public sealed class DirectionalDashboardCalculatorTests
{
    private static readonly DateOnly Date = new(2026, 12, 9);
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static readonly Guid Room1 = Guid.NewGuid();
    private static readonly Guid Room2 = Guid.NewGuid();
    private static readonly Guid Room3 = Guid.NewGuid();

    // ------------------------------------------------------------------ Fenetres

    [Fact]
    public void Day_compares_to_the_same_weekday_one_week_earlier_and_to_the_same_day_a_year_earlier()
    {
        var comparison = DirectionalWindows.Comparison(Date, DirectionalPeriod.Day);
        var previousYear = DirectionalWindows.PreviousYear(DirectionalWindows.Current(Date, DirectionalPeriod.Day));

        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 2)), comparison);
        Assert.Equal(new DirectionalWindow(new DateOnly(2025, 12, 9), new DateOnly(2025, 12, 9)), previousYear);
        Assert.Equal("J-7", DirectionalWindows.ComparisonLabel(DirectionalPeriod.Day));
    }

    [Fact]
    public void Month_to_date_compares_to_the_same_days_of_the_previous_month_clamped_to_its_end()
    {
        var march31 = new DateOnly(2026, 3, 31);

        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 3, 1), march31), DirectionalWindows.Current(march31, DirectionalPeriod.MonthToDate));
        Assert.Equal(
            new DirectionalWindow(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
            DirectionalWindows.Comparison(march31, DirectionalPeriod.MonthToDate));
        Assert.Equal("M-1", DirectionalWindows.ComparisonLabel(DirectionalPeriod.MonthToDate));
    }

    [Fact]
    public void Year_to_date_compares_to_the_previous_period_of_the_same_length()
    {
        var date = new DateOnly(2026, 1, 10);
        var comparison = DirectionalWindows.Comparison(date, DirectionalPeriod.YearToDate);

        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 1, 1), date), DirectionalWindows.Current(date, DirectionalPeriod.YearToDate));
        Assert.Equal(new DirectionalWindow(new DateOnly(2025, 12, 22), new DateOnly(2025, 12, 31)), comparison);
        Assert.Equal(10, comparison.DayCount);
    }

    [Theory]
    [InlineData(null, DirectionalPeriod.Day)]
    [InlineData("day", DirectionalPeriod.Day)]
    [InlineData("MTD", DirectionalPeriod.MonthToDate)]
    [InlineData("ytd", DirectionalPeriod.YearToDate)]
    public void Period_query_values_are_parsed(string? value, DirectionalPeriod expected)
    {
        Assert.True(DirectionalWindows.TryParsePeriod(value, out var period));
        Assert.Equal(expected, period);
    }

    [Fact]
    public void An_unknown_period_is_refused()
    {
        Assert.False(DirectionalWindows.TryParsePeriod("week", out _));
    }

    // ------------------------------------------------------------------ Tuiles

    [Fact]
    public void Tiles_follow_the_kpi_engine_and_compare_to_week_before_and_previous_year()
    {
        var recent = Facts(
            rooms: [Room("H1", Room1), Room("H1", Room2)],
            stays: [Stay("H1", Room1, Date, Date.AddDays(1)), Stay("H1", Room1, Date.AddDays(-7), Date.AddDays(-6))],
            revenues: [Validated("H1", Date, 200m, 50m), Validated("H1", Date.AddDays(-7), 100m, 25m)],
            receipts: [new KpiReceiptFact("H1", Date, 300m, ReceiptStatus.Confirmed), new KpiReceiptFact("H1", Date, 999m, ReceiptStatus.Draft)],
            invoices: [new KpiInvoiceFact("H1", "C1", Date.AddDays(-20), 500m, InvoiceStatus.Issued)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], entries: [Entry("H1", Date, 250m, DailyRevenueStatus.Validated)]);

        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        Assert.Equal(250m, revenue.Value);
        Assert.Equal(125m, revenue.ComparisonValue);
        Assert.Equal(100m, revenue.ComparisonVariancePercent);
        Assert.Null(revenue.PreviousYearValue);
        Assert.Null(revenue.PreviousYearVariancePercent);

        // Une chambre occupee sur deux, l'hebergement (200) divise par une nuitee vendue puis par
        // deux nuitees disponibles.
        Assert.Equal(50m, Tile(dashboard, DirectionalTileCodes.Occupancy).Value);
        Assert.Equal(200m, Tile(dashboard, DirectionalTileCodes.Adr).Value);
        Assert.Equal(100m, Tile(dashboard, DirectionalTileCodes.RevPar).Value);
        Assert.Equal(100m, Tile(dashboard, DirectionalTileCodes.Adr).ComparisonValue);

        // Seul l'encaissement Confirme compte ; DSO par epuisement : la facture a 20 jours.
        Assert.Equal(300m, Tile(dashboard, DirectionalTileCodes.CashIn).Value);
        var dso = Tile(dashboard, DirectionalTileCodes.Dso);
        Assert.Equal(20m, dso.Value);
        Assert.Equal(KpiPolarity.LowerIsBetter, dso.Polarity);
    }

    [Fact]
    public void Previous_year_values_come_from_the_previous_year_facts()
    {
        var lastYear = Date.AddYears(-1);
        var recent = Facts(revenues: [Validated("H1", Date, 300m, 0m)]);
        var previous = Facts(revenues: [Validated("H1", lastYear, 200m, 0m)]);

        var dashboard = Calculate(recent, previous, [Unit("H1")], entries: [Entry("H1", Date, 300m, DailyRevenueStatus.Validated)]);

        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        Assert.Equal(200m, revenue.PreviousYearValue);
        Assert.Equal(50m, revenue.PreviousYearVariancePercent);
        Assert.Equal(lastYear, dashboard.PreviousYearFrom);
    }

    [Fact]
    public void Without_any_validated_revenue_the_revenue_tile_is_missing_never_zero()
    {
        var recent = Facts(
            rooms: [Room("H1", Room1)],
            stays: [Stay("H1", Room1, Date, Date.AddDays(1))],
            revenues: [new KpiRevenueFact("H1", Date, 100m, 0m, 0m, 0m, DailyRevenueStatus.Submitted)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], entries: [Entry("H1", Date, 100m, DailyRevenueStatus.Submitted)]);

        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        Assert.Null(revenue.Value);
        Assert.Equal(KpiQuality.MissingData, revenue.Quality);
        Assert.NotEmpty(revenue.Notes);

        // Chambre occupee, recette pas validee : le moteur refuse un ADR a zero.
        var adr = Tile(dashboard, DirectionalTileCodes.Adr);
        Assert.Null(adr.Value);
        Assert.Equal(KpiQuality.MissingData, adr.Quality);
        Assert.Equal(100m, Tile(dashboard, DirectionalTileCodes.Occupancy).Value);

        var row = Assert.Single(dashboard.Units);
        Assert.Null(row.ValidatedRevenue);
        Assert.Equal(100m, row.SubmittedRevenue);
        Assert.Equal(DirectionalEntryState.Submitted, row.EntryState);
    }

    [Fact]
    public void Revenue_is_partial_when_an_active_unit_has_no_validated_revenue_yet()
    {
        var recent = Facts(revenues: [Validated("H1", Date, 100m, 0m)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1"), Unit("H2")], entries: [Entry("H1", Date, 100m, DailyRevenueStatus.Validated)]);

        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        Assert.Equal(100m, revenue.Value);
        Assert.Equal(KpiQuality.Partial, revenue.Quality);
        Assert.Contains(revenue.Notes, note => note.StartsWith("1 journée", StringComparison.Ordinal));
    }

    [Fact]
    public void Facts_of_units_outside_the_roster_are_never_counted()
    {
        // Le service ne remet que les unites du perimetre ; le calculateur ne lit qu'elles, meme
        // si les faits en contiennent d'autres.
        var recent = Facts(
            revenues: [Validated("H1", Date, 100m, 0m), Validated("OTHER", Date, 5000m, 0m)],
            receipts: [new KpiReceiptFact("OTHER", Date, 7000m, ReceiptStatus.Confirmed)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], entries: [Entry("H1", Date, 100m, DailyRevenueStatus.Validated)]);

        Assert.Equal(100m, Tile(dashboard, DirectionalTileCodes.Revenue).Value);
        Assert.Equal(0m, Tile(dashboard, DirectionalTileCodes.CashIn).Value);
        Assert.DoesNotContain(dashboard.Units, row => row.HotelUnitCode == "OTHER");
        Assert.Equal(1, dashboard.UnitCount);
    }

    [Fact]
    public void Month_to_date_sums_the_month_and_compares_to_the_previous_month()
    {
        var recent = Facts(revenues:
        [
            Validated("H1", new DateOnly(2026, 12, 1), 100m, 0m),
            Validated("H1", Date, 200m, 0m),
            Validated("H1", new DateOnly(2026, 11, 5), 150m, 0m),
            Validated("H1", new DateOnly(2026, 11, 20), 999m, 0m)
        ]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], period: DirectionalPeriod.MonthToDate);

        Assert.Equal(new DateOnly(2026, 12, 1), dashboard.From);
        Assert.Equal(new DateOnly(2026, 11, 1), dashboard.ComparisonFrom);
        Assert.Equal(new DateOnly(2026, 11, 9), dashboard.ComparisonTo);

        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        Assert.Equal(300m, revenue.Value);
        Assert.Equal(150m, revenue.ComparisonValue);
        Assert.Equal(100m, revenue.ComparisonVariancePercent);
        Assert.Equal(KpiQuality.Partial, revenue.Quality);
    }

    // ------------------------------------------------------------------ Unites et budget

    [Fact]
    public void Unit_row_reads_occupancy_adr_revpar_week_delta_and_month_budget()
    {
        var recent = Facts(
            rooms: [Room("H1", Room1), Room("H1", Room2)],
            stays: [Stay("H1", Room1, Date, Date.AddDays(1)), Stay("H1", Room2, Date, Date.AddDays(1))],
            revenues:
            [
                Validated("H1", Date, 400m, 100m),
                Validated("H1", Date.AddDays(-7), 1000m, 0m),
                Validated("H1", new DateOnly(2026, 12, 1), 500m, 0m)
            ],
            budget: [new KpiBudgetTargetFact("H1", 2026, 12, 3000m), new KpiBudgetTargetFact("H1", 2026, 11, 99999m)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], entries: [Entry("H1", Date, 500m, DailyRevenueStatus.Validated)]);

        var row = Assert.Single(dashboard.Units);
        Assert.Equal(DirectionalEntryState.Validated, row.EntryState);
        Assert.Equal(500m, row.ValidatedRevenue);
        Assert.Equal(100m, row.OccupancyRatePercent);
        Assert.Equal(200m, row.Adr);
        Assert.Equal(200m, row.RevPar);
        Assert.Equal(1000m, row.ComparisonValidatedRevenue);
        Assert.Equal(-50m, row.ComparisonVariancePercent);

        // Mois a date : 500 (le 1er) + 1000 (le 2) + 500 (le 9) contre l'objectif du MOIS ENTIER.
        Assert.Equal(3000m, row.BudgetMonthTarget);
        Assert.Equal(2000m, row.BudgetMonthRevenue);
        Assert.Equal(66.67m, row.BudgetAchievementPercent);

        Assert.False(dashboard.BudgetMonth.IsComplete);
        Assert.Equal(9, dashboard.BudgetMonth.DaysElapsed);
        Assert.Equal(31, dashboard.BudgetMonth.DaysInMonth);
    }

    [Fact]
    public void A_unit_without_a_frozen_budget_has_no_budget_columns()
    {
        var recent = Facts(revenues: [Validated("H1", Date, 100m, 0m)]);

        var row = Assert.Single(Calculate(recent, KpiFactSet.Empty, [Unit("H1")]).Units);

        Assert.Null(row.BudgetMonthTarget);
        Assert.Null(row.BudgetMonthRevenue);
        Assert.Null(row.BudgetAchievementPercent);
    }

    [Fact]
    public void A_unit_without_rooms_has_no_occupancy()
    {
        var recent = Facts(revenues: [Validated("H1", Date, 100m, 0m)]);

        var row = Assert.Single(Calculate(recent, KpiFactSet.Empty, [Unit("H1")]).Units);

        Assert.Null(row.OccupancyRatePercent);
        Assert.Null(row.RevPar);
        Assert.NotEmpty(row.Notes);
    }

    // ------------------------------------------------------------------ Alertes

    [Fact]
    public void Alerts_name_the_unit_for_missing_entry_drop_rejection_and_unclosed_days()
    {
        var units = new[] { Unit("H1"), Unit("H2"), Unit("H3"), Unit("OLD", isActive: false) };

        var entries = new[]
        {
            // H1 : soumise a 600 contre 1000 validee a J-7 : baisse de 40 %, la recette soumise compte.
            Entry("H1", Date, 600m, DailyRevenueStatus.Submitted),
            Entry("H1", Date.AddDays(-7), 1000m, DailyRevenueStatus.Validated),
            // H2 : rien a la date.
            Entry("H2", Date.AddDays(-7), 1000m, DailyRevenueStatus.Validated),
            // H3 : baisse de 20 % seulement.
            Entry("H3", Date, 800m, DailyRevenueStatus.Validated),
            Entry("H3", Date.AddDays(-7), 1000m, DailyRevenueStatus.Validated)
        };

        var rejected = new[]
        {
            Entry("H3", new DateOnly(2026, 11, 30), 10m, DailyRevenueStatus.Rejected),
            Entry("H3", new DateOnly(2026, 12, 3), 10m, DailyRevenueStatus.Rejected),
            Entry("H3", Date.AddDays(1), 10m, DailyRevenueStatus.Rejected)
        };

        var closed = new[]
        {
            new GroupClosedDayFact("H1", Date, ClosingStatus.Closed),
            new GroupClosedDayFact("H3", Date, ClosingStatus.Closed),
            new GroupClosedDayFact("H2", Date, ClosingStatus.Reopened)
        };

        var dashboard = new DirectionalDashboardCalculator().Calculate(
            Date,
            DirectionalPeriod.Day,
            Today,
            null,
            new DirectionalDashboardFacts(units, KpiFactSet.Empty, KpiFactSet.Empty, entries, rejected, closed));

        var missing = Assert.Single(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.MissingEntry);
        Assert.Equal("H2", missing.HotelUnitCode);
        Assert.Contains("09/12/2026", missing.Message);

        var drop = Assert.Single(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.RevenueDrop);
        Assert.Equal("H1", drop.HotelUnitCode);
        Assert.Equal(-40m, drop.VariancePercent);

        // Le rejet date d'apres la date choisie n'est pas compte.
        var rejection = Assert.Single(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.RejectedRevenue);
        Assert.Equal("H3", rejection.HotelUnitCode);
        Assert.Equal(2, rejection.Count);
        Assert.Contains("30/11/2026", rejection.Message);

        // Une journee rouverte n'est pas close ; l'unite desactivee n'est attendue nulle part.
        var unclosed = Assert.Single(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.UnclosedDays);
        Assert.Equal("H2", unclosed.HotelUnitCode);
        Assert.DoesNotContain(dashboard.Alerts, alert => alert.HotelUnitCode == "OLD");
        Assert.All(dashboard.Alerts, alert => Assert.False(string.IsNullOrWhiteSpace(alert.HotelUnitName)));
    }

    [Fact]
    public void The_running_day_is_never_reproached_for_not_being_closed()
    {
        var dashboard = new DirectionalDashboardCalculator().Calculate(
            Today,
            DirectionalPeriod.Day,
            Today,
            null,
            new DirectionalDashboardFacts([Unit("H1")], KpiFactSet.Empty, KpiFactSet.Empty, [Entry("H1", Today, 1m, DailyRevenueStatus.Draft)], [], []));

        Assert.DoesNotContain(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.UnclosedDays);
        Assert.Equal(DirectionalEntryState.Draft, Assert.Single(dashboard.Units).EntryState);
    }

    // ------------------------------------------------------------------ Series

    [Fact]
    public void Series_cover_thirty_days_with_week_and_year_overlays()
    {
        var recent = Facts(
            rooms: [Room("H1", Room1), Room("H1", Room2)],
            stays: [Stay("H1", Room1, Date, Date.AddDays(1))],
            revenues: [Validated("H1", Date, 100m, 0m), Validated("H1", Date.AddDays(-7), 80m, 0m)]);
        var previous = Facts(revenues: [Validated("H1", Date.AddYears(-1), 60m, 0m)]);

        var dashboard = Calculate(recent, previous, [Unit("H1")]);

        Assert.Equal(30, dashboard.GroupSeries.Count);
        Assert.Equal(Date.AddDays(-29), dashboard.GroupSeries.First().Date);

        var last = dashboard.GroupSeries.Last();
        Assert.Equal(Date, last.Date);
        Assert.Equal(100m, last.ValidatedRevenue);
        Assert.Equal(80m, last.WeekBeforeValidatedRevenue);
        Assert.Equal(60m, last.YearBeforeValidatedRevenue);

        // Un jour sans recette validee est un trou, pas un zero.
        Assert.Null(dashboard.GroupSeries.First().ValidatedRevenue);

        var sparkline = Assert.Single(dashboard.Units).Sparkline;
        Assert.Equal(30, sparkline.Count);
        Assert.Equal(50m, sparkline.Last().OccupancyRatePercent);
        Assert.Equal(0m, sparkline.First().OccupancyRatePercent);
    }

    [Fact]
    public void Unit_detail_reads_the_day_and_thirty_days_of_series()
    {
        var recent = Facts(
            rooms: [Room("H1", Room1), Room("H1", Room2), Room("H1", Room3)],
            stays: [Stay("H1", Room1, Date, Date.AddDays(1))],
            revenues: [Validated("H1", Date, 120m, 30m)]);

        var detail = new DirectionalDashboardCalculator().CalculateUnitDetail(
            Date,
            Today,
            Unit("H1"),
            recent,
            [Entry("H1", Date, 150m, DailyRevenueStatus.Validated)],
            rejectionReason: "ignoree hors rejet",
            [new DirectionalCategoryAmount("ROOMS", "Hébergement", 120m), new DirectionalCategoryAmount("FOOD", "Restauration", 30m)]);

        Assert.Equal(DirectionalEntryState.Validated, detail.EntryState);
        Assert.Equal(150m, detail.EntryTotal);
        Assert.Null(detail.RejectionReason);
        Assert.Equal(2, detail.Categories.Count);
        Assert.Equal(33.33m, detail.OccupancyRatePercent);
        Assert.Equal(120m, detail.Adr);
        Assert.Equal(40m, detail.RevPar);
        Assert.Equal(30, detail.Series.Count);
        Assert.Equal(150m, detail.Series.Last().ValidatedRevenue);
    }

    // ------------------------------------------------------------------ Droits

    [Fact]
    public void Cash_in_and_dso_are_withheld_without_treasury_and_receivables_read()
    {
        var recent = Facts(
            revenues: [Validated("H1", Date, 100m, 0m)],
            receipts: [new KpiReceiptFact("H1", Date, 300m, ReceiptStatus.Confirmed)],
            invoices: [new KpiInvoiceFact("H1", "C1", Date.AddDays(-5), 500m, InvoiceStatus.Issued)]);

        var dashboard = new PilotageFigureAccess(CanReadTreasury: false, CanReadReceivables: false)
            .Apply(Calculate(recent, KpiFactSet.Empty, [Unit("H1")]));

        var cashIn = Tile(dashboard, DirectionalTileCodes.CashIn);
        Assert.True(cashIn.Withheld);
        Assert.Null(cashIn.Value);
        Assert.Null(cashIn.ComparisonValue);

        var dso = Tile(dashboard, DirectionalTileCodes.Dso);
        Assert.True(dso.Withheld);
        Assert.Null(dso.Value);

        Assert.False(Tile(dashboard, DirectionalTileCodes.Revenue).Withheld);
        Assert.Equal(100m, Tile(dashboard, DirectionalTileCodes.Revenue).Value);
    }

    // ------------------------------------------------------------------ Taux d'encaissement

    [Fact]
    public void Collection_rate_is_confirmed_receipts_over_validated_revenue_of_the_same_window()
    {
        var recent = Facts(
            revenues: [Validated("H1", Date, 800m, 200m), Validated("H1", Date.AddDays(-7), 500m, 0m), Validated("H2", Date, 1000m, 0m)],
            receipts:
            [
                new KpiReceiptFact("H1", Date, 900m, ReceiptStatus.Confirmed),
                new KpiReceiptFact("H1", Date, 5000m, ReceiptStatus.Draft),
                new KpiReceiptFact("H1", Date.AddDays(-7), 500m, ReceiptStatus.Confirmed),
                new KpiReceiptFact("H2", Date, 400m, ReceiptStatus.Confirmed)
            ]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1"), Unit("H2")]);

        // Perimetre : 1 300 encaisses pour 2 000 de CA valide ; J-7 : 500 pour 500.
        var rate = dashboard.CollectionRate!;
        Assert.Equal(65m, rate.Value);
        Assert.Equal(1300m, rate.Numerator);
        Assert.Equal(2000m, rate.Denominator);
        Assert.Equal(100m, rate.ComparisonValue);
        Assert.Null(rate.PreviousYearValue);

        var h1 = Assert.Single(dashboard.Units, row => row.HotelUnitCode == "H1");
        Assert.Equal(900m, h1.ConfirmedReceipts);
        Assert.Equal(90m, h1.CollectionRatePercent);
        var h2 = Assert.Single(dashboard.Units, row => row.HotelUnitCode == "H2");
        Assert.Equal(40m, h2.CollectionRatePercent);

        // Ecart > 25 % : H2 (60 %) et le perimetre (35 %) ; H1 (10 %) non.
        var gaps = dashboard.Alerts.Where(alert => alert.Type == DirectionalAlertType.CollectionGap).ToArray();
        Assert.Equal(2, gaps.Length);
        Assert.Contains(gaps, alert => alert.HotelUnitCode == "H2" && alert.VariancePercent == 60m);
        Assert.Contains(gaps, alert => alert.HotelUnitCode is null && alert.VariancePercent == 35m);
    }

    [Fact]
    public void Without_validated_revenue_the_collection_rate_is_missing_and_raises_no_alert()
    {
        var recent = Facts(receipts: [new KpiReceiptFact("H1", Date, 900m, ReceiptStatus.Confirmed)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")]);

        Assert.Null(dashboard.CollectionRate!.Value);
        Assert.NotEmpty(dashboard.CollectionRate.Notes);
        Assert.Null(Assert.Single(dashboard.Units).CollectionRatePercent);
        Assert.DoesNotContain(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.CollectionGap);
    }

    [Theory]
    [InlineData(75, false)]
    [InlineData(74.9, true)]
    [InlineData(125, false)]
    [InlineData(125.1, true)]
    [InlineData(100, false)]
    public void The_gap_alert_fires_strictly_beyond_twenty_five_percent(double rate, bool expected)
    {
        Assert.Equal(expected, CollectionRateRules.IsGapAlert((decimal)rate));
        Assert.False(CollectionRateRules.IsGapAlert(null));
    }

    [Fact]
    public void Collection_rate_and_its_alert_are_withheld_without_treasury_read()
    {
        var recent = Facts(
            revenues: [Validated("H1", Date, 1000m, 0m)],
            receipts: [new KpiReceiptFact("H1", Date, 100m, ReceiptStatus.Confirmed)]);

        var full = Calculate(recent, KpiFactSet.Empty, [Unit("H1")]);
        Assert.Contains(full.Alerts, alert => alert.Type == DirectionalAlertType.CollectionGap);

        var dashboard = new PilotageFigureAccess(CanReadTreasury: false, CanReadReceivables: true).Apply(full);

        Assert.True(dashboard.CollectionRate!.Withheld);
        Assert.Null(dashboard.CollectionRate.Value);
        Assert.Null(dashboard.CollectionRate.Numerator);
        var row = Assert.Single(dashboard.Units);
        Assert.Null(row.ConfirmedReceipts);
        Assert.Null(row.CollectionRatePercent);
        Assert.DoesNotContain(dashboard.Alerts, alert => alert.Type == DirectionalAlertType.CollectionGap);
    }

    [Fact]
    public void Budget_to_date_divides_by_the_objective_of_the_displayed_period_not_the_month()
    {
        // Mois a date au 9 decembre : objectif du mois 3 100 -> budget a date 3 100 x 9 / 31 = 900.
        var recent = Facts(
            revenues: [Validated("H1", new DateOnly(2026, 12, 1), 450m, 0m), Validated("H1", Date, 450m, 0m)],
            budget: [new KpiBudgetTargetFact("H1", 2026, 12, 3100m)]);

        var dashboard = Calculate(recent, KpiFactSet.Empty, [Unit("H1")], DirectionalPeriod.MonthToDate);

        Assert.Equal(900m, dashboard.BudgetToDate!.Target);
        Assert.Equal(900m, dashboard.BudgetToDate.Revenue);
        Assert.Equal(100m, dashboard.BudgetToDate.AchievementPercent);
        var row = Assert.Single(dashboard.Units);
        Assert.Equal(900m, row.BudgetToDateTarget);
        Assert.Equal(100m, row.BudgetToDateAchievementPercent);

        var withoutPlan = Calculate(Facts(revenues: [Validated("H1", Date, 450m, 0m)]), KpiFactSet.Empty, [Unit("H1")]);
        Assert.Null(withoutPlan.BudgetToDate!.AchievementPercent);
        Assert.Contains(PilotageBudgetToDate.NoBudget, withoutPlan.BudgetToDate.Notes);
    }

    // ------------------------------------------------------------------ Aides

    private static DirectionalDashboardResponse Calculate(
        KpiFactSet recent,
        KpiFactSet previousYear,
        IReadOnlyCollection<DirectionalUnitInfo> units,
        DirectionalPeriod period = DirectionalPeriod.Day,
        IReadOnlyCollection<DirectionalEntryFact>? entries = null)
    {
        return new DirectionalDashboardCalculator().Calculate(
            Date,
            period,
            Today,
            null,
            new DirectionalDashboardFacts(units, recent, previousYear, entries ?? [], [], []));
    }

    private static DirectionalTile Tile(DirectionalDashboardResponse dashboard, string code) =>
        Assert.Single(dashboard.Tiles, tile => tile.Code == code);

    private static DirectionalUnitInfo Unit(string code, bool isActive = true) => new(code, "Unité " + code, isActive);

    private static KpiRoomFact Room(string unit, Guid id) => new(unit, id, IsActive: true);

    private static KpiStayFact Stay(string unit, Guid room, DateOnly arrival, DateOnly departure) =>
        new(unit, room, "C1", arrival, departure, 2, 100m, BlocksInventory: true, IsCancelled: false, IsNoShow: false, DateTimeOffset.UtcNow.AddDays(-30));

    private static KpiRevenueFact Validated(string unit, DateOnly date, decimal accommodation, decimal food) =>
        new(unit, date, accommodation, food, 0m, 0m, DailyRevenueStatus.Validated);

    private static DirectionalEntryFact Entry(string unit, DateOnly date, decimal total, DailyRevenueStatus status) =>
        new(unit, date, total, status);

    private static KpiFactSet Facts(
        IReadOnlyCollection<KpiRoomFact>? rooms = null,
        IReadOnlyCollection<KpiStayFact>? stays = null,
        IReadOnlyCollection<KpiRevenueFact>? revenues = null,
        IReadOnlyCollection<KpiReceiptFact>? receipts = null,
        IReadOnlyCollection<KpiInvoiceFact>? invoices = null,
        IReadOnlyCollection<KpiBudgetTargetFact>? budget = null)
    {
        return KpiFactSet.Empty with
        {
            Units = [new KpiUnitFact("H1", "Unité H1", true), new KpiUnitFact("H2", "Unité H2", true)],
            Rooms = rooms ?? [],
            Stays = stays ?? [],
            Revenues = revenues ?? [],
            Receipts = receipts ?? [],
            Invoices = invoices ?? [],
            BudgetTargets = budget ?? []
        };
    }
}
