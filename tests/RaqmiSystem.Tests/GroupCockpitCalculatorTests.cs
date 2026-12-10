using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le cockpit du PDG (haut de l'ecran 24.2), sans base : fenetres Mois / Trimestre / Annee, les
/// quatre chiffres-cles (valeur, cible, N-1, echelle, teinte, lignes du bas), budget a date,
/// jours de tresorerie, atterrissage (deja reserve, reste a capter, rythme), carte des unites et
/// ses seuils, faits marquants et leur rang, decisions, mix segments / canaux, donnees
/// manquantes, perimetre et chiffres retenus.
/// </summary>
public sealed class GroupCockpitCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LongAgo = new(2025, 6, 1, 8, 0, 0, TimeSpan.Zero);

    private static readonly Guid Room1 = Guid.NewGuid();
    private static readonly Guid Room2 = Guid.NewGuid();

    // ------------------------------------------------------------------ Fenetres

    [Theory]
    [InlineData(CockpitPeriodKind.Month, "2026-12-01", "2026-12-31")]
    [InlineData(CockpitPeriodKind.Quarter, "2026-10-01", "2026-12-31")]
    [InlineData(CockpitPeriodKind.Year, "2026-01-01", "2026-12-31")]
    public void The_period_is_the_calendar_month_quarter_or_year_of_the_reference(CockpitPeriodKind kind, string from, string to)
    {
        var window = GroupCockpitWindows.Period(kind, new DateOnly(2026, 12, 9));

        Assert.Equal(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), window.From);
        Assert.Equal(DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture), window.To);
    }

    [Fact]
    public void Remaining_nights_run_from_today_to_the_end_and_vanish_once_the_period_is_closed()
    {
        Assert.Equal(new DirectionalWindow(Today, new DateOnly(2026, 12, 31)), GroupCockpitWindows.Remaining(new DirectionalWindow(December, new DateOnly(2026, 12, 31)), Today));
        Assert.Null(GroupCockpitWindows.Remaining(new DirectionalWindow(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), Today));
        Assert.Equal(new DirectionalWindow(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), GroupCockpitWindows.Remaining(new DirectionalWindow(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), Today));
    }

    [Fact]
    public void The_response_is_stopped_the_day_before_and_compared_to_the_same_days_a_year_earlier()
    {
        var cockpit = Calculate(Facts());

        Assert.Equal(CockpitPeriodKind.Month, cockpit.Period);
        Assert.Equal(December, cockpit.From);
        Assert.Equal(new DateOnly(2026, 12, 31), cockpit.To);
        Assert.Equal(new DateOnly(2026, 12, 9), cockpit.AnalysisTo);
        Assert.True(cockpit.InProgress);
        Assert.Equal(new DateOnly(2025, 12, 1), cockpit.PreviousYearFrom);
        Assert.Equal(new DateOnly(2025, 12, 9), cockpit.PreviousYearTo);
        Assert.Equal(["REVENUE_TOTAL", "GOPPAR", "REVPAR", "CASH_DAYS"], cockpit.Headlines.Select(headline => headline.Code));
    }

    // ------------------------------------------------------------------ Budget a date

    [Fact]
    public void The_budget_to_date_prorates_each_touched_month_by_its_elapsed_days()
    {
        IReadOnlyCollection<CockpitBudgetLineFact> lines =
        [
            new("H1", 2026, 11, RevenueCategoryCodes.Accommodation, 3000m),
            new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m),
            new("H1", 2026, 12, RevenueCategoryCodes.Food, 620m),
            new("H2", 2026, 12, RevenueCategoryCodes.Food, 9999m)
        ];
        var h1 = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "H1" };

        Assert.Equal(1080m, GroupCockpitCalculator.BudgetToDate(lines, h1, new DirectionalWindow(December, new DateOnly(2026, 12, 9)), null));
        Assert.Equal(900m, GroupCockpitCalculator.BudgetToDate(lines, h1, new DirectionalWindow(December, new DateOnly(2026, 12, 9)), RevenueCategoryCodes.Accommodation));
        Assert.Equal(1500m + 900m, GroupCockpitCalculator.BudgetToDate(lines, h1, new DirectionalWindow(new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 9)), RevenueCategoryCodes.Accommodation));
        Assert.Null(GroupCockpitCalculator.BudgetToDate(lines, h1, new DirectionalWindow(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), null));
    }

    // ------------------------------------------------------------------ Chiffres-cles

    [Fact]
    public void Revenue_card_reads_validated_revenue_against_the_budget_to_date_and_n_minus_1_with_a_common_scale()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(revenues: [Validated("H1", December, 1000m, 100m)]),
            previous: Kpi(revenues: [Validated("H1", new DateOnly(2025, 12, 2), 800m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)]));

        var revenue = Headline(cockpit, CockpitHeadlineCodes.Revenue);
        Assert.Equal(1100m, revenue.Value);
        Assert.Equal(900m, revenue.Target);
        Assert.Equal(800m, revenue.PreviousYearValue);
        Assert.Equal(22.22m, revenue.TargetGapPercent);
        Assert.Equal(37.5m, revenue.PreviousYearChangePercent);
        Assert.Equal(1265m, revenue.ScaleMax);
        Assert.Equal(CockpitTone.Good, revenue.Tone);
    }

    [Fact]
    public void A_card_below_its_budget_is_red_and_its_ticks_stay_inside_the_bar()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(revenues: [Validated("H1", December, 450m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)]));

        var revenue = Headline(cockpit, CockpitHeadlineCodes.Revenue);
        Assert.Equal(-50m, revenue.TargetGapPercent);
        Assert.Equal(CockpitTone.Bad, revenue.Tone);
        Assert.True(revenue.ScaleMax > revenue.Target);
        Assert.Null(revenue.PreviousYearValue);
    }

    [Fact]
    public void Without_revenue_or_budget_the_card_is_missing_never_zero_and_says_why()
    {
        var cockpit = Calculate(Facts());

        var revenue = Headline(cockpit, CockpitHeadlineCodes.Revenue);
        Assert.Null(revenue.Value);
        Assert.Null(revenue.Target);
        Assert.Equal(CockpitTone.Neutral, revenue.Tone);
        Assert.Equal(0m, revenue.ScaleMax);
        Assert.Contains(revenue.Notes, note => note.Contains("budget figé", StringComparison.Ordinal));
    }

    [Fact]
    public void A_unit_without_frozen_budget_is_named_in_the_revenue_card_notes()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(revenues: [Validated("H1", December, 1000m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)],
            units: [Unit("H1"), Unit("H2")]));

        Assert.Contains(Headline(cockpit, CockpitHeadlineCodes.Revenue).Notes, note => note.Contains("H2 sans budget figé", StringComparison.Ordinal));
    }

    [Fact]
    public void RevPar_card_compares_the_engine_revpar_to_the_accommodation_budget_per_available_room_night()
    {
        // Deux chambres, neuf nuits : 18 disponibles ; 3 nuits occupees.
        var cockpit = Calculate(Facts(
            current: Kpi(
                rooms: [Room("H1", Room1), Room("H1", Room2)],
                stays: [Stay("H1", Room1, December, December.AddDays(3), 300m)],
                revenues: [Validated("H1", December, 900m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m), new("H1", 2026, 12, RevenueCategoryCodes.Food, 31000m)]));

        var revPar = Headline(cockpit, CockpitHeadlineCodes.RevPar);
        Assert.Equal(50m, revPar.Value);
        Assert.Equal(50m, revPar.Target);
        Assert.Equal(0m, revPar.TargetGapPercent);
        Assert.Equal(16.67m, revPar.OccupancyRatePercent);
        Assert.Equal(300m, revPar.Adr);
        Assert.Equal(CockpitTone.Good, revPar.Tone);
    }

    [Fact]
    public void GopPar_card_reads_the_engine_gop_per_available_room_night_against_the_kpi_library_target()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                rooms: [Room("H1", Room1), Room("H1", Room2)],
                revenues: [Validated("H1", December, 900m, 0m)],
                accountRules: [new KpiAccountRuleFact("7", KpiAccountGroup.Revenue), new KpiAccountRuleFact("6", KpiAccountGroup.UndistributedExpense)],
                ledger: [new KpiLedgerFact("706", December.AddDays(2), 0m, 1800m), new KpiLedgerFact("615", December.AddDays(3), 900m, 0m)]),
            gopParTarget: 40m));

        var gopPar = Headline(cockpit, CockpitHeadlineCodes.GopPar);
        Assert.Equal(50m, gopPar.Value);
        Assert.Equal(40m, gopPar.Target);
        Assert.Equal(25m, gopPar.TargetGapPercent);
        Assert.Equal(50m, gopPar.MarginPercent);
        Assert.Equal(GroupFigureSource.Accounting, gopPar.Source);
    }

    [Fact]
    public void GopPar_is_missing_when_nothing_is_posted_in_the_window_and_without_target_there_is_no_tick()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                rooms: [Room("H1", Room1)],
                accountRules: [new KpiAccountRuleFact("7", KpiAccountGroup.Revenue)])));

        var gopPar = Headline(cockpit, CockpitHeadlineCodes.GopPar);
        Assert.Null(gopPar.Value);
        Assert.Null(gopPar.Target);
        Assert.Contains(gopPar.Notes, note => note.Contains("Aucune écriture comptabilisée", StringComparison.Ordinal));
        Assert.Contains(gopPar.Notes, note => note.Contains("Aucun objectif GOPPAR", StringComparison.Ordinal));
    }

    [Fact]
    public void Cash_days_divide_the_treasury_balance_by_the_average_daily_charges_of_ninety_days()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(invoices: [new KpiInvoiceFact("H1", "C1", December.AddDays(-20), 500m, InvoiceStatus.Issued)], revenues: [Validated("H1", December, 100m, 0m)]),
            cash: new CockpitCashFact(45000m, 90000m, 12),
            previousCash: new CockpitCashFact(60000m, 90000m, 3)));

        var cash = Headline(cockpit, CockpitHeadlineCodes.CashDays);
        Assert.Equal(45m, cash.Value);
        Assert.Equal(60m, cash.Target);
        Assert.Equal(60m, cash.PreviousYearValue);
        Assert.Equal(-25m, cash.TargetGapPercent);
        Assert.Equal(CockpitTone.Watch, cash.Tone);
        Assert.NotNull(cash.DsoDays);
        Assert.Equal(KpiUnit.Days, cash.Unit);
    }

    [Theory]
    [InlineData(0, 90000, "classe 5")]
    [InlineData(4, 0, "charge décaissable")]
    public void Cash_days_are_missing_without_treasury_lines_or_charges(int lines, int charges, string reason)
    {
        var (days, reasons) = GroupCockpitCalculator.CashDays(new CockpitCashFact(1000m, charges, lines));

        Assert.Null(days);
        Assert.Contains(reasons, note => note.Contains(reason, StringComparison.Ordinal));
    }

    [Fact]
    public void The_cash_threshold_is_configurable_and_a_cash_position_above_it_is_green()
    {
        var cockpit = Calculate(Facts(cash: new CockpitCashFact(90000m, 90000m, 1), cashTarget: 30m));

        var cash = Headline(cockpit, CockpitHeadlineCodes.CashDays);
        Assert.Equal(90m, cash.Value);
        Assert.Equal(30m, cash.Target);
        Assert.Equal(CockpitTone.Good, cash.Tone);
        Assert.Equal(103.5m, cash.ScaleMax);
    }

    [Fact]
    public void A_restricted_scope_never_sees_group_only_gop_or_cash_figures()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                accountRules: [new KpiAccountRuleFact("7", KpiAccountGroup.Revenue)],
                ledger: [new KpiLedgerFact("706", December, 0m, 5000m)]),
            draftOrders: [new CockpitPaymentOrderFact(December, "Fournisseur", 5_000_000m)],
            cash: new CockpitCashFact(45000m, 90000m, 12),
            isGroupWide: false,
            openApprovals: 3));

        Assert.False(cockpit.IsGroupWide);
        Assert.Null(Headline(cockpit, CockpitHeadlineCodes.GopPar).Value);
        Assert.Null(Headline(cockpit, CockpitHeadlineCodes.CashDays).Value);
        Assert.Contains(Headline(cockpit, CockpitHeadlineCodes.CashDays).Notes, note => note.Contains("groupe uniquement", StringComparison.Ordinal));
        Assert.DoesNotContain(cockpit.Decisions, decision => decision.Kind is CockpitDecisionKinds.PaymentOrders or CockpitDecisionKinds.Approvals);
    }

    // ------------------------------------------------------------------ Atterrissage

    [Fact]
    public void Landing_adds_realised_on_the_books_and_the_run_rate_gap_and_compares_to_the_whole_period_budget()
    {
        // Rythme : 100 par jour sur les recettes validees des 28 derniers jours ; 22 jours restants.
        var runRate = Enumerable.Range(0, 28)
            .Select(offset => Validated("H1", new DateOnly(2026, 12, 9).AddDays(-offset), 100m, 0m))
            .ToArray();

        var cockpit = Calculate(Facts(
            current: Kpi(revenues: [Validated("H1", December, 900m, 0m)]),
            runRate: runRate,
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)],
            reservations:
            [
                Booking("H1", ReservationStatus.Confirmed, new DateOnly(2026, 12, 9), 3, 150m),
                Booking("H1", ReservationStatus.Guaranteed, new DateOnly(2026, 12, 20), 2, 200m),
                Booking("H1", ReservationStatus.Option, new DateOnly(2026, 12, 22), 2, 999m),
                Booking("H1", ReservationStatus.Inquiry, new DateOnly(2026, 12, 24), 2, 999m),
                Booking("H1", ReservationStatus.Cancelled, new DateOnly(2026, 12, 26), 2, 999m, cancelledAt: NowUtc.AddDays(-1))
            ]));

        var landing = cockpit.Landing;
        Assert.Equal(900m, landing.Realised);

        // Nuits du 10 et du 11 (la nuit du 9 est passee), puis les nuits du 20 et du 21.
        Assert.Equal(700m, landing.OnTheBooks);
        Assert.Equal(4, landing.OnTheBooksRoomNights);
        Assert.Equal(22, landing.RemainingDays);
        Assert.Equal(100m, landing.RunRateDailyRevenue);
        Assert.Equal(1500m, landing.ToCapture);
        Assert.Equal(3100m, landing.Budget);
        Assert.Equal(3100m, landing.Landing);
        Assert.Equal(0m, landing.LandingGapPercent);
    }

    [Fact]
    public void The_run_rate_ignores_days_without_validated_revenue_and_to_capture_never_goes_negative()
    {
        var revenues = new[]
        {
            Validated("H1", new DateOnly(2026, 12, 9), 200m, 0m),
            Validated("H1", new DateOnly(2026, 12, 1), 100m, 0m),
            new KpiRevenueFact("H1", new DateOnly(2026, 12, 8), 9999m, 0m, 0m, 0m, DailyRevenueStatus.Submitted),
            Validated("H2", new DateOnly(2026, 12, 9), 50m, 0m),
            Validated("H1", new DateOnly(2026, 11, 1), 9999m, 0m)
        };

        Assert.Equal(200m, GroupCockpitCalculator.RunRate(revenues, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "H1", "H2" }, GroupCockpitWindows.RunRate(new DirectionalWindow(December, new DateOnly(2026, 12, 9)))));

        var cockpit = Calculate(Facts(
            runRate: [Validated("H1", new DateOnly(2026, 12, 9), 10m, 0m)],
            reservations: [Booking("H1", ReservationStatus.Confirmed, Today, 5, 1000m)]));

        Assert.Equal(5000m, cockpit.Landing.OnTheBooks);
        Assert.Equal(0m, cockpit.Landing.ToCapture);
    }

    [Fact]
    public void Pace_compares_today_on_the_books_to_what_was_booked_a_year_ago_for_the_same_nights()
    {
        var cockpit = Calculate(Facts(
            reservations:
            [
                Booking("H1", ReservationStatus.Confirmed, new DateOnly(2026, 12, 15), 2, 600m),
                // Un an plus tot : prise avant la date anniversaire, annulee APRES - elle comptait.
                Booking("H1", ReservationStatus.Cancelled, new DateOnly(2025, 12, 15), 2, 250m, createdAt: LongAgo, cancelledAt: NowUtc.AddYears(-1).AddDays(5)),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 20), 1, 500m, createdAt: LongAgo),
                // Prise APRES la date anniversaire : elle n'etait pas dans les livres.
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 22), 1, 777m, createdAt: NowUtc.AddYears(-1).AddDays(3)),
                // Annulee AVANT la date anniversaire : elle n'y etait plus.
                Booking("H1", ReservationStatus.Cancelled, new DateOnly(2025, 12, 23), 1, 888m, createdAt: LongAgo, cancelledAt: NowUtc.AddYears(-1).AddDays(-3))
            ]));

        Assert.Equal(1000m, cockpit.Landing.PreviousYearOnTheBooks);
        Assert.Equal(1200m, cockpit.Landing.OnTheBooks);
        Assert.Equal(20m, cockpit.Landing.PacePercent);
    }

    [Fact]
    public void Without_n_minus_1_bookings_pace_is_missing_and_a_closed_period_lands_on_its_realised()
    {
        var open = Calculate(Facts(reservations: [Booking("H1", ReservationStatus.Confirmed, new DateOnly(2026, 12, 15), 2, 600m)]));
        Assert.Null(open.Landing.PacePercent);
        Assert.Contains(open.Landing.Notes, note => note.Contains("rythme de réservation n'est pas comparable", StringComparison.Ordinal));

        var closed = Calculate(
            Facts(current: Kpi(revenues: [Validated("H1", new DateOnly(2026, 11, 3), 2000m, 0m)])),
            reference: new DateOnly(2026, 11, 15));

        Assert.False(closed.InProgress);
        Assert.Equal(2000m, closed.Landing.Landing);
        Assert.Equal(0m, closed.Landing.OnTheBooks);
        Assert.Equal(0m, closed.Landing.ToCapture);
        Assert.Equal(0, closed.Landing.RemainingDays);
        Assert.Null(closed.Landing.PacePercent);
    }

    [Fact]
    public void Quarter_landing_uses_the_budget_of_the_three_whole_months()
    {
        var cockpit = Calculate(
            Facts(budget:
            [
                new("H1", 2026, 10, RevenueCategoryCodes.Accommodation, 1000m),
                new("H1", 2026, 11, RevenueCategoryCodes.Accommodation, 1000m),
                new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 1000m),
                new("H1", 2026, 9, RevenueCategoryCodes.Accommodation, 5000m)
            ]),
            kind: CockpitPeriodKind.Quarter);

        Assert.Equal(new DateOnly(2026, 10, 1), cockpit.From);
        Assert.Equal(3000m, cockpit.Landing.Budget);
    }

    // ------------------------------------------------------------------ Carte des unites

    [Theory]
    [InlineData(4, CockpitTone.Good)]
    [InlineData(0, CockpitTone.Good)]
    [InlineData(-0.01, CockpitTone.Watch)]
    [InlineData(-10, CockpitTone.Watch)]
    [InlineData(-10.01, CockpitTone.Bad)]
    public void Heatmap_tones_follow_the_documented_thresholds(double gap, CockpitTone tone)
    {
        Assert.Equal(tone, GroupCockpitCalculator.HeatTone((decimal)gap));
    }

    [Fact]
    public void Heatmap_rows_show_budget_gaps_unit_dso_unclosed_days_and_an_unattributable_gop()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                revenues: [Validated("H1", December, 1040m, 0m), Validated("H2", December, 700m, 0m)],
                invoices: [new KpiInvoiceFact("H2", "C1", new DateOnly(2026, 8, 1), 9000m, InvoiceStatus.Issued), new KpiInvoiceFact("H2", "C1", December.AddDays(1), 300m, InvoiceStatus.Issued)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m), new("H2", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)],
            closed: Enumerable.Range(0, 9).Select(day => new GroupClosedDayFact("H1", December.AddDays(day), ClosingStatus.Closed)).ToArray(),
            units: [Unit("H1"), Unit("H2")]));

        var h1 = Assert.Single(cockpit.Heatmap, row => row.HotelUnitCode == "H1");
        Assert.Equal("+16 %", h1.Revenue.Text);
        Assert.Equal(CockpitTone.Good, h1.Revenue.Tone);
        Assert.Equal("ok", h1.Entry.Text);
        Assert.Equal(CockpitTone.Good, h1.Entry.Tone);
        Assert.Equal("—", h1.Gop.Text);
        Assert.Contains("Non attribuable", h1.Gop.Tooltip, StringComparison.Ordinal);

        var h2 = Assert.Single(cockpit.Heatmap, row => row.HotelUnitCode == "H2");
        Assert.Equal("−22 %", h2.Revenue.Text);
        Assert.Equal(CockpitTone.Bad, h2.Revenue.Tone);
        Assert.Equal("9 j", h2.Entry.Text);
        Assert.Equal(CockpitTone.Bad, h2.Entry.Tone);
        Assert.NotNull(h2.Cash.Value);
        Assert.EndsWith(" j", h2.Cash.Text, StringComparison.Ordinal);
        Assert.Contains("DSO de l'unité", h2.Cash.Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void Dso_and_entry_cells_turn_amber_then_red_past_their_thresholds()
    {
        var cockpit = Calculate(Facts(
            closed: Enumerable.Range(0, 8).Select(day => new GroupClosedDayFact("H1", December.AddDays(day), ClosingStatus.Closed)).ToArray()));

        var entry = Assert.Single(cockpit.Heatmap).Entry;
        Assert.Equal("1 j", entry.Text);
        Assert.Equal(CockpitTone.Watch, entry.Tone);
    }

    // ------------------------------------------------------------------ Mix

    [Fact]
    public void Mix_splits_realised_room_nights_by_segment_and_channel_and_flags_ota_against_n_minus_1()
    {
        var cockpit = Calculate(Facts(
            reservations:
            [
                Booking("H1", ReservationStatus.CheckedOut, December, 3, 100m, segment: "LEISURE", channel: "BOOKING"),
                Booking("H1", ReservationStatus.Confirmed, December.AddDays(3), 1, 200m, segment: "CORPORATE", channel: "DIRECT"),
                Booking("H1", ReservationStatus.Cancelled, December.AddDays(4), 4, 999m, segment: "LEISURE", channel: "OTA-EXP", cancelledAt: NowUtc.AddDays(-20)),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 1), 1, 100m, segment: "LEISURE", channel: "OTA", createdAt: LongAgo),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 2), 3, 100m, segment: null, channel: null, createdAt: LongAgo)
            ]));

        var mix = cockpit.Mix;
        Assert.Equal(4, mix.RoomNights);
        Assert.Equal(4, mix.PreviousYearRoomNights);
        Assert.Equal(75m, mix.OtaSharePercent);
        Assert.Equal(25m, mix.PreviousYearOtaSharePercent);
        Assert.Equal(50m, mix.OtaShareChangePoints);

        var booking = Assert.Single(mix.Channels, row => row.Code == "BOOKING");
        Assert.True(booking.IsOta);
        Assert.Equal(3, booking.RoomNights);
        Assert.Equal(300m, booking.RoomRevenue);
        Assert.Equal(75m, booking.SharePercent);
        Assert.Equal(60m, booking.RevenueSharePercent);
        Assert.Equal(0m, booking.PreviousYearSharePercent);
        Assert.Equal(75m, booking.ShareChangePoints);
        Assert.False(Assert.Single(mix.Channels, row => row.Code == "DIRECT").IsOta);

        var leisure = Assert.Single(mix.Segments, row => row.Code == "LEISURE");
        Assert.Equal(75m, leisure.SharePercent);
        Assert.Equal(25m, leisure.PreviousYearSharePercent);
        Assert.Equal(50m, leisure.ShareChangePoints);
        Assert.False(leisure.IsOta);
    }

    [Theory]
    [InlineData("OTA", true)]
    [InlineData("ota-booking", true)]
    [InlineData("EXPEDIA", true)]
    [InlineData("WEB-AIRBNB", true)]
    [InlineData("DIRECT", false)]
    [InlineData(null, false)]
    public void Ota_channels_are_recognised_by_code(string? code, bool expected)
    {
        Assert.Equal(expected, GroupCockpitCalculator.IsOta(code));
    }

    // ------------------------------------------------------------------ Faits marquants

    [Fact]
    public void Highlights_name_the_unit_and_the_figures_and_are_ranked_by_severity_then_rule()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                rooms: [Room("H1", Room1), Room("H2", Room2)],
                stays: [Stay("H2", Room2, December, December.AddDays(2), 350m)],
                revenues: [Validated("H1", December, 1000m, 0m), Validated("H2", December, 500m, 0m)],
                invoices: [new KpiInvoiceFact("H2", "C1", new DateOnly(2026, 6, 1), 12000m, InvoiceStatus.Issued), new KpiInvoiceFact("H2", "C1", December.AddDays(1), 100m, InvoiceStatus.Issued)]),
            previous: Kpi(
                rooms: [Room("H2", Room2)],
                stays: [Stay("H2", Room2, new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 3), 250m)],
                revenues: [Validated("H2", new DateOnly(2025, 12, 1), 500m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m), new("H2", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)],
            reservations:
            [
                Booking("H1", ReservationStatus.CheckedOut, December, 2, 100m, channel: "BOOKING"),
                Booking("H1", ReservationStatus.CheckedOut, December.AddDays(2), 2, 100m, channel: "DIRECT"),
                Booking("H1", ReservationStatus.Confirmed, new DateOnly(2026, 12, 20), 1, 100m),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 2), 2, 100m, createdAt: LongAgo, channel: "DIRECT")
            ],
            units: [Unit("H1"), Unit("H2")]));

        var rules = cockpit.Highlights.Select(highlight => highlight.Rule).ToArray();
        Assert.InRange(rules.Length, 3, GroupCockpitCalculator.MaxHighlights);
        Assert.Equal(rules.Length, rules.Distinct().Count());

        var severities = cockpit.Highlights.Select(highlight => (int)highlight.Severity).ToArray();
        Assert.Equal(severities.OrderByDescending(value => value), severities);

        var gap = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.UnitBudgetGap);
        Assert.Equal("H2", gap.HotelUnitCode);
        Assert.Equal(CockpitSeverity.Critical, gap.Severity);
        Assert.Contains("H2 : CA à −44 % du budget à date", gap.Text, StringComparison.Ordinal);
        Assert.Contains("ADR 250 (0 % vs 2025)", gap.Text, StringComparison.Ordinal);

        var receivables = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.Receivables);
        Assert.Equal("H2", receivables.HotelUnitCode);
        Assert.Equal(GroupFigureSource.Receivables, receivables.Source);
        Assert.Contains("créances de plus de 90 jours", receivables.Text, StringComparison.Ordinal);

        var ota = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.OtaShift);
        Assert.Contains("Part OTA des nuitées : 50 %", ota.Text, StringComparison.Ordinal);
        Assert.Contains("+50 pts vs 2025", ota.Text, StringComparison.Ordinal);
        Assert.Equal(CockpitSeverity.Attention, ota.Severity);

        var landing = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.LandingRisk);
        Assert.Contains("Atterrissage probable", landing.Text, StringComparison.Ordinal);
        Assert.Contains("vs budget", landing.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Highlights_are_capped_at_five()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                revenues: [Validated("H1", December, 100m, 0m)],
                invoices: [new KpiInvoiceFact("H1", "C1", new DateOnly(2026, 5, 1), 9000m, InvoiceStatus.Issued), new KpiInvoiceFact("H1", "C1", December, 10m, InvoiceStatus.Issued)]),
            runRate: [Validated("H1", new DateOnly(2026, 12, 9), 100m, 0m)],
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 31000m)],
            reservations:
            [
                Booking("H1", ReservationStatus.CheckedOut, December, 2, 100m, channel: "OTA"),
                Booking("H1", ReservationStatus.Confirmed, new DateOnly(2026, 12, 20), 1, 100m),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 1), 2, 100m, createdAt: LongAgo, channel: "DIRECT"),
                Booking("H1", ReservationStatus.CheckedOut, new DateOnly(2025, 12, 20), 1, 500m, createdAt: LongAgo)
            ]));

        Assert.Equal(5, cockpit.Highlights.Count);
        Assert.Equal(CockpitSeverity.Critical, cockpit.Highlights.First().Severity);
        var pace = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.Pace);
        Assert.Contains("Rythme de réservation −80 % vs 2025", pace.Text, StringComparison.Ordinal);
        Assert.Equal(CockpitSeverity.Attention, pace.Severity);
    }

    [Fact]
    public void When_every_unit_is_on_budget_the_gap_highlight_is_an_information_naming_the_leader()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(revenues: [Validated("H1", December, 1000m, 0m)]),
            budget: [new("H1", 2026, 12, RevenueCategoryCodes.Accommodation, 3100m)]));

        var gap = Assert.Single(cockpit.Highlights, highlight => highlight.Rule == CockpitHighlightRules.UnitBudgetGap);
        Assert.Equal(CockpitSeverity.Info, gap.Severity);
        Assert.Contains("H1 mène à +11 %", gap.Text, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ Decisions

    [Fact]
    public void Decisions_list_large_draft_payment_orders_open_approvals_draft_budgets_late_revenues_and_unclosed_days()
    {
        var cockpit = Calculate(Facts(
            draftOrders:
            [
                new CockpitPaymentOrderFact(December, "Fournisseur A", 2_500_000m),
                new CockpitPaymentOrderFact(December, "Fournisseur B", 1_500_000m),
                new CockpitPaymentOrderFact(December, "Fournisseur C", 900_000m)
            ],
            drafts: [new CockpitDraftBudgetFact("H1", 2027, "Budget 2027"), new CockpitDraftBudgetFact("ZZ", 2027, "Hors périmètre")],
            submitted:
            [
                new GroupRevenueFact("H1", December.AddDays(3), 400m, DailyRevenueStatus.Submitted, NowUtc.AddHours(-60)),
                new GroupRevenueFact("H1", December.AddDays(7), 400m, DailyRevenueStatus.Submitted, NowUtc.AddHours(-10))
            ],
            openApprovals: 2));

        var kinds = cockpit.Decisions.Select(decision => decision.Kind).ToArray();
        Assert.Equal(
            [CockpitDecisionKinds.PaymentOrders, CockpitDecisionKinds.Approvals, CockpitDecisionKinds.BudgetPlans, CockpitDecisionKinds.PendingRevenues, CockpitDecisionKinds.UnclosedDays],
            kinds);

        var orders = cockpit.Decisions.First();
        Assert.Equal(2, orders.Count);
        Assert.Equal(4_000_000m, orders.Amount);
        Assert.Contains("> 1,0 M", orders.Label, StringComparison.Ordinal);
        Assert.Equal(CockpitTargetModules.Treasury, orders.TargetModule);

        var budget = Assert.Single(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.BudgetPlans);
        Assert.Equal(1, budget.Count);
        Assert.Equal("H1", budget.HotelUnitCode);

        Assert.Equal(1, Assert.Single(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.PendingRevenues).Count);

        var unclosed = Assert.Single(cockpit.Decisions, decision => decision.Kind == CockpitDecisionKinds.UnclosedDays);
        Assert.Equal(9, unclosed.Count);
        Assert.Equal("Relancer", unclosed.ActionLabel);
        Assert.Equal(CockpitTargetModules.Closing, unclosed.TargetModule);
    }

    // ------------------------------------------------------------------ Chiffres retenus

    [Fact]
    public void Withheld_figures_hide_gop_cash_dso_and_the_matching_decisions_and_highlights()
    {
        var cockpit = Calculate(Facts(
            current: Kpi(
                revenues: [Validated("H1", December, 100m, 0m)],
                invoices: [new KpiInvoiceFact("H1", "C1", new DateOnly(2026, 5, 1), 9000m, InvoiceStatus.Issued), new KpiInvoiceFact("H1", "C1", December, 10m, InvoiceStatus.Issued)]),
            draftOrders: [new CockpitPaymentOrderFact(December, "Fournisseur", 2_500_000m)],
            cash: new CockpitCashFact(45000m, 90000m, 12),
            drafts: [new CockpitDraftBudgetFact("H1", 2027, "Budget 2027")],
            openApprovals: 1));

        var blind = new PilotageFigureAccess(
            CanReadTreasury: false,
            CanReadReceivables: false,
            CanReadAccounting: false,
            CanReadBudget: false,
            CanReadApprovals: false).Apply(cockpit);

        var cash = Headline(blind, CockpitHeadlineCodes.CashDays);
        Assert.True(cash.Withheld);
        Assert.Null(cash.Value);
        Assert.Null(cash.Target);
        Assert.Contains("trésorerie", Assert.Single(cash.Notes), StringComparison.Ordinal);
        Assert.True(Headline(blind, CockpitHeadlineCodes.GopPar).Withheld);
        Assert.False(Headline(blind, CockpitHeadlineCodes.Revenue).Withheld);
        Assert.All(blind.Heatmap, row => Assert.Null(row.Cash.Value));
        Assert.DoesNotContain(blind.Highlights, highlight => highlight.Source == GroupFigureSource.Receivables);
        Assert.DoesNotContain(blind.Decisions, decision => decision.Kind is CockpitDecisionKinds.PaymentOrders or CockpitDecisionKinds.BudgetPlans or CockpitDecisionKinds.Approvals);
        Assert.Contains(blind.Decisions, decision => decision.Kind == CockpitDecisionKinds.UnclosedDays);

        var treasuryOnly = new PilotageFigureAccess(CanReadTreasury: true, CanReadReceivables: false).Apply(cockpit);
        var visible = Headline(treasuryOnly, CockpitHeadlineCodes.CashDays);
        Assert.Equal(45m, visible.Value);
        Assert.Null(visible.DsoDays);

        Assert.Same(cockpit.Headlines.First(), PilotageFigureAccess.Full.Apply(cockpit).Headlines.First());
    }

    // ------------------------------------------------------------------ Mise en forme

    [Fact]
    public void Formats_use_millions_signed_percentages_points_and_days()
    {
        Assert.Equal("42,1 M", CockpitFormat.Amount(42_080_000m).Replace(' ', ' ').Replace(' ', ' '));
        Assert.Equal("—", CockpitFormat.Amount(null));
        Assert.Equal("+4 %", CockpitFormat.SignedPercent(3.6m));
        Assert.Equal("−6,5 %", CockpitFormat.SignedPercent(-6.46m, 1));
        Assert.Equal("+7 pts", CockpitFormat.SignedPoints(7m));
        Assert.Equal("58 j", CockpitFormat.Days(57.6m));
        Assert.Equal("Décembre 2026", CockpitFormat.MonthTitle(CockpitPeriodKind.Month, December));
        Assert.Equal("T4 2026", CockpitFormat.MonthTitle(CockpitPeriodKind.Quarter, new DateOnly(2026, 10, 1)));
    }

    // ------------------------------------------------------------------ Outils

    private static GroupCockpitResponse Calculate(
        GroupCockpitFacts facts,
        CockpitPeriodKind kind = CockpitPeriodKind.Month,
        DateOnly? reference = null)
    {
        return new GroupCockpitCalculator().Calculate(kind, reference ?? new DateOnly(2026, 12, 9), Today, NowUtc, null, facts);
    }

    private static CockpitHeadline Headline(GroupCockpitResponse cockpit, string code) =>
        Assert.Single(cockpit.Headlines, headline => headline.Code == code);

    private static DirectionalUnitInfo Unit(string code) => new(code, "Unité " + code, true);

    private static KpiRoomFact Room(string unit, Guid id) => new(unit, id, IsActive: true);

    private static KpiStayFact Stay(string unit, Guid room, DateOnly arrival, DateOnly departure, decimal rate) =>
        new(unit, room, "C1", arrival, departure, 2, rate, BlocksInventory: true, IsCancelled: false, IsNoShow: false, LongAgo);

    private static KpiRevenueFact Validated(string unit, DateOnly date, decimal accommodation, decimal food) =>
        new(unit, date, accommodation, food, 0m, 0m, DailyRevenueStatus.Validated);

    private static CockpitReservationFact Booking(
        string unit,
        ReservationStatus status,
        DateOnly arrival,
        int nights,
        decimal rate,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? cancelledAt = null,
        string? segment = null,
        string? channel = null)
    {
        return new CockpitReservationFact(
            unit,
            status,
            createdAt ?? NowUtc.AddDays(-30),
            cancelledAt,
            segment,
            channel,
            Enumerable.Range(0, nights).Select(offset => new CockpitNightFact(arrival.AddDays(offset), rate)).ToArray());
    }

    private static KpiFactSet Kpi(
        IReadOnlyCollection<KpiRoomFact>? rooms = null,
        IReadOnlyCollection<KpiStayFact>? stays = null,
        IReadOnlyCollection<KpiRevenueFact>? revenues = null,
        IReadOnlyCollection<KpiInvoiceFact>? invoices = null,
        IReadOnlyCollection<KpiAccountRuleFact>? accountRules = null,
        IReadOnlyCollection<KpiLedgerFact>? ledger = null)
    {
        return KpiFactSet.Empty with
        {
            Units = [new KpiUnitFact("H1", "Unité H1", true), new KpiUnitFact("H2", "Unité H2", true)],
            Rooms = rooms ?? [],
            Stays = stays ?? [],
            Revenues = revenues ?? [],
            Invoices = invoices ?? [],
            AccountRules = accountRules ?? [],
            LedgerLines = ledger ?? []
        };
    }

    private static GroupCockpitFacts Facts(
        KpiFactSet? current = null,
        KpiFactSet? previous = null,
        IReadOnlyCollection<KpiRevenueFact>? runRate = null,
        IReadOnlyCollection<CockpitBudgetLineFact>? budget = null,
        IReadOnlyCollection<CockpitReservationFact>? reservations = null,
        CockpitCashFact? cash = null,
        CockpitCashFact? previousCash = null,
        IReadOnlyCollection<GroupRevenueFact>? submitted = null,
        IReadOnlyCollection<GroupClosedDayFact>? closed = null,
        IReadOnlyCollection<CockpitDraftBudgetFact>? drafts = null,
        int openApprovals = 0,
        IReadOnlyCollection<CockpitPaymentOrderFact>? draftOrders = null,
        IReadOnlyCollection<DirectionalUnitInfo>? units = null,
        bool isGroupWide = true,
        decimal? gopParTarget = null,
        decimal cashTarget = 60m)
    {
        return new GroupCockpitFacts(
            units ?? [Unit("H1")],
            isGroupWide,
            current ?? Kpi(),
            previous ?? Kpi(),
            runRate ?? [],
            budget ?? [],
            reservations ?? [],
            cash ?? CockpitCashFact.Empty,
            previousCash ?? CockpitCashFact.Empty,
            submitted ?? [],
            closed ?? [],
            drafts ?? [],
            openApprovals,
            draftOrders ?? [],
            new CockpitThresholds(60m, gopParTarget, cashTarget, 1_000_000m));
    }
}
