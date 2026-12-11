using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord du PDG (module 24.2, route <c>pilotage/group-dashboard/v2</c>) : le groupe
/// - ou le perimetre de l'appelant - sur une periode, compare a N-1 et au budget, en sections
/// d'indicateurs du moteur KPI, avec le classement des unites, les series mensuelles de l'annee
/// et les alertes de direction.
///
/// LA FENETRE D'ANALYSE. Une periode encore en cours est ARRETEE A LA VEILLE (jour metier
/// d'Alger) : <see cref="AnalysisTo"/> vaut alors la veille, et N-1 est la meme fenetre un an
/// plus tot (« a date ») - comparer neuf jours de decembre a tout decembre N-1 ferait lire une
/// chute qui n'existe pas. <see cref="InProgress"/> le dit ; une periode passee est lue entiere.
///
/// Toute valeur absente est null - jamais zero - et la raison voyage dans les notes de
/// l'indicateur. Un indicateur que le profil n'a pas le droit de lire est
/// <see cref="GroupIndicator.Withheld"/> (valeur null, raison donnee) ; une section dont tous
/// les indicateurs sont retenus est <see cref="GroupSection.Withheld"/>, et l'ecran la masque.
/// </summary>
public sealed record GroupOverviewResponse(
    DateOnly From,
    DateOnly To,
    DateOnly AnalysisTo,
    bool InProgress,
    DateOnly PreviousYearFrom,
    DateOnly PreviousYearTo,
    string? HotelUnitCode,
    bool IsGroupWide,
    int UnitCount,
    IReadOnlyCollection<GroupSection> Sections,
    IReadOnlyCollection<GroupOverviewUnitRow> Units,
    IReadOnlyCollection<GroupOverviewAlert> Alerts,
    GroupOverviewCharts Charts,
    GroupBudgetElapsed Budget,
    PilotageBudgetToDate? BudgetToDate = null);

/// <summary>Codes stables des sections, dans leur ordre d'affichage.</summary>
public static class GroupSectionCodes
{
    public const string Activity = "ACTIVITY";
    public const string Lodging = "LODGING";
    public const string Cash = "CASH";
    public const string Profitability = "PROFITABILITY";
    public const string Workforce = "WORKFORCE";
    public const string GuestsAndFood = "GUESTS_FB";
}

/// <summary>
/// Le module source dont un indicateur lit les donnees, au-dela de l'exploitation que
/// dashboard.read ouvre deja (recettes, hebergement, budget) : c'est lui qui decide si le
/// profil peut le lire (voir <see cref="PilotageFigureAccess"/>).
/// </summary>
public enum GroupFigureSource
{
    Operations = 0,

    Treasury = 1,

    Receivables = 2,

    Accounting = 3,

    HumanResources = 4,

    Inventory = 5,

    Crm = 6
}

/// <summary>Une section titree d'indicateurs (Activite et CA, Hebergement, Tresorerie...).</summary>
public sealed record GroupSection(
    string Code,
    string Title,
    IReadOnlyCollection<GroupIndicator> Indicators,
    bool Withheld = false);

/// <summary>
/// Un indicateur de section : la valeur de la fenetre d'analyse, celle de N-1 et l'ecart relatif
/// (<c>KpiMath.Variation</c>, null quand la reference manque ou vaut zero), l'objectif budgete et
/// le taux de realisation quand un budget fige couvre la periode, la part du total pour une
/// ventilation. <see cref="Code"/> est le code du catalogue KPI, sauf pour le provisoire.
/// </summary>
public sealed record GroupIndicator(
    string Code,
    string Label,
    KpiUnit Unit,
    KpiPolarity Polarity,
    GroupFigureSource Source,
    decimal? Value,
    KpiQuality Quality,
    IReadOnlyCollection<string> Notes,
    decimal? PreviousYearValue,
    decimal? PreviousYearVariancePercent,
    decimal? BudgetTarget = null,
    decimal? BudgetAchievementPercent = null,
    decimal? SharePercent = null,
    bool Withheld = false);

/// <summary>
/// Une unite du classement : CA valide et part du groupe, ecart a N-1 (memes jours), occupation,
/// ADR, RevPAR et TRevPAR du moteur, budget realise, encaissements (tresorerie) et journees non
/// cloturees. Le GOP n'y figure pas : les ecritures comptables ne portent pas d'unite, le moteur ne
/// le rend qu'au niveau du groupe.
/// </summary>
public sealed record GroupOverviewUnitRow(
    string HotelUnitCode,
    string HotelUnitName,
    bool IsActive,
    decimal? ValidatedRevenue,
    decimal? GroupSharePercent,
    decimal? PreviousYearValidatedRevenue,
    decimal? PreviousYearVariancePercent,
    decimal? OccupancyRatePercent,
    decimal? Adr,
    decimal? RevPar,
    decimal? TRevPar,
    decimal? BudgetTarget,
    decimal? BudgetAchievementPercent,
    decimal? ConfirmedReceipts,
    int UnclosedDayCount,
    IReadOnlyCollection<string> Notes,
    decimal? CollectionRatePercent = null);

public enum GroupOverviewAlertType
{
    UnclosedDays = 1,

    PendingValidation = 2,

    OverdueInvoices = 3,

    BudgetBehind = 4,

    RevenueDecline = 5,

    DsoAboveThreshold = 6,

    CommittedOutflowAboveInflow = 7,

    CollectionGap = 8
}

/// <summary>
/// Une alerte de direction, dite en clair. <see cref="HotelUnitCode"/> est null pour une alerte
/// du perimetre entier (budget du groupe, DSO, tresorerie).
/// </summary>
public sealed record GroupOverviewAlert(
    GroupOverviewAlertType Type,
    GroupAlertSeverity Severity,
    string? HotelUnitCode,
    string? HotelUnitName,
    string Message,
    int? Count,
    decimal? Value);

/// <summary>
/// Les series des graphes : les douze mois de l'annee de fin de periode (CA valide, N-1, objectif
/// budgete, occupation et occupation N-1) et la ventilation du CA de la fenetre par categorie.
/// </summary>
public sealed record GroupOverviewCharts(
    int Year,
    IReadOnlyCollection<GroupMonthPoint> Months,
    IReadOnlyCollection<GroupCategoryShare> Categories);

/// <summary>
/// Un mois de l'annee. Le CA s'arrete a la veille pour le mois en cours ; un mois a venir n'a ni
/// CA ni occupation (null, jamais zero) mais garde son objectif.
/// </summary>
public sealed record GroupMonthPoint(
    int Month,
    decimal? ValidatedRevenue,
    decimal? PreviousYearValidatedRevenue,
    decimal? BudgetTarget,
    decimal? OccupancyRatePercent,
    decimal? PreviousYearOccupancyRatePercent,
    bool IsPartial);

public sealed record GroupCategoryShare(string Code, string Label, decimal Amount, decimal? SharePercent);

/// <summary>
/// Le temps ecoule de la base budgetaire : jours de la fenetre d'analyse rapportes aux jours des
/// mois qu'elle touche (l'objectif est celui des mois entiers). C'est la reference de l'alerte
/// « budget en retard ».
/// </summary>
public sealed record GroupBudgetElapsed(
    int ElapsedDays,
    int BudgetDays,
    decimal ElapsedSharePercent);

/// <summary>Un fichier exporte (Excel ou PDF) du tableau du PDG.</summary>
public sealed record GroupOverviewExportFile(string FileName, string ContentType, byte[] Content);
