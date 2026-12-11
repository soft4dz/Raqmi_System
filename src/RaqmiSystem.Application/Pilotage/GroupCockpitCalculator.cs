using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le cockpit du PDG (haut de l'ecran 24.2), calcule en memoire pure a partir des faits deja
/// rapatries : le service charge, ce calculateur combine, ses tests prouvent chaque regle.
///
/// AUCUNE DEFINITION NOUVELLE POUR LES INDICATEURS DU MOTEUR. CA valide, occupation, ADR, RevPAR,
/// GOPPAR, marge GOP et DSO sont ceux du moteur KPI (<see cref="LodgingKpiCalculator"/>,
/// <see cref="FinanceKpiCalculator"/>), appeles sur les faits restreints au perimetre ET a la
/// fenetre. Les regles propres au cockpit - budget a date, jours de tresorerie, deja reserve,
/// reste a capter, rythme, teintes de la carte, faits marquants - sont posees ici, en constantes
/// nommees, et documentees dans <c>docs/modules/pilotage.md</c>.
/// </summary>
public sealed class GroupCockpitCalculator
{
    /// <summary>Carte : ecart au budget au moins nul = vert.</summary>
    public const decimal HeatGoodFloorPercent = 0m;

    /// <summary>Carte : ecart au budget entre -10 % (inclus) et 0 % = ambre ; en dessous = rouge.</summary>
    public const decimal HeatWatchFloorPercent = -10m;

    /// <summary>Carte, colonne Cash : DSO au plus egal au seuil = vert ; jusqu'a 1,5 x le seuil = ambre ; au-dela = rouge.</summary>
    public const decimal DsoWatchFactor = 1.5m;

    /// <summary>Carte, colonne Saisie : 0 jour non cloture = ok (vert) ; 1 a 2 = ambre ; 3 et plus = rouge.</summary>
    public const int EntryWatchMaxDays = 2;

    /// <summary>Echelle des barres : max(realise, cible, N-1) x 1,15, pour que les traits restent dans la barre.</summary>
    public const decimal ScaleHeadroom = 1.15m;

    /// <summary>Fait marquant « mix » : hausse de la part OTA d'au moins 5 points = a surveiller.</summary>
    public const decimal OtaShiftAttentionPoints = 5m;

    /// <summary>Fait marquant « rythme » : deja reserve inferieur de 10 % ou plus a N-1 = a surveiller.</summary>
    public const decimal PaceAttentionPercent = -10m;

    /// <summary>Faits marquants : au plus cinq, les plus graves d'abord.</summary>
    public const int MaxHighlights = 5;

    /// <summary>Decision « recettes a valider » : soumises depuis plus de 48 heures (regle des alertes du PDG).</summary>
    public const int PendingValidationAgeHours = 48;

    public const string UnassignedCode = "NON_RENSEIGNE";

    private const string UnassignedLabel = "Non renseigné";

    private const string GroupOnlyReason =
        "Chiffre du groupe uniquement : écritures comptables et ordres de paiement ne portent pas "
        + "d'unité hôtelière. Il n'est calculé que pour un compte sans restriction d'unité et sans filtre.";

    private const string GopNotAttributable =
        "Non attribuable : les écritures comptables ne portent pas d'unité hôtelière, le GOP n'existe qu'au niveau du groupe.";

    /// <summary>Canaux reconnus comme OTA : code « OTA » (ou commencant par OTA) ou nom d'une agence en ligne.</summary>
    private static readonly string[] OtaMarkers = ["BOOKING", "EXPEDIA", "AIRBNB", "AGODA", "HOTELS", "TRIP"];

    private readonly LodgingKpiCalculator lodging = new();
    private readonly FinanceKpiCalculator finance = new();

    public GroupCockpitResponse Calculate(
        CockpitPeriodKind kind,
        DateOnly reference,
        DateOnly today,
        DateTimeOffset nowUtc,
        string? hotelUnitCode,
        GroupCockpitFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var period = GroupCockpitWindows.Period(kind, reference);
        var analysis = GroupOverviewWindows.Analysis(period.From, period.To, today);
        var previousYear = GroupOverviewWindows.PreviousYear(analysis);
        var remaining = GroupCockpitWindows.Remaining(period, today);

        var units = facts.Units.OrderBy(unit => unit.Code, StringComparer.Ordinal).ToArray();
        var codes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeCodes = units.Where(unit => unit.IsActive).Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var context = new Context(kind, period, analysis, previousYear, remaining, today, nowUtc, units, codes, activeCodes, facts);

        var headlines = BuildHeadlines(context);
        var unitFigures = units.Select(unit => MeasureUnit(context, unit)).ToArray();
        var landing = BuildLanding(context, units);
        var heatmap = unitFigures.Select(figures => BuildHeatRow(context, figures)).ToArray();
        var mix = BuildMix(context);
        var highlights = BuildHighlights(context, unitFigures, landing, mix);
        var decisions = BuildDecisions(context, unitFigures);

        return new GroupCockpitResponse(
            kind,
            period.From,
            period.To,
            analysis.To,
            period.To >= today,
            previousYear.From,
            previousYear.To,
            hotelUnitCode,
            facts.IsGroupWide,
            units.Length,
            headlines,
            landing.Response,
            heatmap,
            highlights,
            decisions,
            mix);
    }

    // ------------------------------------------------------------------ Chiffres-cles

    private IReadOnlyCollection<CockpitHeadline> BuildHeadlines(Context context)
    {
        var facts = context.Facts;
        var scopeLabel = facts.IsGroupWide ? null : "PERIMETRE";
        var nowFacts = GroupOverviewCalculator.ScopeTo(facts.Current, context.Codes, context.Analysis, facts.IsGroupWide);
        var beforeFacts = GroupOverviewCalculator.ScopeTo(facts.PreviousYear, context.Codes, context.PreviousYear, facts.IsGroupWide);
        var now = Measure(nowFacts, scopeLabel, context.Analysis, context.Today);
        var before = Measure(beforeFacts, scopeLabel, context.PreviousYear, context.Today);

        // --- CA valide contre le budget a date.
        var revenueNow = DirectionalDashboardCalculator.ValidatedRevenue(facts.Current, context.Codes, context.ActiveCodes, context.Analysis);
        var revenueBefore = DirectionalDashboardCalculator.ValidatedRevenue(facts.PreviousYear, context.Codes, context.ActiveCodes, context.PreviousYear);
        var budget = BudgetToDate(facts.BudgetLines, context.Codes, context.Analysis, null);
        var revenueNotes = new List<string>(revenueNow.MissingData);
        revenueNotes.AddRange(BudgetCoverageNotes(context, budget));

        var revenue = Headline(
            CockpitHeadlineCodes.Revenue,
            "CA validé",
            KpiUnit.Currency,
            GroupFigureSource.Operations,
            revenueNow.Value,
            budget,
            "Budget à date",
            revenueBefore.Value,
            revenueNotes);

        // --- GOPPAR contre l'objectif de la bibliotheque KPI.
        CockpitHeadline gopPar;

        if (!facts.IsGroupWide)
        {
            gopPar = Headline(CockpitHeadlineCodes.GopPar, "GOPPAR", KpiUnit.Currency, GroupFigureSource.Accounting, null, null, "Objectif", null, [GroupOnlyReason]);
        }
        else
        {
            var gopNow = OperatingMeasure(now, nowFacts, KpiCodes.GopPar);
            var gopBefore = OperatingMeasure(before, beforeFacts, KpiCodes.GopPar);
            var margin = OperatingMeasure(now, nowFacts, KpiCodes.OperatingMarginRate);
            var notes = new List<string>(gopNow.MissingData);

            if (facts.Thresholds.GopParTarget is null)
            {
                notes.Add("Aucun objectif GOPPAR (valeur cible) n'est fixé dans la bibliothèque KPI : pas de trait de cible.");
            }

            gopPar = Headline(
                CockpitHeadlineCodes.GopPar,
                "GOPPAR",
                KpiUnit.Currency,
                GroupFigureSource.Accounting,
                gopNow.Value,
                facts.Thresholds.GopParTarget,
                "Objectif",
                gopBefore.Value,
                notes) with { MarginPercent = margin.Value };
        }

        // --- RevPAR contre le budget hebergement a date rapporte aux chambres disponibles.
        var revParNow = Get(now, KpiCodes.RevPar);
        var available = Get(now, KpiCodes.RoomsAvailable).Value;
        var accommodationBudget = BudgetToDate(facts.BudgetLines, context.Codes, context.Analysis, RevenueCategoryCodes.Accommodation);
        decimal? revParTarget = accommodationBudget is { } lodgingBudget && available is { } rooms && rooms > 0m
            ? KpiMath.Divide(lodgingBudget, rooms)
            : null;

        var revParNotes = new List<string>(revParNow.MissingData);

        if (revParTarget is null)
        {
            revParNotes.Add("Pas d'objectif RevPAR : aucun budget hébergement figé ne couvre la période, ou aucune chambre disponible.");
        }

        var revPar = Headline(
            CockpitHeadlineCodes.RevPar,
            "RevPAR",
            KpiUnit.Currency,
            GroupFigureSource.Operations,
            revParNow.Value,
            revParTarget,
            "Budget à date",
            Get(before, KpiCodes.RevPar).Value,
            revParNotes) with
        {
            OccupancyRatePercent = Get(now, KpiCodes.OccupancyRate).Value,
            Adr = Get(now, KpiCodes.Adr).Value
        };

        // --- Tresorerie disponible en jours de charges.
        CockpitHeadline cash;

        if (!facts.IsGroupWide)
        {
            cash = Headline(CockpitHeadlineCodes.CashDays, "Trésorerie disponible", KpiUnit.Days, GroupFigureSource.Treasury, null, null, "Seuil", null, [GroupOnlyReason]);
        }
        else
        {
            var (days, reasons) = CashDays(facts.Cash);
            var (daysBefore, _) = CashDays(facts.PreviousYearCash);
            var target = facts.Thresholds.CashCoverageTargetDays;
            var gap = KpiMath.Variation(target, days);

            cash = new CockpitHeadline(
                CockpitHeadlineCodes.CashDays,
                "Trésorerie disponible",
                KpiUnit.Days,
                GroupFigureSource.Treasury,
                days,
                target,
                "Seuil",
                daysBefore,
                gap,
                KpiMath.Variation(daysBefore, days),
                Scale(days, target, daysBefore),
                days is null ? CockpitTone.Neutral : days < 0m ? CockpitTone.Bad : days < target ? CockpitTone.Watch : CockpitTone.Good,
                reasons,
                DsoDays: Get(now, KpiCodes.Dso).Value);
        }

        return [revenue, gopPar, revPar, cash];
    }

    private static CockpitHeadline Headline(
        string code,
        string label,
        KpiUnit unit,
        GroupFigureSource source,
        decimal? value,
        decimal? target,
        string targetLabel,
        decimal? previousYear,
        IReadOnlyCollection<string> notes)
    {
        var gap = KpiMath.Variation(target, value);

        return new CockpitHeadline(
            code,
            label,
            unit,
            source,
            value,
            target,
            targetLabel,
            previousYear,
            gap,
            KpiMath.Variation(previousYear, value),
            Scale(value, target, previousYear),
            GapTone(gap),
            notes.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Echelle commune des barres : max(realise, cible, N-1) x 1,15 ; zero quand tout manque.</summary>
    public static decimal Scale(decimal? value, decimal? target, decimal? previousYear)
    {
        var max = new[] { value, target, previousYear }
            .Where(item => item is not null)
            .Select(item => Math.Abs(item!.Value))
            .DefaultIfEmpty(0m)
            .Max();

        return KpiMath.Round(max * ScaleHeadroom);
    }

    private static CockpitTone GapTone(decimal? gap) =>
        gap is null ? CockpitTone.Neutral : gap >= HeatGoodFloorPercent ? CockpitTone.Good : CockpitTone.Bad;

    /// <summary>
    /// Jours de tresorerie : solde des comptes financiers / charges decaissables moyennes par jour
    /// des 90 derniers jours. Sans ligne de tresorerie ou sans charge : donnee manquante.
    /// </summary>
    public static (decimal? Days, IReadOnlyCollection<string> Reasons) CashDays(CockpitCashFact cash)
    {
        ArgumentNullException.ThrowIfNull(cash);

        if (cash.TreasuryLineCount == 0)
        {
            return (null, ["Aucune écriture comptabilisée sur les comptes financiers (classe 5) : la trésorerie disponible n'est pas lisible."]);
        }

        if (cash.ChargesOver90Days <= 0m)
        {
            return (null, ["Aucune charge décaissable (classe 6 hors dotations 68) comptabilisée sur les 90 derniers jours : la durée de couverture n'a pas d'objet."]);
        }

        var daily = cash.ChargesOver90Days / GroupCockpitWindows.CashChargeDays;
        return (KpiMath.Round(cash.Balance / daily), []);
    }

    /// <summary>
    /// Un indicateur du compte de resultat, sauf quand aucune ecriture n'est comptabilisee sur la
    /// fenetre : le moteur rendrait alors un GOP nul, qui n'est pas un resultat mais une absence.
    /// </summary>
    private static KpiMeasure OperatingMeasure(IReadOnlyDictionary<string, KpiMeasure> measures, KpiFactSet scoped, string code)
    {
        if (scoped.AccountRules.Count > 0 && scoped.LedgerLines.Count == 0)
        {
            return KpiMeasure.Missing(code, null, "Aucune écriture comptabilisée sur la période : le GOP n'est pas encore lisible.");
        }

        return Get(measures, code);
    }

    private static IEnumerable<string> BudgetCoverageNotes(Context context, decimal? budget)
    {
        if (budget is null)
        {
            yield return "Aucun budget figé (approuvé ou clôturé) ne couvre la période pour ce périmètre.";
            yield break;
        }

        var budgeted = context.Facts.BudgetLines
            .Where(line => context.Codes.Contains(line.HotelUnitCode))
            .Select(line => line.HotelUnitCode.ToUpperInvariant())
            .ToHashSet();

        var missing = context.ActiveCodes.Where(code => !budgeted.Contains(code.ToUpperInvariant())).OrderBy(code => code, StringComparer.Ordinal).ToArray();

        if (missing.Length > 0)
        {
            yield return string.Format(
                CockpitFormat.French,
                "Budget figé pour {0} unité(s) sur {1} : {2} sans budget figé (son CA compte, son objectif non).",
                context.ActiveCodes.Count - missing.Length,
                context.ActiveCodes.Count,
                string.Join(", ", missing));
        }
    }

    /// <summary>
    /// Budget a date : pour chaque mois que touche la fenetre, l'objectif du mois x jours de la
    /// fenetre dans ce mois / jours du mois (le budget est mensuel ; le prorata au temps ecoule est
    /// la regle deja posee par l'alerte « budget en retard »). Null quand aucune ligne figee ne
    /// couvre un mois de la fenetre. <paramref name="category"/> restreint a une categorie.
    /// </summary>
    public static decimal? BudgetToDate(
        IReadOnlyCollection<CockpitBudgetLineFact> lines,
        IReadOnlySet<string> unitCodes,
        DirectionalWindow window,
        string? category)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var relevant = lines
            .Where(line => unitCodes.Contains(line.HotelUnitCode)
                && (category is null || string.Equals(line.Category, category, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var total = 0m;
        var touched = false;
        var month = new DateOnly(window.From.Year, window.From.Month, 1);

        while (month <= window.To)
        {
            var last = month.AddMonths(1).AddDays(-1);
            var monthLines = relevant.Where(line => line.Year == month.Year && line.Month == month.Month).ToArray();

            if (monthLines.Length > 0)
            {
                touched = true;
                var from = window.From > month ? window.From : month;
                var to = window.To < last ? window.To : last;
                var covered = to.DayNumber - from.DayNumber + 1;
                var days = last.Day;
                total += monthLines.Sum(line => line.AmountTarget) * covered / days;
            }

            month = month.AddMonths(1);
        }

        return touched ? KpiMath.Round(total) : null;
    }

    // ------------------------------------------------------------------ Atterrissage

    private LandingFigures BuildLanding(Context context, IReadOnlyCollection<DirectionalUnitInfo> units)
    {
        var facts = context.Facts;
        var notes = new List<string>();
        var realised = DirectionalDashboardCalculator.ValidatedRevenue(facts.Current, context.Codes, context.ActiveCodes, context.Analysis);
        notes.AddRange(realised.MissingData);

        var budget = BudgetToDate(facts.BudgetLines, context.Codes, context.Period, null);

        if (budget is null)
        {
            notes.Add("Aucun budget figé ne couvre la période : l'atterrissage n'est pas comparé au budget.");
        }

        var unitPace = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);

        if (context.Remaining is not { } remaining)
        {
            notes.Add("Période close : l'atterrissage est le réalisé, il n'y a plus de nuit à vendre.");

            return new LandingFigures(
                new CockpitLanding(
                    realised.Value,
                    0m,
                    0m,
                    budget,
                    realised.Value,
                    KpiMath.Variation(budget, realised.Value),
                    null,
                    null,
                    0,
                    0,
                    null,
                    context.PreviousYear.From.Year,
                    notes),
                unitPace);
        }

        notes.Add("« Déjà réservé » : hébergement seul, nuits restantes des réservations fermes (confirmées, garanties, en séjour), aux tarifs figés nuit par nuit.");

        var onBooks = OnTheBooks(facts.Reservations, context.Codes, remaining, context.NowUtc);
        var runRate = RunRate(facts.RunRateRevenues, context.Codes, GroupCockpitWindows.RunRate(context.Analysis));
        decimal? toCapture = null;

        if (runRate is { } daily)
        {
            toCapture = KpiMath.Round(Math.Max(0m, (daily * remaining.DayCount) - onBooks.Revenue));
            notes.Add(string.Format(
                CockpitFormat.French,
                "« À capter » : rythme des {0} derniers jours ({1} par jour, CA validé toutes catégories) sur les {2} jour(s) restant(s), moins le déjà réservé.",
                GroupCockpitWindows.RunRateDays,
                CockpitFormat.Amount(daily),
                remaining.DayCount));
        }
        else
        {
            notes.Add(string.Format(CockpitFormat.French, "Aucune recette validée sur les {0} derniers jours : le reste à capter n'est pas estimé.", GroupCockpitWindows.RunRateDays));
        }

        decimal? landing = realised.Value is null && runRate is null && onBooks.Revenue == 0m
            ? null
            : KpiMath.Round((realised.Value ?? 0m) + onBooks.Revenue + (toCapture ?? 0m));

        // Rythme : deja reserve aujourd'hui contre deja reserve a la meme date un an plus tot, pour
        // les memes nuits decalees d'un an.
        var (lastFrom, lastTo) = KpiMath.PreviousYearPeriod(remaining.From, remaining.To);
        var lastWindow = new DirectionalWindow(lastFrom, lastTo);
        var lastCutoff = context.NowUtc.AddYears(-1);
        var onBooksBefore = OnTheBooks(facts.Reservations, context.Codes, lastWindow, lastCutoff);
        var pace = onBooksBefore.Revenue == 0m ? null : KpiMath.Variation(onBooksBefore.Revenue, onBooks.Revenue);

        if (pace is null)
        {
            notes.Add("Aucune réservation N-1 connue à la même date pour les mêmes nuits : le rythme de réservation n'est pas comparable.");
        }

        foreach (var unit in units)
        {
            var single = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unit.Code };
            var mine = OnTheBooks(facts.Reservations, single, remaining, context.NowUtc).Revenue;
            var theirs = OnTheBooks(facts.Reservations, single, lastWindow, lastCutoff).Revenue;
            unitPace[unit.Code] = theirs == 0m ? null : KpiMath.Variation(theirs, mine);
        }

        return new LandingFigures(
            new CockpitLanding(
                realised.Value,
                KpiMath.Round(onBooks.Revenue),
                toCapture,
                budget,
                landing,
                KpiMath.Variation(budget, landing),
                pace,
                pace is null ? null : KpiMath.Round(onBooksBefore.Revenue),
                onBooks.Nights,
                remaining.DayCount,
                runRate,
                context.PreviousYear.From.Year,
                notes),
            unitPace);
    }

    /// <summary>
    /// Ce qui etait « dans les livres » a <paramref name="cutoff"/> pour les nuits de la fenetre :
    /// reservations prises au plus tard a cette date, fermes ou consommees depuis (confirmee,
    /// garantie, en sejour, partie, no-show), ou annulees APRES cette date. Une option ou une
    /// demande n'est pas ferme. Le PMS ne garde pas l'historique des statuts : une reservation
    /// ferme aujourd'hui est supposee l'avoir ete des sa prise (approximation documentee).
    /// </summary>
    public static (decimal Revenue, int Nights) OnTheBooks(
        IReadOnlyCollection<CockpitReservationFact> reservations,
        IReadOnlySet<string> unitCodes,
        DirectionalWindow window,
        DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(reservations);

        var revenue = 0m;
        var nights = 0;

        foreach (var reservation in reservations)
        {
            if (!unitCodes.Contains(reservation.HotelUnitCode) || reservation.CreatedAt > cutoff || !IsFirmAt(reservation, cutoff))
            {
                continue;
            }

            foreach (var night in reservation.Nights)
            {
                if (window.Contains(night.Night))
                {
                    revenue += night.Amount;
                    nights++;
                }
            }
        }

        return (KpiMath.Round(revenue), nights);
    }

    private static bool IsFirmAt(CockpitReservationFact reservation, DateTimeOffset cutoff)
    {
        return reservation.Status switch
        {
            ReservationStatus.Confirmed or ReservationStatus.Guaranteed or ReservationStatus.CheckedIn
                or ReservationStatus.CheckedOut or ReservationStatus.NoShow => true,
            ReservationStatus.Cancelled => reservation.CancelledAt is { } cancelledAt && cancelledAt > cutoff,
            _ => false
        };
    }

    /// <summary>
    /// CA valide moyen par jour sur la fenetre du rythme : pour chaque unite, total valide / jours
    /// ayant une recette validee (un jour non valide est inconnu, pas nul), puis somme des unites.
    /// Null sans aucune recette validee.
    /// </summary>
    public static decimal? RunRate(IReadOnlyCollection<KpiRevenueFact> revenues, IReadOnlySet<string> unitCodes, DirectionalWindow window)
    {
        ArgumentNullException.ThrowIfNull(revenues);

        var byUnit = revenues
            .Where(revenue => unitCodes.Contains(revenue.HotelUnitCode)
                && window.Contains(revenue.BusinessDate)
                && revenue.Status == DailyRevenueStatus.Validated)
            .GroupBy(revenue => revenue.HotelUnitCode.ToUpperInvariant())
            .Select(group => group.Sum(revenue => revenue.Total) / group.Select(revenue => revenue.BusinessDate).Distinct().Count())
            .ToArray();

        return byUnit.Length == 0 ? null : KpiMath.Round(byUnit.Sum());
    }

    // ------------------------------------------------------------------ Carte des unites

    private UnitFigures MeasureUnit(Context context, DirectionalUnitInfo unit)
    {
        var facts = context.Facts;
        var single = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { unit.Code };
        var scoped = GroupOverviewCalculator.ScopeTo(facts.Current, single, context.Analysis, false);
        var measures = Measure(scoped, unit.Code, context.Analysis, context.Today);
        var before = Measure(GroupOverviewCalculator.ScopeTo(facts.PreviousYear, single, context.PreviousYear, false), unit.Code, context.PreviousYear, context.Today);

        var revenue = SumValidated(facts.Current, single, context.Analysis);
        var budget = BudgetToDate(facts.BudgetLines, single, context.Analysis, null);
        var accommodationBudget = BudgetToDate(facts.BudgetLines, single, context.Analysis, RevenueCategoryCodes.Accommodation);
        var available = Get(measures, KpiCodes.RoomsAvailable).Value;
        decimal? revParTarget = accommodationBudget is { } lodgingBudget && available is { } rooms && rooms > 0m
            ? KpiMath.Divide(lodgingBudget, rooms)
            : null;

        var closed = facts.ClosedDays
            .Where(closing => closing.Status == ClosingStatus.Closed && string.Equals(closing.HotelUnitCode, unit.Code, StringComparison.OrdinalIgnoreCase))
            .Select(closing => closing.BusinessDate)
            .ToHashSet();

        var unclosed = unit.IsActive
            ? GroupDashboardCalculator.CountUnclosedDays(context.Period.From, context.Period.To, context.Today, closed)
            : 0;

        return new UnitFigures(
            unit,
            revenue,
            budget,
            KpiMath.Variation(budget, revenue),
            Get(measures, KpiCodes.RevPar),
            revParTarget,
            Get(measures, KpiCodes.Adr).Value,
            Get(before, KpiCodes.Adr).Value,
            Get(measures, KpiCodes.Dso),
            Get(measures, KpiCodes.ReceivablesOver90).Value,
            unclosed);
    }

    private static CockpitHeatRow BuildHeatRow(Context context, UnitFigures figures)
    {
        var threshold = context.Facts.Thresholds.DsoThresholdDays;

        var revenue = figures.RevenueGap is { } gap
            ? new CockpitHeatCell(
                CockpitFormat.SignedPercent(gap),
                gap,
                HeatTone(gap),
                string.Format(CockpitFormat.French, "CA validé {0} pour un budget à date de {1}.", CockpitFormat.Amount(figures.Revenue), CockpitFormat.Amount(figures.Budget)))
            : Missing(figures.Budget is null
                ? "Aucun budget figé ne couvre la période pour cette unité."
                : "Aucune recette validée sur la période.");

        var revParGap = KpiMath.Variation(figures.RevParTarget, figures.RevPar.Value);
        var revPar = revParGap is { } revParVariance
            ? new CockpitHeatCell(
                CockpitFormat.SignedPercent(revParVariance),
                revParVariance,
                HeatTone(revParVariance),
                string.Format(CockpitFormat.French, "RevPAR {0} pour un objectif de {1} (budget hébergement à date / chambres disponibles).", CockpitFormat.Number(figures.RevPar.Value), CockpitFormat.Number(figures.RevParTarget)))
            : Missing(figures.RevParTarget is null
                ? "Pas d'objectif RevPAR : aucun budget hébergement figé, ou aucune chambre disponible."
                : string.Join(" ", figures.RevPar.MissingData));

        var cash = figures.Dso.Value is { } dso
            ? new CockpitHeatCell(
                CockpitFormat.Days(dso),
                dso,
                dso <= threshold ? CockpitTone.Good : dso <= threshold * DsoWatchFactor ? CockpitTone.Watch : CockpitTone.Bad,
                string.Format(CockpitFormat.French, "DSO de l'unité (créances clients) : {0} ; seuil {1}.", CockpitFormat.Days(dso), CockpitFormat.Days(threshold)))
            : Missing("DSO de l'unité (créances clients) : " + string.Join(" ", figures.Dso.MissingData));

        var entry = new CockpitHeatCell(
            figures.UnclosedDays == 0 ? "ok" : CockpitFormat.Days(figures.UnclosedDays),
            figures.UnclosedDays,
            figures.UnclosedDays == 0 ? CockpitTone.Good : figures.UnclosedDays <= EntryWatchMaxDays ? CockpitTone.Watch : CockpitTone.Bad,
            figures.UnclosedDays == 0
                ? "Toutes les journées passées de la période sont clôturées."
                : string.Format(CockpitFormat.French, "{0} journée(s) passée(s) de la période sans clôture journalière.", figures.UnclosedDays));

        return new CockpitHeatRow(
            figures.Unit.Code,
            figures.Unit.Name,
            revenue,
            revPar,
            Missing(GopNotAttributable),
            cash,
            entry);
    }

    /// <summary>Teinte d'un ecart au budget : &gt;= 0 % vert, [-10 %, 0 %[ ambre, &lt; -10 % rouge.</summary>
    public static CockpitTone HeatTone(decimal gapPercent) =>
        gapPercent >= HeatGoodFloorPercent ? CockpitTone.Good
        : gapPercent >= HeatWatchFloorPercent ? CockpitTone.Watch
        : CockpitTone.Bad;

    private static CockpitHeatCell Missing(string reason) => new("—", null, CockpitTone.Neutral, reason);

    // ------------------------------------------------------------------ Mix

    private static CockpitMix BuildMix(Context context)
    {
        var reservations = context.Facts.Reservations.Where(reservation => context.Codes.Contains(reservation.HotelUnitCode)).ToArray();
        var now = Nights(reservations, context.Analysis);
        var before = Nights(reservations, context.PreviousYear);

        var notes = new List<string>
        {
            "Hébergement seul : nuitées réalisées des réservations qui tiennent la chambre, aux tarifs figés ; canaux OTA : code « OTA » ou agence en ligne (Booking, Expedia, Airbnb, Agoda, Hotels, Trip)."
        };

        if (now.Length == 0)
        {
            notes.Add("Aucune nuitée réservée sur la fenêtre d'analyse.");
        }

        if (before.Length == 0)
        {
            notes.Add("Aucune nuitée N-1 : pas d'évolution en points.");
        }

        var otaNow = Share(now.Count(night => IsOta(night.Channel)), now.Length);
        var otaBefore = Share(before.Count(night => IsOta(night.Channel)), before.Length);

        return new CockpitMix(
            Rows(now, before, night => night.Segment, false),
            Rows(now, before, night => night.Channel, true),
            now.Length,
            before.Length,
            otaNow,
            otaBefore,
            otaNow is { } a && otaBefore is { } b ? KpiMath.Round(a - b) : null,
            notes);
    }

    private static NightRow[] Nights(IEnumerable<CockpitReservationFact> reservations, DirectionalWindow window)
    {
        return reservations
            .Where(reservation => reservation.Status.Blocks())
            .SelectMany(reservation => reservation.Nights
                .Where(night => window.Contains(night.Night))
                .Select(night => new NightRow(
                    reservation.HotelUnitCode,
                    Normalize(reservation.MarketSegmentCode),
                    Normalize(reservation.ChannelCode),
                    night.Amount)))
            .ToArray();
    }

    private static string Normalize(string? code) =>
        string.IsNullOrWhiteSpace(code) ? UnassignedCode : code.Trim().ToUpperInvariant();

    private static IReadOnlyCollection<CockpitMixRow> Rows(NightRow[] now, NightRow[] before, Func<NightRow, string> key, bool flagOta)
    {
        var totalRevenue = now.Sum(night => night.Amount);
        var beforeCounts = before.GroupBy(key).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        return now
            .GroupBy(key)
            .Select(group =>
            {
                var share = Share(group.Count(), now.Length);
                var previous = before.Length == 0 ? null : Share(beforeCounts.GetValueOrDefault(group.Key), before.Length);

                return new CockpitMixRow(
                    group.Key,
                    group.Key == UnassignedCode ? UnassignedLabel : group.Key,
                    group.Count(),
                    KpiMath.Round(group.Sum(night => night.Amount)),
                    share,
                    KpiMath.Percent(group.Sum(night => night.Amount), totalRevenue),
                    previous,
                    share is { } current && previous is { } last ? KpiMath.Round(current - last) : null,
                    flagOta && IsOta(group.Key));
            })
            .OrderByDescending(row => row.RoomNights)
            .ThenBy(row => row.Code, StringComparer.Ordinal)
            .ToArray();
    }

    private static decimal? Share(int part, int total) => KpiMath.Percent(part, total);

    /// <summary>Un canal est OTA quand son code vaut OTA, commence par OTA ou nomme une agence en ligne connue.</summary>
    public static bool IsOta(string? channelCode)
    {
        if (string.IsNullOrWhiteSpace(channelCode))
        {
            return false;
        }

        var code = channelCode.Trim().ToUpperInvariant();
        return code.StartsWith("OTA", StringComparison.Ordinal) || OtaMarkers.Any(marker => code.Contains(marker, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Faits marquants

    private static IReadOnlyCollection<CockpitHighlight> BuildHighlights(
        Context context,
        IReadOnlyCollection<UnitFigures> units,
        LandingFigures landing,
        CockpitMix mix)
    {
        var highlights = new List<(int Order, CockpitHighlight Highlight)>();
        var lastYear = context.PreviousYear.From.Year;

        // 1. Le plus gros ecart d'unite au budget, avec l'evolution de son ADR.
        var gaps = units.Where(unit => unit.RevenueGap is not null).ToArray();

        if (gaps.Length > 0)
        {
            var worst = gaps.OrderBy(unit => unit.RevenueGap).ThenBy(unit => unit.Unit.Code, StringComparer.Ordinal).First();
            var gap = worst.RevenueGap!.Value;
            var adrChange = KpiMath.Variation(worst.PreviousYearAdr, worst.Adr);
            var adr = worst.Adr is null
                ? "ADR non mesuré"
                : string.Format(CockpitFormat.French, "ADR {0} ({1} vs {2})", CockpitFormat.Number(worst.Adr), CockpitFormat.SignedPercent(adrChange), lastYear);

            if (gap < 0m)
            {
                highlights.Add((1, new CockpitHighlight(
                    CockpitHighlightRules.UnitBudgetGap,
                    gap < HeatWatchFloorPercent ? CockpitSeverity.Critical : CockpitSeverity.Attention,
                    GroupFigureSource.Operations,
                    worst.Unit.Code,
                    string.Format(
                        CockpitFormat.French,
                        "{0} : CA à {1} du budget à date ({2} pour {3}) ; {4}.",
                        worst.Unit.Code,
                        CockpitFormat.SignedPercent(gap),
                        CockpitFormat.Amount(worst.Revenue),
                        CockpitFormat.Amount(worst.Budget),
                        adr))));
            }
            else
            {
                var best = gaps.OrderByDescending(unit => unit.RevenueGap).ThenBy(unit => unit.Unit.Code, StringComparer.Ordinal).First();
                highlights.Add((1, new CockpitHighlight(
                    CockpitHighlightRules.UnitBudgetGap,
                    CockpitSeverity.Info,
                    GroupFigureSource.Operations,
                    best.Unit.Code,
                    string.Format(
                        CockpitFormat.French,
                        "Toutes les unités sont au budget ; {0} mène à {1} ({2} pour {3}).",
                        best.Unit.Code,
                        CockpitFormat.SignedPercent(best.RevenueGap),
                        CockpitFormat.Amount(best.Revenue),
                        CockpitFormat.Amount(best.Budget)))));
            }
        }

        // 2. Glissement du mix vers les OTA (part des nuitees, en points contre N-1).
        if (mix.OtaSharePercent is { } otaShare && mix.RoomNights > 0)
        {
            var top = context.Units
                .Select(unit =>
                {
                    var nights = Nights(context.Facts.Reservations.Where(reservation => string.Equals(reservation.HotelUnitCode, unit.Code, StringComparison.OrdinalIgnoreCase)), context.Analysis);
                    return (unit.Code, Share: Share(nights.Count(night => IsOta(night.Channel)), nights.Length));
                })
                .Where(item => item.Share is not null)
                .OrderByDescending(item => item.Share)
                .ThenBy(item => item.Code, StringComparer.Ordinal)
                .FirstOrDefault();

            var leader = top.Code is null ? string.Empty : string.Format(CockpitFormat.French, " ; la plus forte : {0} à {1}", top.Code, CockpitFormat.Percent(top.Share));
            var change = mix.OtaShareChangePoints;

            highlights.Add((2, new CockpitHighlight(
                CockpitHighlightRules.OtaShift,
                change is { } points && points >= OtaShiftAttentionPoints ? CockpitSeverity.Attention : CockpitSeverity.Info,
                GroupFigureSource.Operations,
                top.Code,
                change is null
                    ? string.Format(CockpitFormat.French, "Part OTA des nuitées : {0} (pas de N-1 comparable){1}.", CockpitFormat.Percent(otaShare), leader)
                    : string.Format(CockpitFormat.French, "Part OTA des nuitées : {0} ({1} vs {2}){3}.", CockpitFormat.Percent(otaShare), CockpitFormat.SignedPoints(change), lastYear, leader))));
        }

        // 3. Creances de plus de 90 jours : l'unite la plus exposee, et son DSO.
        var exposed = units
            .Where(unit => unit.ReceivablesOver90 is > 0m)
            .OrderByDescending(unit => unit.ReceivablesOver90)
            .ThenBy(unit => unit.Unit.Code, StringComparer.Ordinal)
            .ToArray();

        if (exposed.Length > 0)
        {
            var worst = exposed[0];
            var threshold = context.Facts.Thresholds.DsoThresholdDays;
            var others = exposed.Length > 1 ? string.Format(CockpitFormat.French, " ; {0} autre(s) unité(s) concernée(s)", exposed.Length - 1) : string.Empty;

            highlights.Add((3, new CockpitHighlight(
                CockpitHighlightRules.Receivables,
                worst.Dso.Value is { } dso && dso > threshold ? CockpitSeverity.Critical : CockpitSeverity.Attention,
                GroupFigureSource.Receivables,
                worst.Unit.Code,
                string.Format(
                    CockpitFormat.French,
                    "{0} : {1} de créances de plus de 90 jours, DSO {2} (seuil {3}){4}.",
                    worst.Unit.Code,
                    CockpitFormat.Amount(worst.ReceivablesOver90),
                    CockpitFormat.Days(worst.Dso.Value),
                    CockpitFormat.Days(threshold),
                    others))));
        }

        // 4. Rythme de reservation contre N-1 a la meme date.
        if (landing.Response.PacePercent is { } pace)
        {
            var weakest = landing.UnitPace
                .Where(item => item.Value is not null)
                .OrderBy(item => item.Value)
                .ThenBy(item => item.Key, StringComparer.Ordinal)
                .FirstOrDefault();

            var detail = weakest.Key is null ? string.Empty : string.Format(CockpitFormat.French, " ; le plus faible : {0} à {1}", weakest.Key, CockpitFormat.SignedPercent(weakest.Value));

            highlights.Add((4, new CockpitHighlight(
                CockpitHighlightRules.Pace,
                pace <= PaceAttentionPercent ? CockpitSeverity.Attention : CockpitSeverity.Info,
                GroupFigureSource.Operations,
                weakest.Key,
                string.Format(
                    CockpitFormat.French,
                    "Rythme de réservation {0} vs {1} sur les nuits restantes ({2} déjà réservés contre {3}){4}.",
                    CockpitFormat.SignedPercent(pace),
                    lastYear,
                    CockpitFormat.Amount(landing.Response.OnTheBooks),
                    CockpitFormat.Amount(landing.Response.PreviousYearOnTheBooks),
                    detail))));
        }

        // 5. Risque d'atterrissage sous le budget.
        if (landing.Response.LandingGapPercent is { } landingGap)
        {
            var worstUnit = units.Where(unit => unit.RevenueGap is not null).OrderBy(unit => unit.RevenueGap).ThenBy(unit => unit.Unit.Code, StringComparer.Ordinal).FirstOrDefault();
            var detail = worstUnit is null || worstUnit.RevenueGap >= 0m
                ? string.Empty
                : string.Format(CockpitFormat.French, " ; plus gros écart : {0} ({1})", worstUnit.Unit.Code, CockpitFormat.SignedPercent(worstUnit.RevenueGap));

            highlights.Add((5, new CockpitHighlight(
                CockpitHighlightRules.LandingRisk,
                landingGap < HeatWatchFloorPercent ? CockpitSeverity.Critical : landingGap < 0m ? CockpitSeverity.Attention : CockpitSeverity.Info,
                GroupFigureSource.Operations,
                worstUnit is { RevenueGap: < 0m } ? worstUnit.Unit.Code : null,
                string.Format(
                    CockpitFormat.French,
                    "Atterrissage probable {0}, {1} vs budget ({2}){3}.",
                    CockpitFormat.Amount(landing.Response.Landing),
                    CockpitFormat.SignedPercent(landingGap),
                    CockpitFormat.Amount(landing.Response.Budget),
                    detail))));
        }


        return highlights
            .OrderByDescending(item => item.Highlight.Severity)
            .ThenBy(item => item.Order)
            .Take(MaxHighlights)
            .Select(item => item.Highlight)
            .ToArray();
    }

    // ------------------------------------------------------------------ Decisions

    private static IReadOnlyCollection<CockpitDecision> BuildDecisions(Context context, IReadOnlyCollection<UnitFigures> units)
    {
        var facts = context.Facts;
        var decisions = new List<CockpitDecision>();

        if (facts.IsGroupWide)
        {
            var threshold = facts.Thresholds.PaymentOrderApprovalThreshold;
            var orders = facts.DraftPaymentOrders
                .Where(order => order.Amount > threshold)
                .ToArray();

            if (orders.Length > 0)
            {
                decisions.Add(new CockpitDecision(
                    CockpitDecisionKinds.PaymentOrders,
                    string.Format(CockpitFormat.French, "{0} ordre(s) de paiement > {1} à approuver ({2})", orders.Length, CockpitFormat.Amount(threshold), CockpitFormat.Amount(orders.Sum(order => order.Amount))),
                    orders.Length,
                    KpiMath.Round(orders.Sum(order => order.Amount)),
                    null,
                    "Approuver",
                    CockpitTargetModules.Treasury));
            }

            if (facts.OpenApprovalCount > 0)
            {
                decisions.Add(new CockpitDecision(
                    CockpitDecisionKinds.Approvals,
                    string.Format(CockpitFormat.French, "{0} demande(s) en circuit de validation", facts.OpenApprovalCount),
                    facts.OpenApprovalCount,
                    null,
                    null,
                    "Ouvrir",
                    CockpitTargetModules.Approvals));
            }
        }

        var drafts = facts.DraftBudgets
            .Where(plan => context.Codes.Contains(plan.HotelUnitCode))
            .OrderBy(plan => plan.HotelUnitCode, StringComparer.Ordinal)
            .ToArray();

        if (drafts.Length > 0)
        {
            decisions.Add(new CockpitDecision(
                CockpitDecisionKinds.BudgetPlans,
                string.Format(CockpitFormat.French, "{0} budget(s) en brouillon à approuver : {1}", drafts.Length, string.Join(", ", drafts.Select(plan => plan.HotelUnitCode + " " + plan.Year.ToString(CockpitFormat.French)))),
                drafts.Length,
                null,
                drafts.Length == 1 ? drafts[0].HotelUnitCode : null,
                "Examiner",
                CockpitTargetModules.Budget));
        }

        var pendingLimit = context.NowUtc.AddHours(-PendingValidationAgeHours);
        var pending = facts.SubmittedRevenues
            .Where(revenue => context.Codes.Contains(revenue.HotelUnitCode)
                && revenue.Status == DailyRevenueStatus.Submitted
                && revenue.SubmittedAt is { } submittedAt
                && submittedAt < pendingLimit)
            .ToArray();

        if (pending.Length > 0)
        {
            decisions.Add(new CockpitDecision(
                CockpitDecisionKinds.PendingRevenues,
                string.Format(CockpitFormat.French, "{0} recette(s) soumise(s) depuis plus de 48 h à valider ({1})", pending.Length, CockpitFormat.Amount(pending.Sum(revenue => revenue.Amount))),
                pending.Length,
                KpiMath.Round(pending.Sum(revenue => revenue.Amount)),
                null,
                "Valider",
                CockpitTargetModules.Revenue));
        }

        foreach (var unit in units.Where(unit => unit.UnclosedDays > 0).OrderByDescending(unit => unit.UnclosedDays).ThenBy(unit => unit.Unit.Code, StringComparer.Ordinal))
        {
            decisions.Add(new CockpitDecision(
                CockpitDecisionKinds.UnclosedDays,
                string.Format(CockpitFormat.French, "{0} : {1} journée(s) non clôturée(s)", unit.Unit.Code, unit.UnclosedDays),
                unit.UnclosedDays,
                null,
                unit.Unit.Code,
                "Relancer",
                CockpitTargetModules.Closing));
        }

        return decisions;
    }

    // ------------------------------------------------------------------ Moteur KPI

    private Dictionary<string, KpiMeasure> Measure(KpiFactSet facts, string? unitCode, DirectionalWindow window, DateOnly today)
    {
        var period = KpiPeriod.Create(window.From, window.To);
        var produced = lodging.Compute(period, unitCode, facts).ToList();
        var available = produced.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsAvailable)?.Value ?? 0m;
        var occupied = produced.FirstOrDefault(measure => measure.Code == KpiCodes.RoomsOccupied)?.Value ?? 0m;

        produced.AddRange(finance.Compute(period, unitCode, facts, new KpiCapacity((int)available, (int)occupied), today, KpiDsoMethod.CountBack));

        var result = new Dictionary<string, KpiMeasure>(StringComparer.Ordinal);

        foreach (var measure in produced)
        {
            result.TryAdd(measure.Code, measure);
        }

        return result;
    }

    private static KpiMeasure Get(IReadOnlyDictionary<string, KpiMeasure> measures, string code) =>
        measures.TryGetValue(code, out var measure)
            ? measure
            : KpiMeasure.NotApplicable(code, null, "Indicateur non calculé sur ce périmètre.");

    private static decimal? SumValidated(KpiFactSet facts, IReadOnlySet<string> unitCodes, DirectionalWindow window)
    {
        var rows = facts.Revenues
            .Where(revenue => unitCodes.Contains(revenue.HotelUnitCode)
                && window.Contains(revenue.BusinessDate)
                && revenue.Status == DailyRevenueStatus.Validated)
            .ToArray();

        return rows.Length == 0 ? null : KpiMath.Round(rows.Sum(revenue => revenue.Total));
    }

    private sealed record Context(
        CockpitPeriodKind Kind,
        DirectionalWindow Period,
        DirectionalWindow Analysis,
        DirectionalWindow PreviousYear,
        DirectionalWindow? Remaining,
        DateOnly Today,
        DateTimeOffset NowUtc,
        IReadOnlyCollection<DirectionalUnitInfo> Units,
        IReadOnlySet<string> Codes,
        IReadOnlySet<string> ActiveCodes,
        GroupCockpitFacts Facts);

    private sealed record UnitFigures(
        DirectionalUnitInfo Unit,
        decimal? Revenue,
        decimal? Budget,
        decimal? RevenueGap,
        KpiMeasure RevPar,
        decimal? RevParTarget,
        decimal? Adr,
        decimal? PreviousYearAdr,
        KpiMeasure Dso,
        decimal? ReceivablesOver90,
        int UnclosedDays);

    private sealed record LandingFigures(CockpitLanding Response, IReadOnlyDictionary<string, decimal?> UnitPace);

    private sealed record NightRow(string HotelUnitCode, string Segment, string Channel, decimal Amount);
}
