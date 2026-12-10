using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Lodging;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Tout ce que le calculateur du cockpit relit, rapatrie par le service :
/// - <see cref="Units"/> : les unites lues, DEJA restreintes au perimetre et au filtre ;
/// - <see cref="IsGroupWide"/> : compte global sans filtre - seul cas ou les chiffres sans unite
///   (ecritures comptables, ordres de paiement, circuits de validation) ont un sens ;
/// - <see cref="Current"/> / <see cref="PreviousYear"/> : faits COMPLETS du moteur KPI de la
///   fenetre d'analyse et de la meme fenetre un an plus tot ;
/// - <see cref="RunRateRevenues"/> : les recettes des 28 jours qui finissent a la fin de la
///   fenetre d'analyse (rythme de l'atterrissage) ;
/// - <see cref="BudgetLines"/> : les lignes des budgets FIGES (approuves ou clotures) des annees de
///   la periode, par categorie (l'hebergement donne l'objectif du RevPAR) ;
/// - <see cref="Reservations"/> : les reservations qui touchent la periode ou sa jumelle N-1, avec
///   segment, canal, dates de prise et d'annulation et tarifs figes nuit par nuit ;
/// - <see cref="Cash"/> / <see cref="PreviousYearCash"/> : la position de tresorerie comptable a
///   la fin de la fenetre (et un an plus tot) ;
/// - les files des decisions (ordres de paiement en brouillon, budgets en brouillon, demandes de
///   validation en cours, recettes soumises, clotures) ;
/// - les seuils (DSO, objectif GOPPAR, jours de tresorerie, seuil des ordres de paiement).
/// </summary>
public sealed record GroupCockpitFacts(
    IReadOnlyCollection<DirectionalUnitInfo> Units,
    bool IsGroupWide,
    KpiFactSet Current,
    KpiFactSet PreviousYear,
    IReadOnlyCollection<KpiRevenueFact> RunRateRevenues,
    IReadOnlyCollection<CockpitBudgetLineFact> BudgetLines,
    IReadOnlyCollection<CockpitReservationFact> Reservations,
    CockpitCashFact Cash,
    CockpitCashFact PreviousYearCash,
    IReadOnlyCollection<GroupRevenueFact> SubmittedRevenues,
    IReadOnlyCollection<GroupClosedDayFact> ClosedDays,
    IReadOnlyCollection<CockpitDraftBudgetFact> DraftBudgets,
    int OpenApprovalCount,
    IReadOnlyCollection<CockpitPaymentOrderFact> DraftPaymentOrders,
    CockpitThresholds Thresholds);

/// <summary>Une ligne de budget fige : unite, annee, mois, categorie (code) et objectif.</summary>
public sealed record CockpitBudgetLineFact(string HotelUnitCode, int Year, int Month, string Category, decimal AmountTarget);

/// <summary>Un ordre de paiement en brouillon, donc en attente d'approbation (decision du PDG au-dela du seuil).</summary>
public sealed record CockpitPaymentOrderFact(DateOnly OrderDate, string Beneficiary, decimal Amount);

/// <summary>Un budget encore en brouillon (decision : l'approuver).</summary>
public sealed record CockpitDraftBudgetFact(string HotelUnitCode, int Year, string Label);

/// <summary>Le tarif fige d'une nuit de sejour.</summary>
public sealed record CockpitNightFact(DateOnly Night, decimal Amount);

/// <summary>
/// Une reservation, reduite a ce que l'atterrissage, le rythme et le mix lisent. Les dates de
/// prise (<see cref="CreatedAt"/>) et d'annulation (<see cref="CancelledAt"/>) reconstituent ce
/// qui etait « dans les livres » a une date passee ; le statut est celui d'aujourd'hui (le PMS ne
/// garde pas d'historique des statuts : voir la regle du rythme).
/// </summary>
public sealed record CockpitReservationFact(
    string HotelUnitCode,
    ReservationStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt,
    string? MarketSegmentCode,
    string? ChannelCode,
    IReadOnlyList<CockpitNightFact> Nights);

/// <summary>
/// La position de tresorerie comptable a une date : solde des comptes financiers (classe 5 hors
/// 58, virements internes), charges decaissables des 90 jours qui finissent a cette date (classe 6
/// hors 68, dotations), et le nombre de lignes de tresorerie comptabilisees (zero : donnee
/// manquante, jamais un solde nul).
/// </summary>
public sealed record CockpitCashFact(decimal Balance, decimal ChargesOver90Days, int TreasuryLineCount)
{
    public static CockpitCashFact Empty { get; } = new(0m, 0m, 0);
}

/// <summary>Les seuils du cockpit (configurables, valeurs par defaut documentees).</summary>
public sealed record CockpitThresholds(
    decimal DsoThresholdDays,
    decimal? GopParTarget,
    decimal CashCoverageTargetDays,
    decimal PaymentOrderApprovalThreshold);

/// <summary>Les reglages du cockpit lus dans la configuration (section <c>Pilotage:Cockpit</c>).</summary>
public sealed record GroupCockpitOptions(decimal CashCoverageTargetDays, decimal PaymentOrderApprovalThreshold)
{
    public const decimal DefaultCashCoverageTargetDays = 60m;

    public const decimal DefaultPaymentOrderApprovalThreshold = 1_000_000m;

    public static GroupCockpitOptions Default { get; } = new(DefaultCashCoverageTargetDays, DefaultPaymentOrderApprovalThreshold);
}

/// <summary>
/// LES FENETRES DU COCKPIT. La periode est le mois, le trimestre ou l'annee civils qui contiennent
/// la date de reference ; la fenetre d'analyse est celle du tableau du PDG
/// (<see cref="GroupOverviewWindows.Analysis"/> : arretee a la veille), N-1 la meme fenetre un an
/// plus tot. Les nuits restantes vont du lendemain de la fenetre d'analyse a la fin de la periode.
/// </summary>
public static class GroupCockpitWindows
{
    /// <summary>Jours du rythme de l'atterrissage.</summary>
    public const int RunRateDays = 28;

    /// <summary>Jours des charges moyennes de la tresorerie.</summary>
    public const int CashChargeDays = 90;

    public static DirectionalWindow Period(CockpitPeriodKind kind, DateOnly reference)
    {
        return kind switch
        {
            CockpitPeriodKind.Quarter => Quarter(reference),
            CockpitPeriodKind.Year => new DirectionalWindow(new DateOnly(reference.Year, 1, 1), new DateOnly(reference.Year, 12, 31)),
            _ => new DirectionalWindow(
                new DateOnly(reference.Year, reference.Month, 1),
                new DateOnly(reference.Year, reference.Month, 1).AddMonths(1).AddDays(-1))
        };
    }

    /// <summary>
    /// Les nuits encore a vendre : d'aujourd'hui (ou du debut d'une periode a venir) a la fin de la
    /// periode ; null quand la periode est close.
    /// </summary>
    public static DirectionalWindow? Remaining(DirectionalWindow period, DateOnly today)
    {
        if (period.To < today)
        {
            return null;
        }

        return new DirectionalWindow(period.From >= today ? period.From : today, period.To);
    }

    public static DirectionalWindow RunRate(DirectionalWindow analysis) =>
        new(analysis.To.AddDays(-(RunRateDays - 1)), analysis.To);

    private static DirectionalWindow Quarter(DateOnly reference)
    {
        var firstMonth = ((reference.Month - 1) / 3 * 3) + 1;
        var first = new DateOnly(reference.Year, firstMonth, 1);
        return new DirectionalWindow(first, first.AddMonths(3).AddDays(-1));
    }
}
