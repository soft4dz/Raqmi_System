using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.HumanResources;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le calculateur du tableau du PDG (module 24.2), sans base : fenetres (periode passee, en cours,
/// a venir), chaque section contre le moteur KPI, N-1 « a date », budget et temps ecoule, donnees
/// manquantes, indicateurs du groupe reserves au compte global, perimetre, classement des unites,
/// series mensuelles, les sept alertes et le retrait des chiffres non lisibles.
/// </summary>
public sealed class GroupOverviewCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly DateOnly NovemberFirst = new(2026, 11, 1);
    private static readonly DateOnly NovemberLast = new(2026, 11, 30);
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static readonly Guid Room1 = Guid.NewGuid();
    private static readonly Guid Room2 = Guid.NewGuid();
    private static readonly Guid Room3 = Guid.NewGuid();

    // ------------------------------------------------------------------ Fenetres

    [Fact]
    public void A_past_period_is_read_whole_and_compared_to_the_same_window_a_year_earlier()
    {
        var analysis = GroupOverviewWindows.Analysis(NovemberFirst, NovemberLast, Today);

        Assert.Equal(new DirectionalWindow(NovemberFirst, NovemberLast), analysis);
        Assert.Equal(new DirectionalWindow(new DateOnly(2025, 11, 1), new DateOnly(2025, 11, 30)), GroupOverviewWindows.PreviousYear(analysis));
        Assert.Equal(new DirectionalWindow(NovemberFirst, NovemberLast), GroupOverviewWindows.BudgetBase(analysis));
    }

    [Fact]
    public void A_period_in_progress_stops_the_day_before_and_compares_to_the_same_days_of_n_minus_1()
    {
        var analysis = GroupOverviewWindows.Analysis(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), Today);

        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 9)), analysis);
        Assert.Equal(new DirectionalWindow(new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 9)), GroupOverviewWindows.PreviousYear(analysis));
        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), GroupOverviewWindows.BudgetBase(analysis));
    }

    [Fact]
    public void A_period_starting_today_is_read_on_its_first_day()
    {
        var analysis = GroupOverviewWindows.Analysis(Today, Today.AddDays(5), Today);

        Assert.Equal(new DirectionalWindow(Today, Today), analysis);
    }

    [Fact]
    public void The_response_states_the_analysis_window_and_the_elapsed_share_of_the_budget_months()
    {
        var overview = Calculate(Facts(), [Unit("H1")], new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        Assert.True(overview.InProgress);
        Assert.Equal(new DateOnly(2026, 12, 9), overview.AnalysisTo);
        Assert.Equal(new DateOnly(2025, 12, 1), overview.PreviousYearFrom);
        Assert.Equal(new DateOnly(2025, 12, 9), overview.PreviousYearTo);
        Assert.Equal(9, overview.Budget.ElapsedDays);
        Assert.Equal(31, overview.Budget.BudgetDays);
        Assert.Equal(29.03m, overview.Budget.ElapsedSharePercent);
    }

    // ------------------------------------------------------------------ Activite et CA

    [Fact]
    public void Activity_section_reads_validated_revenue_by_category_against_n_minus_1_and_budget()
    {
        var current = Facts(
            revenues:
            [
                Validated("H1", NovemberFirst, 600m, 200m, 100m, 100m),
                new KpiRevenueFact("H1", NovemberFirst.AddDays(1), 5000m, 0m, 0m, 0m, DailyRevenueStatus.Submitted)
            ],
            budget: [new KpiBudgetTargetFact("H1", 2026, 11, 2000m), new KpiBudgetTargetFact("H1", 2026, 12, 9999m)]);
        var previous = Facts(revenues: [Validated("H1", new DateOnly(2025, 11, 3), 400m, 100m, 0m, 0m)]);

        var overview = Calculate(
            current,
            [Unit("H1")],
            previousYear: previous,
            submitted: [new GroupRevenueFact("H1", NovemberFirst.AddDays(1), 5000m, DailyRevenueStatus.Submitted, NowUtc.AddDays(-1))]);

        var revenue = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal);
        Assert.Equal(1000m, revenue.Value);
        Assert.Equal(500m, revenue.PreviousYearValue);
        Assert.Equal(100m, revenue.PreviousYearVariancePercent);
        Assert.Equal(2000m, revenue.BudgetTarget);
        Assert.Equal(50m, revenue.BudgetAchievementPercent);
        Assert.Equal(KpiPolarity.HigherIsBetter, revenue.Polarity);

        var lodging = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueAccommodation);
        Assert.Equal(600m, lodging.Value);
        Assert.Equal(60m, lodging.SharePercent);
        Assert.Equal(400m, lodging.PreviousYearValue);
        Assert.Equal(20m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueFood).SharePercent);
        Assert.Equal(10m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueBeverage).SharePercent);
        Assert.Equal(10m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueOther).SharePercent);

        Assert.Equal(5000m, Indicator(overview, GroupSectionCodes.Activity, GroupOverviewCalculator.SubmittedRevenueCode).Value);

        Assert.Equal(4, overview.Charts.Categories.Count);
        Assert.Equal(600m, overview.Charts.Categories.First().Amount);
    }

    [Fact]
    public void Without_validated_revenue_the_figures_are_missing_data_never_zero()
    {
        var overview = Calculate(
            Facts(revenues: [new KpiRevenueFact("H1", NovemberFirst, 900m, 0m, 0m, 0m, DailyRevenueStatus.Draft)]),
            [Unit("H1")]);

        var revenue = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal);
        Assert.Null(revenue.Value);
        Assert.Equal(KpiQuality.MissingData, revenue.Quality);
        Assert.NotEmpty(revenue.Notes);
        Assert.Null(revenue.BudgetTarget);

        var category = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueFood);
        Assert.Null(category.Value);
        Assert.Null(category.SharePercent);

        Assert.Null(Assert.Single(overview.Units).ValidatedRevenue);
    }

    [Fact]
    public void Revenue_is_partial_when_unit_days_have_no_validated_revenue()
    {
        var overview = Calculate(Facts(revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m)]), [Unit("H1")]);

        var revenue = Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal);
        Assert.Equal(KpiQuality.Partial, revenue.Quality);
        Assert.Contains(revenue.Notes, note => note.Contains("29 journée(s)", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Hebergement

    [Fact]
    public void Lodging_section_returns_exactly_the_kpi_engine_measures()
    {
        var current = Facts(
            rooms: [Room("H1", Room1), Room("H1", Room2)],
            stays:
            [
                Stay("H1", Room1, NovemberFirst, NovemberFirst.AddDays(3)),
                Stay("H1", Room2, NovemberFirst.AddDays(5), NovemberFirst.AddDays(6)),
                Stay("H1", Room2, NovemberFirst.AddDays(10), NovemberFirst.AddDays(12), cancelled: true),
                Stay("H1", Room1, NovemberFirst.AddDays(15), NovemberFirst.AddDays(16), noShow: true)
            ],
            revenues: [Validated("H1", NovemberFirst, 800m, 100m, 0m, 0m)]);

        var overview = Calculate(current, [Unit("H1")]);

        var engine = new LodgingKpiCalculator()
            .Compute(KpiPeriod.Create(NovemberFirst, NovemberLast), null, current)
            .ToDictionary(measure => measure.Code);

        foreach (var code in new[]
        {
            KpiCodes.OccupancyRate, KpiCodes.Adr, KpiCodes.RevPar, KpiCodes.TRevPar, KpiCodes.RoomsSold,
            KpiCodes.Alos, KpiCodes.CancellationRate, KpiCodes.NoShowRate
        })
        {
            Assert.Equal(engine[code].Value, Indicator(overview, GroupSectionCodes.Lodging, code).Value);
        }

        Assert.Equal(4m, Indicator(overview, GroupSectionCodes.Lodging, KpiCodes.RoomsSold).Value);
        Assert.Equal(25m, Indicator(overview, GroupSectionCodes.Lodging, KpiCodes.CancellationRate).Value);
        Assert.Equal(200m, Indicator(overview, GroupSectionCodes.Lodging, KpiCodes.Adr).Value);
    }

    [Fact]
    public void Revenues_outside_the_window_never_feed_the_lodging_ratios()
    {
        // Le moteur additionne les recettes qu'on lui donne : une recette de decembre chargee par
        // erreur ne doit pas gonfler l'ADR de novembre.
        var current = Facts(
            rooms: [Room("H1", Room1)],
            stays: [Stay("H1", Room1, NovemberFirst, NovemberFirst.AddDays(1))],
            revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m), Validated("H1", new DateOnly(2026, 12, 2), 9000m, 0m, 0m, 0m)]);

        var overview = Calculate(current, [Unit("H1")]);

        Assert.Equal(100m, Indicator(overview, GroupSectionCodes.Lodging, KpiCodes.Adr).Value);
        Assert.Equal(100m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);
    }

    // ------------------------------------------------------------------ Tresorerie, rentabilite, RH, clients

    [Fact]
    public void A_global_reading_computes_cash_out_net_flow_committed_outflows_receivables_and_dso()
    {
        var current = Facts(
            revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m)],
            receipts: [new KpiReceiptFact("H1", NovemberFirst, 3000m, ReceiptStatus.Confirmed)],
            invoices:
            [
                new KpiInvoiceFact("H1", "C1", NovemberLast.AddDays(-100), 700m, InvoiceStatus.Issued),
                new KpiInvoiceFact("H1", "C1", NovemberLast.AddDays(-10), 300m, InvoiceStatus.Issued)
            ],
            paymentOrders:
            [
                new KpiPaymentOrderFact(NovemberFirst, NovemberFirst, NovemberFirst.AddDays(2), 1200m, PaymentOrderStatus.Paid),
                new KpiPaymentOrderFact(Today, Today.AddDays(20), null, 5000m, PaymentOrderStatus.Approved)
            ]);

        var overview = Calculate(current, [Unit("H1")]);

        Assert.Equal(3000m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CashIn).Value);
        Assert.Equal(1200m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CashOut).Value);
        Assert.Equal(1800m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.OperatingCashFlow).Value);
        Assert.Equal(0m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CommittedOutflow7D).Value);
        Assert.Equal(5000m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CommittedOutflow30D).Value);
        Assert.Null(Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CommittedOutflow30D).PreviousYearValue);
        Assert.Equal(1000m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.ReceivablesTotal).Value);
        Assert.Equal(700m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.ReceivablesOver90).Value);
        Assert.Equal(100m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.Dso).Value);
    }

    [Fact]
    public void A_restricted_reading_never_shows_group_only_indicators()
    {
        var current = Facts(
            paymentOrders: [new KpiPaymentOrderFact(NovemberFirst, NovemberFirst, NovemberFirst, 1200m, PaymentOrderStatus.Paid)],
            accountRules: [new KpiAccountRuleFact("7", KpiAccountGroup.Revenue)],
            ledger: [new KpiLedgerFact("706", NovemberFirst, 0m, 5000m)]);

        var overview = Calculate(current, [Unit("H1")], isGroupWide: false);

        foreach (var (section, code) in new[]
        {
            (GroupSectionCodes.Cash, KpiCodes.CashOut),
            (GroupSectionCodes.Cash, KpiCodes.OperatingCashFlow),
            (GroupSectionCodes.Cash, KpiCodes.CommittedOutflow30D),
            (GroupSectionCodes.Profitability, KpiCodes.GrossOperatingProfit),
            (GroupSectionCodes.Profitability, KpiCodes.Ebitda)
        })
        {
            var indicator = Indicator(overview, section, code);
            Assert.Null(indicator.Value);
            Assert.Equal(KpiQuality.NotApplicable, indicator.Quality);
            Assert.Contains(indicator.Notes, note => note.Contains("groupe uniquement", StringComparison.Ordinal));
        }

        Assert.False(overview.IsGroupWide);
    }

    [Fact]
    public void Profitability_is_missing_data_with_the_engine_reason_until_the_account_mapping_exists()
    {
        var overview = Calculate(Facts(revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m)]), [Unit("H1")]);

        var gop = Indicator(overview, GroupSectionCodes.Profitability, KpiCodes.GrossOperatingProfit);
        Assert.Null(gop.Value);
        Assert.Equal(KpiQuality.MissingData, gop.Quality);
        Assert.Contains(gop.Notes, note => note.Contains("rattachement de comptes", StringComparison.Ordinal));
    }

    [Fact]
    public void Profitability_follows_the_account_mapping_when_configured()
    {
        var current = Facts(
            accountRules:
            [
                new KpiAccountRuleFact("7", KpiAccountGroup.Revenue),
                new KpiAccountRuleFact("60", KpiAccountGroup.DepartmentalExpense),
                new KpiAccountRuleFact("61", KpiAccountGroup.UndistributedExpense),
                new KpiAccountRuleFact("68", KpiAccountGroup.FixedCharge)
            ],
            ledger:
            [
                new KpiLedgerFact("706", NovemberFirst, 0m, 10000m),
                new KpiLedgerFact("601", NovemberFirst, 3000m, 0m),
                new KpiLedgerFact("611", NovemberFirst, 2000m, 0m),
                new KpiLedgerFact("681", NovemberFirst, 1000m, 0m),
                new KpiLedgerFact("706", new DateOnly(2026, 12, 1), 0m, 99999m)
            ]);

        var overview = Calculate(current, [Unit("H1")]);

        Assert.Equal(5000m, Indicator(overview, GroupSectionCodes.Profitability, KpiCodes.GrossOperatingProfit).Value);
        Assert.Equal(4000m, Indicator(overview, GroupSectionCodes.Profitability, KpiCodes.Ebitda).Value);
        Assert.Equal(70m, Indicator(overview, GroupSectionCodes.Profitability, KpiCodes.GrossMarginRate).Value);
        Assert.Equal(50m, Indicator(overview, GroupSectionCodes.Profitability, KpiCodes.OperatingMarginRate).Value);
    }

    [Fact]
    public void Workforce_and_guest_sections_come_from_the_engine_on_the_scope()
    {
        var employee = Guid.NewGuid();
        var current = Facts(
            revenues: [Validated("H1", NovemberFirst, 10000m, 0m, 0m, 0m)],
            payslips:
            [
                new KpiPayslipFact("H1", "ROOMS", 2026, 11, 2500m, 160m, 0m, PayslipStatus.Validated),
                new KpiPayslipFact("H2", "ROOMS", 2026, 11, 99999m, 160m, 0m, PayslipStatus.Validated)
            ],
            employees: [new KpiEmployeeFact(employee, "H1", "ROOMS", new DateOnly(2020, 1, 1), null)],
            satisfaction: [new KpiSatisfactionFact("H1", NovemberFirst, 8), new KpiSatisfactionFact("H1", NovemberFirst, 10)]);

        var overview = Calculate(current, [Unit("H1")]);

        Assert.Equal(2500m, Indicator(overview, GroupSectionCodes.Workforce, KpiCodes.PayrollCost).Value);
        Assert.Equal(25m, Indicator(overview, GroupSectionCodes.Workforce, KpiCodes.PayrollToRevenueRate).Value);
        Assert.Equal(1m, Indicator(overview, GroupSectionCodes.Workforce, KpiCodes.HeadcountAverage).Value);
        Assert.Equal(9m, Indicator(overview, GroupSectionCodes.GuestsAndFood, KpiCodes.GuestSatisfactionScore).Value);
        Assert.Equal(GroupFigureSource.Crm, Indicator(overview, GroupSectionCodes.GuestsAndFood, KpiCodes.GuestSatisfactionScore).Source);

        var foodCost = Indicator(overview, GroupSectionCodes.GuestsAndFood, KpiCodes.FoodCostRate);
        Assert.Null(foodCost.Value);
        Assert.Equal(KpiQuality.MissingData, foodCost.Quality);
    }

    // ------------------------------------------------------------------ Perimetre et unites

    [Fact]
    public void Facts_of_units_outside_the_roster_never_enter_a_total()
    {
        var current = Facts(
            revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m), Validated("H2", NovemberFirst, 77777m, 0m, 0m, 0m)],
            receipts: [new KpiReceiptFact("H2", NovemberFirst, 5555m, ReceiptStatus.Confirmed)]);

        var overview = Calculate(current, [Unit("H1")], isGroupWide: false);

        Assert.Equal(100m, Indicator(overview, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);
        Assert.Equal(0m, Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CashIn).Value);
        Assert.Equal("H1", Assert.Single(overview.Units).HotelUnitCode);
        Assert.All(overview.Charts.Months, month => Assert.True((month.ValidatedRevenue ?? 0m) < 77777m));
    }

    [Fact]
    public void Units_are_ranked_by_validated_revenue_with_share_n_minus_1_budget_and_engine_ratios()
    {
        var current = Facts(
            rooms: [Room("H1", Room1), Room("H2", Room2), Room("H2", Room3)],
            stays: [Stay("H2", Room2, NovemberFirst, NovemberFirst.AddDays(2))],
            revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m), Validated("H2", NovemberFirst, 300m, 0m, 0m, 0m)],
            receipts: [new KpiReceiptFact("H2", NovemberFirst, 250m, ReceiptStatus.Confirmed)],
            budget: [new KpiBudgetTargetFact("H2", 2026, 11, 600m)]);
        var previous = Facts(revenues: [Validated("H2", new DateOnly(2025, 11, 2), 400m, 0m, 0m, 0m)]);

        var overview = Calculate(current, [Unit("H1"), Unit("H2")], previousYear: previous);

        Assert.Equal(["H2", "H1"], overview.Units.Select(row => row.HotelUnitCode).ToArray());

        var h2 = overview.Units.First();
        Assert.Equal(300m, h2.ValidatedRevenue);
        Assert.Equal(75m, h2.GroupSharePercent);
        Assert.Equal(400m, h2.PreviousYearValidatedRevenue);
        Assert.Equal(-25m, h2.PreviousYearVariancePercent);
        Assert.Equal(600m, h2.BudgetTarget);
        Assert.Equal(50m, h2.BudgetAchievementPercent);
        Assert.Equal(250m, h2.ConfirmedReceipts);
        Assert.Equal(150m, h2.Adr);
        Assert.Equal(KpiMath.Percent(2m, 60m), h2.OccupancyRatePercent);

        var h1 = overview.Units.Last();
        Assert.Null(h1.BudgetTarget);
        Assert.Null(h1.BudgetAchievementPercent);
        Assert.Null(h1.PreviousYearVariancePercent);
    }

    [Fact]
    public void A_unit_filter_is_carried_in_the_response()
    {
        var overview = Calculate(Facts(), [Unit("H1")], isGroupWide: false, hotelUnitCode: "H1");

        Assert.Equal("H1", overview.HotelUnitCode);
        Assert.Equal(1, overview.UnitCount);
    }

    // ------------------------------------------------------------------ Graphes

    [Fact]
    public void Months_cover_the_year_with_n_minus_1_budget_and_occupancy_and_stop_the_day_before()
    {
        var year = Facts(
            rooms: [Room("H1", Room1)],
            stays: [Stay("H1", Room1, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 11))],
            revenues:
            [
                Validated("H1", new DateOnly(2026, 3, 5), 1000m, 0m, 0m, 0m),
                Validated("H1", new DateOnly(2026, 12, 9), 300m, 0m, 0m, 0m),
                Validated("H1", new DateOnly(2026, 12, 10), 8888m, 0m, 0m, 0m)
            ],
            budget: [new KpiBudgetTargetFact("H1", 2026, 12, 4000m)]);
        var previousYearSeries = Facts(revenues: [Validated("H1", new DateOnly(2025, 3, 2), 500m, 0m, 0m, 0m)]);

        var overview = Calculate(Facts(), [Unit("H1")], year: year, previousYearSeries: previousYearSeries);

        Assert.Equal(2026, overview.Charts.Year);
        Assert.Equal(12, overview.Charts.Months.Count);

        var march = overview.Charts.Months.Single(month => month.Month == 3);
        Assert.Equal(1000m, march.ValidatedRevenue);
        Assert.Equal(500m, march.PreviousYearValidatedRevenue);
        Assert.Equal(KpiMath.Percent(10m, 31m), march.OccupancyRatePercent);
        Assert.False(march.IsPartial);

        // Decembre : arrete a la veille (le 10 n'est pas compte), objectif du mois entier.
        var december = overview.Charts.Months.Single(month => month.Month == 12);
        Assert.Equal(300m, december.ValidatedRevenue);
        Assert.Equal(4000m, december.BudgetTarget);
        Assert.True(december.IsPartial);

        // Un mois sans recette validee : un trou, pas un zero.
        Assert.Null(overview.Charts.Months.Single(month => month.Month == 6).ValidatedRevenue);
    }

    // ------------------------------------------------------------------ Alertes

    [Fact]
    public void Unclosed_days_and_submissions_older_than_48_hours_are_alerts()
    {
        var overview = Calculate(
            Facts(),
            [Unit("H1"), Unit("H2")],
            submitted:
            [
                new GroupRevenueFact("H1", NovemberFirst, 400m, DailyRevenueStatus.Submitted, NowUtc.AddHours(-49)),
                new GroupRevenueFact("H2", NovemberFirst, 400m, DailyRevenueStatus.Submitted, NowUtc.AddHours(-48))
            ],
            closedDays: [.. Enumerable.Range(0, 29).Select(offset => new GroupClosedDayFact("H1", NovemberFirst.AddDays(offset), ClosingStatus.Closed))]);

        var unclosed = overview.Alerts.Where(alert => alert.Type == GroupOverviewAlertType.UnclosedDays).ToArray();
        Assert.Equal(1, Assert.Single(unclosed, alert => alert.HotelUnitCode == "H1").Count);
        Assert.Equal(30, Assert.Single(unclosed, alert => alert.HotelUnitCode == "H2").Count);

        var pending = Assert.Single(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.PendingValidation);
        Assert.Equal("H1", pending.HotelUnitCode);
        Assert.Equal(GroupAlertSeverity.Info, pending.Severity);
    }

    [Fact]
    public void Invoices_older_than_60_days_and_a_dso_above_threshold_are_alerts()
    {
        var current = Facts(invoices: [new KpiInvoiceFact("H1", "C1", NovemberLast.AddDays(-75), 900m, InvoiceStatus.Issued)]);

        var overview = Calculate(current, [Unit("H1")]);

        var overdue = Assert.Single(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.OverdueInvoices);
        Assert.Equal(900m, overdue.Value);

        var dso = Assert.Single(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.DsoAboveThreshold);
        Assert.Equal(75m, dso.Value);
        Assert.Null(dso.HotelUnitCode);

        var quiet = Calculate(current, [Unit("H1")], dsoThreshold: 90m);
        Assert.DoesNotContain(quiet.Alerts, alert => alert.Type == GroupOverviewAlertType.DsoAboveThreshold);
    }

    [Fact]
    public void Budget_behind_the_elapsed_time_by_more_than_ten_points_is_an_alert()
    {
        // Decembre au 10 : 9 jours sur 31 ecoules (29,03 %). H1 a 10 % (retard), H2 a 25 % (dans la marge).
        var current = Facts(
            revenues: [Validated("H1", new DateOnly(2026, 12, 2), 100m, 0m, 0m, 0m), Validated("H2", new DateOnly(2026, 12, 2), 250m, 0m, 0m, 0m)],
            budget: [new KpiBudgetTargetFact("H1", 2026, 12, 1000m), new KpiBudgetTargetFact("H2", 2026, 12, 1000m)]);

        var overview = Calculate(current, [Unit("H1"), Unit("H2")], new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        var alerts = overview.Alerts.Where(alert => alert.Type == GroupOverviewAlertType.BudgetBehind).ToArray();
        Assert.Contains(alerts, alert => alert.HotelUnitCode == "H1" && alert.Value == 10m);
        Assert.DoesNotContain(alerts, alert => alert.HotelUnitCode == "H2");

        // Le groupe : 350 sur 2 000 = 17,5 %, plus de 10 points sous 29,03 %.
        Assert.Contains(alerts, alert => alert.HotelUnitCode is null && alert.Value == 17.5m);
    }

    [Fact]
    public void A_revenue_decline_of_more_than_15_percent_against_n_minus_1_is_an_alert()
    {
        var current = Facts(revenues: [Validated("H1", NovemberFirst, 80m, 0m, 0m, 0m), Validated("H2", NovemberFirst, 90m, 0m, 0m, 0m)]);
        var previous = Facts(revenues: [Validated("H1", new DateOnly(2025, 11, 1), 100m, 0m, 0m, 0m), Validated("H2", new DateOnly(2025, 11, 1), 100m, 0m, 0m, 0m)]);

        var overview = Calculate(current, [Unit("H1"), Unit("H2")], previousYear: previous);

        var decline = Assert.Single(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.RevenueDecline);
        Assert.Equal("H1", decline.HotelUnitCode);
        Assert.Equal(-20m, decline.Value);
    }

    [Fact]
    public void Committed_outflows_above_expected_inflows_are_a_group_alert_only()
    {
        // 3 000 encaisses en 30 jours : 3 000 attendus sur 30 jours ; 5 000 engages a 20 jours.
        var current = Facts(
            receipts: [new KpiReceiptFact("H1", NovemberFirst, 3000m, ReceiptStatus.Confirmed)],
            paymentOrders: [new KpiPaymentOrderFact(Today, Today.AddDays(20), null, 5000m, PaymentOrderStatus.Approved)]);

        var global = Calculate(current, [Unit("H1")]);
        var alert = Assert.Single(global.Alerts, item => item.Type == GroupOverviewAlertType.CommittedOutflowAboveInflow);
        Assert.Equal(2000m, alert.Value);

        var restricted = Calculate(current, [Unit("H1")], isGroupWide: false);
        Assert.DoesNotContain(restricted.Alerts, item => item.Type == GroupOverviewAlertType.CommittedOutflowAboveInflow);
    }

    [Fact]
    public void Collection_rate_is_a_cash_indicator_a_unit_column_and_a_gap_alert()
    {
        var current = Facts(
            revenues: [Validated("H1", NovemberFirst, 1000m, 0m, 0m, 0m), Validated("H2", NovemberFirst, 1000m, 0m, 0m, 0m)],
            receipts:
            [
                new KpiReceiptFact("H1", NovemberFirst, 950m, ReceiptStatus.Confirmed),
                new KpiReceiptFact("H2", NovemberFirst, 300m, ReceiptStatus.Confirmed),
                new KpiReceiptFact("H2", NovemberFirst, 9000m, ReceiptStatus.Draft)
            ],
            budget: [new KpiBudgetTargetFact("H1", 2026, 11, 3000m), new KpiBudgetTargetFact("H2", 2026, 11, 3000m)]);

        var overview = Calculate(current, [Unit("H1"), Unit("H2")]);

        var rate = Indicator(overview, GroupSectionCodes.Cash, KpiCodes.CollectionRate);
        Assert.Equal(62.5m, rate.Value);
        Assert.Equal(GroupFigureSource.Treasury, rate.Source);

        Assert.Equal(95m, Assert.Single(overview.Units, row => row.HotelUnitCode == "H1").CollectionRatePercent);
        Assert.Equal(30m, Assert.Single(overview.Units, row => row.HotelUnitCode == "H2").CollectionRatePercent);

        var gaps = overview.Alerts.Where(alert => alert.Type == GroupOverviewAlertType.CollectionGap).ToArray();
        Assert.Equal(2, gaps.Length);
        Assert.Contains(gaps, alert => alert.HotelUnitCode == "H2" && alert.Value == 70m);
        Assert.Contains(gaps, alert => alert.HotelUnitCode is null && alert.Value == 37.5m);

        // Novembre entier : budget a date = objectif du mois (6 000) ; 2 000 realises.
        Assert.Equal(6000m, overview.BudgetToDate!.Target);
        Assert.Equal(33.33m, overview.BudgetToDate.AchievementPercent);

        var restricted = new PilotageFigureAccess(false, true).Apply(overview);
        Assert.True(Indicator(restricted, GroupSectionCodes.Cash, KpiCodes.CollectionRate).Withheld);
        Assert.All(restricted.Units, row => Assert.Null(row.CollectionRatePercent));
        Assert.DoesNotContain(restricted.Alerts, alert => alert.Type == GroupOverviewAlertType.CollectionGap);
    }

    // ------------------------------------------------------------------ Droits

    [Fact]
    public void Figures_of_unreadable_modules_are_withheld_and_their_sections_hidden()
    {
        var current = Facts(
            revenues: [Validated("H1", NovemberFirst, 100m, 0m, 0m, 0m)],
            receipts: [new KpiReceiptFact("H1", NovemberFirst, 3000m, ReceiptStatus.Confirmed)],
            invoices: [new KpiInvoiceFact("H1", "C1", NovemberLast.AddDays(-75), 900m, InvoiceStatus.Issued)],
            paymentOrders: [new KpiPaymentOrderFact(Today, Today.AddDays(20), null, 50000m, PaymentOrderStatus.Approved)]);

        var overview = Calculate(current, [Unit("H1")]);
        Assert.Contains(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.OverdueInvoices);
        Assert.Contains(overview.Alerts, alert => alert.Type == GroupOverviewAlertType.CommittedOutflowAboveInflow);

        var restricted = new PilotageFigureAccess(false, false, false, false, false, false).Apply(overview);

        Assert.True(Section(restricted, GroupSectionCodes.Cash).Withheld);
        Assert.True(Section(restricted, GroupSectionCodes.Profitability).Withheld);
        Assert.True(Section(restricted, GroupSectionCodes.Workforce).Withheld);
        Assert.False(Section(restricted, GroupSectionCodes.GuestsAndFood).Withheld);
        Assert.False(Section(restricted, GroupSectionCodes.Activity).Withheld);

        var cashIn = Indicator(restricted, GroupSectionCodes.Cash, KpiCodes.CashIn);
        Assert.True(cashIn.Withheld);
        Assert.Null(cashIn.Value);
        Assert.Contains(cashIn.Notes, note => note.Contains("trésorerie", StringComparison.Ordinal));

        Assert.Null(Assert.Single(restricted.Units).ConfirmedReceipts);
        Assert.DoesNotContain(restricted.Alerts, alert => alert.Type is GroupOverviewAlertType.OverdueInvoices
            or GroupOverviewAlertType.DsoAboveThreshold
            or GroupOverviewAlertType.CommittedOutflowAboveInflow);
        Assert.Equal(100m, Indicator(restricted, GroupSectionCodes.Activity, KpiCodes.RevenueTotal).Value);

        // Tresorerie lisible, creances non : la section reste, partiellement retenue.
        var treasuryOnly = new PilotageFigureAccess(true, false).Apply(overview);
        Assert.False(Section(treasuryOnly, GroupSectionCodes.Cash).Withheld);
        Assert.False(Indicator(treasuryOnly, GroupSectionCodes.Cash, KpiCodes.CashIn).Withheld);
        Assert.True(Indicator(treasuryOnly, GroupSectionCodes.Cash, KpiCodes.Dso).Withheld);
    }

    // ------------------------------------------------------------------ Aides

    private static GroupOverviewResponse Calculate(
        KpiFactSet current,
        IReadOnlyCollection<DirectionalUnitInfo> units,
        DateOnly? from = null,
        DateOnly? to = null,
        KpiFactSet? previousYear = null,
        KpiFactSet? year = null,
        KpiFactSet? previousYearSeries = null,
        IReadOnlyCollection<GroupRevenueFact>? submitted = null,
        IReadOnlyCollection<GroupClosedDayFact>? closedDays = null,
        bool isGroupWide = true,
        string? hotelUnitCode = null,
        decimal dsoThreshold = GroupOverviewCalculator.DefaultDsoThresholdDays)
    {
        return new GroupOverviewCalculator().Calculate(
            from ?? NovemberFirst,
            to ?? NovemberLast,
            Today,
            NowUtc,
            hotelUnitCode,
            new GroupOverviewFacts(
                units,
                isGroupWide,
                current,
                previousYear ?? KpiFactSet.Empty,
                year ?? KpiFactSet.Empty,
                previousYearSeries ?? KpiFactSet.Empty,
                submitted ?? [],
                closedDays ?? [],
                dsoThreshold));
    }

    private static GroupSection Section(GroupOverviewResponse overview, string code) =>
        Assert.Single(overview.Sections, section => section.Code == code);

    private static GroupIndicator Indicator(GroupOverviewResponse overview, string section, string code) =>
        Assert.Single(Section(overview, section).Indicators, indicator => indicator.Code == code);

    private static DirectionalUnitInfo Unit(string code, bool isActive = true) => new(code, "Unité " + code, isActive);

    private static KpiRoomFact Room(string unit, Guid id) => new(unit, id, IsActive: true);

    private static KpiStayFact Stay(string unit, Guid room, DateOnly arrival, DateOnly departure, bool cancelled = false, bool noShow = false) =>
        new(unit, room, "C1", arrival, departure, 2, 100m, BlocksInventory: !cancelled && !noShow, IsCancelled: cancelled, IsNoShow: noShow, DateTimeOffset.UtcNow.AddDays(-60));

    private static KpiRevenueFact Validated(string unit, DateOnly date, decimal accommodation, decimal food, decimal beverage, decimal other) =>
        new(unit, date, accommodation, food, beverage, other, DailyRevenueStatus.Validated);

    private static KpiFactSet Facts(
        IReadOnlyCollection<KpiRoomFact>? rooms = null,
        IReadOnlyCollection<KpiStayFact>? stays = null,
        IReadOnlyCollection<KpiRevenueFact>? revenues = null,
        IReadOnlyCollection<KpiReceiptFact>? receipts = null,
        IReadOnlyCollection<KpiInvoiceFact>? invoices = null,
        IReadOnlyCollection<KpiBudgetTargetFact>? budget = null,
        IReadOnlyCollection<KpiPaymentOrderFact>? paymentOrders = null,
        IReadOnlyCollection<KpiAccountRuleFact>? accountRules = null,
        IReadOnlyCollection<KpiLedgerFact>? ledger = null,
        IReadOnlyCollection<KpiPayslipFact>? payslips = null,
        IReadOnlyCollection<KpiEmployeeFact>? employees = null,
        IReadOnlyCollection<KpiSatisfactionFact>? satisfaction = null)
    {
        return KpiFactSet.Empty with
        {
            Units = [new KpiUnitFact("H1", "Unité H1", true), new KpiUnitFact("H2", "Unité H2", true)],
            Rooms = rooms ?? [],
            Stays = stays ?? [],
            Revenues = revenues ?? [],
            Receipts = receipts ?? [],
            Invoices = invoices ?? [],
            BudgetTargets = budget ?? [],
            PaymentOrders = paymentOrders ?? [],
            AccountRules = accountRules ?? [],
            LedgerLines = ledger ?? [],
            Payslips = payslips ?? [],
            Employees = employees ?? [],
            Satisfaction = satisfaction ?? []
        };
    }
}
