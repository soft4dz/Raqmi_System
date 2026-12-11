using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Budgeting;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Cote EF du cockpit du PDG : charge les faits dont <see cref="GroupCockpitCalculator"/> a besoin
/// et les lui remet. Aucune regle ici : les faits du moteur KPI passent par
/// <see cref="KpiFactLoader"/> ; le reste est un filtre de dates, de statuts et de codes.
///
/// PERIMETRE : les unites lues sont restreintes au perimetre de l'appelant AVANT le calcul ; un
/// filtre hors perimetre rend « introuvable ». Les chiffres sans unite (ecritures, ordres de
/// paiement, circuits de validation) ne servent qu'a un compte global sans filtre.
///
/// PostgreSQL : seules des colonnes date (DateOnly), des statuts et des codes sont compares en
/// SQL ; les horodatages (prise, annulation, soumission) sont seulement lus. Les sommes de
/// decimaux sont faites en memoire (SQLite ne somme pas les decimaux cote base).
/// </summary>
public sealed class GroupCockpitService(
    RaqmiDbContext dbContext,
    KpiFactLoader factLoader,
    GroupCockpitOptions options) : IGroupCockpitService
{
    private const string OutOfScope = "Unité hôtelière introuvable ou hors de votre périmètre.";

    public async Task<ApplicationResult<GroupCockpitResponse>> GetCockpitAsync(
        CockpitPeriodKind period,
        DateOnly? reference,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (!Enum.IsDefined(period))
        {
            return ApplicationResult<GroupCockpitResponse>.Validation("The period must be 'month', 'quarter' or 'year'.");
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var today = BusinessClock.DateOf(nowUtc);

        // Par defaut, la periode qui contient la veille : le 1er du mois, le cockpit montre le mois
        // qui vient de se terminer, entier.
        var referenceDate = reference ?? today.AddDays(-1);
        var window = GroupCockpitWindows.Period(period, referenceDate);
        var analysis = GroupOverviewWindows.Analysis(window.From, window.To, today);
        var previousYear = GroupOverviewWindows.PreviousYear(analysis);

        var current = await factLoader.LoadAsync(analysis.From, analysis.To, cancellationToken);

        var units = current.Units
            .Where(unit => scope.Allows(unit.Code))
            .Select(unit => new DirectionalUnitInfo(unit.Code, unit.Name, unit.IsActive))
            .ToArray();

        var filter = string.IsNullOrWhiteSpace(hotelUnitCode) ? null : hotelUnitCode.Trim().ToUpperInvariant();

        if (filter is not null)
        {
            units = units.Where(unit => string.Equals(unit.Code, filter, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (units.Length == 0)
            {
                return ApplicationResult<GroupCockpitResponse>.NotFound(OutOfScope);
            }
        }

        var codes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isGroupWide = scope.IsGlobal && filter is null;

        var previous = await factLoader.LoadAsync(previousYear.From, previousYear.To, cancellationToken);
        var runRate = GroupCockpitWindows.RunRate(analysis);

        var runRateRevenues = (await dbContext.Set<DailyRevenue>()
                .AsNoTracking()
                .Where(revenue => revenue.Status == DailyRevenueStatus.Validated
                    && revenue.BusinessDate >= runRate.From
                    && revenue.BusinessDate <= runRate.To)
                .Select(revenue => new KpiRevenueFact(
                    revenue.HotelUnitCode,
                    revenue.BusinessDate,
                    revenue.Accommodation,
                    revenue.Food,
                    revenue.Beverage,
                    revenue.Other,
                    revenue.Status))
                .ToArrayAsync(cancellationToken))
            .Where(revenue => codes.Contains(revenue.HotelUnitCode))
            .ToArray();

        var years = Enumerable.Range(window.From.Year, window.To.Year - window.From.Year + 1).ToArray();

        var budgetLines = (await (
                    from plan in dbContext.Set<BudgetPlan>().AsNoTracking()
                    where years.Contains(plan.Year)
                        && (plan.Status == BudgetStatus.Approved || plan.Status == BudgetStatus.Closed)
                    join line in dbContext.Set<BudgetLine>().AsNoTracking()
                        on plan.Id equals line.BudgetPlanId
                    select new CockpitBudgetLineFact(plan.HotelUnitCode, plan.Year, line.Month, line.Category, line.AmountTarget))
                .ToArrayAsync(cancellationToken))
            .Where(line => codes.Contains(line.HotelUnitCode))
            .ToArray();

        var draftBudgets = (await dbContext.Set<BudgetPlan>()
                .AsNoTracking()
                .Where(plan => plan.Status == BudgetStatus.Draft && plan.Year >= window.From.Year - 1 && plan.Year <= window.To.Year + 1)
                .Select(plan => new CockpitDraftBudgetFact(plan.HotelUnitCode, plan.Year, plan.Label))
                .ToArrayAsync(cancellationToken))
            .Where(plan => codes.Contains(plan.HotelUnitCode))
            .ToArray();

        var reservations = await LoadReservationsAsync(window, codes, cancellationToken);

        var cash = isGroupWide ? await LoadCashAsync(analysis.To, cancellationToken) : CockpitCashFact.Empty;
        var previousCash = isGroupWide ? await LoadCashAsync(previousYear.To, cancellationToken) : CockpitCashFact.Empty;

        var submitted = (await dbContext.Set<DailyRevenue>()
                .AsNoTracking()
                .Where(revenue => revenue.Status == DailyRevenueStatus.Submitted)
                .Select(revenue => new GroupRevenueFact(
                    revenue.HotelUnitCode,
                    revenue.BusinessDate,
                    revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other,
                    revenue.Status,
                    revenue.SubmittedAt))
                .ToArrayAsync(cancellationToken))
            .Where(revenue => codes.Contains(revenue.HotelUnitCode))
            .ToArray();

        var closedDays = (await dbContext.Set<DailyClosing>()
                .AsNoTracking()
                .Where(closing => closing.BusinessDate >= window.From && closing.BusinessDate <= window.To)
                .Select(closing => new GroupClosedDayFact(closing.HotelUnitCode, closing.BusinessDate, closing.Status))
                .ToArrayAsync(cancellationToken))
            .Where(closing => codes.Contains(closing.HotelUnitCode))
            .ToArray();

        var openApprovals = isGroupWide
            ? await dbContext.Set<ApprovalInstance>()
                .AsNoTracking()
                .CountAsync(instance => instance.Status == ApprovalInstanceStatus.InProgress, cancellationToken)
            : 0;

        // Ordres de paiement en brouillon : ils attendent leur approbation (sans unite : groupe seul).
        var draftOrders = isGroupWide
            ? await dbContext.Set<PaymentOrder>()
                .AsNoTracking()
                .Where(order => order.Status == PaymentOrderStatus.Draft)
                .Select(order => new CockpitPaymentOrderFact(order.OrderDate, order.Beneficiary, order.Amount))
                .ToArrayAsync(cancellationToken)
            : [];

        var thresholds = await dbContext.Set<KpiThreshold>()
            .AsNoTracking()
            .Where(threshold => threshold.IsActive
                && threshold.HotelUnitCode == null
                && (threshold.KpiCode == KpiCodes.Dso || threshold.KpiCode == KpiCodes.GopPar))
            .Select(threshold => new { threshold.KpiCode, threshold.CriticalThreshold, threshold.TargetValue })
            .ToArrayAsync(cancellationToken);

        var facts = new GroupCockpitFacts(
            units,
            isGroupWide,
            current,
            previous,
            runRateRevenues,
            budgetLines,
            reservations,
            cash,
            previousCash,
            submitted,
            closedDays,
            draftBudgets,
            openApprovals,
            draftOrders,
            new CockpitThresholds(
                thresholds.FirstOrDefault(threshold => threshold.KpiCode == KpiCodes.Dso)?.CriticalThreshold
                    ?? GroupOverviewCalculator.DefaultDsoThresholdDays,
                thresholds.FirstOrDefault(threshold => threshold.KpiCode == KpiCodes.GopPar)?.TargetValue,
                options.CashCoverageTargetDays,
                options.PaymentOrderApprovalThreshold));

        var response = new GroupCockpitCalculator().Calculate(
            period,
            referenceDate,
            today,
            nowUtc,
            filter is null ? null : units[0].Code,
            facts);

        return ApplicationResult<GroupCockpitResponse>.Success(response);
    }

    /// <summary>
    /// Les reservations qui touchent la periode ou sa jumelle N-1, avec leurs tarifs figes nuit par
    /// nuit (lus par <see cref="Reservation.GetNightlyRates"/>, la regle unique de facturation).
    /// </summary>
    private async Task<IReadOnlyCollection<CockpitReservationFact>> LoadReservationsAsync(
        DirectionalWindow window,
        IReadOnlySet<string> codes,
        CancellationToken cancellationToken)
    {
        var (lastFrom, lastTo) = KpiMath.PreviousYearPeriod(window.From, window.To);

        var reservations = await dbContext.Set<Reservation>()
            .AsNoTracking()
            .Where(reservation =>
                (reservation.ArrivalDate <= window.To && reservation.DepartureDate > window.From)
                || (reservation.ArrivalDate <= lastTo && reservation.DepartureDate > lastFrom))
            .ToArrayAsync(cancellationToken);

        return reservations
            .Where(reservation => codes.Contains(reservation.HotelUnitCode))
            .Select(reservation => new CockpitReservationFact(
                reservation.HotelUnitCode,
                reservation.Status,
                reservation.CreatedAt,
                reservation.CancelledAt,
                reservation.MarketSegmentCode,
                reservation.ChannelCode,
                reservation.GetNightlyRates().Select(rate => new CockpitNightFact(rate.Night, rate.Amount)).ToArray()))
            .ToArray();
    }

    /// <summary>
    /// La position de tresorerie comptable a une date : solde des comptes financiers (classe 5 hors
    /// 58) de toutes les ecritures comptabilisees jusqu'a cette date, et charges decaissables
    /// (classe 6 hors 68) des 90 jours qui y finissent.
    /// </summary>
    private async Task<CockpitCashFact> LoadCashAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var chargesFrom = date.AddDays(-(GroupCockpitWindows.CashChargeDays - 1));

        var lines = await (
                from entry in dbContext.Set<JournalEntry>().AsNoTracking()
                where entry.Status == EntryStatus.Posted && entry.EntryDate <= date
                join line in dbContext.Set<JournalEntryLine>().AsNoTracking()
                    on entry.Id equals line.JournalEntryId
                where line.AccountCode.StartsWith("5")
                    || (line.AccountCode.StartsWith("6") && entry.EntryDate >= chargesFrom)
                select new { line.AccountCode, line.Debit, line.Credit })
            .ToArrayAsync(cancellationToken);

        var treasury = lines.Where(line => line.AccountCode.StartsWith('5') && !line.AccountCode.StartsWith("58", StringComparison.Ordinal)).ToArray();
        var charges = lines.Where(line => line.AccountCode.StartsWith('6') && !line.AccountCode.StartsWith("68", StringComparison.Ordinal));

        return new CockpitCashFact(
            KpiMath.Round(treasury.Sum(line => line.Debit - line.Credit)),
            KpiMath.Round(charges.Sum(line => line.Debit - line.Credit)),
            treasury.Length);
    }
}
