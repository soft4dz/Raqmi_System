using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le tableau de bord directionnel (module 24) : six tuiles, les alertes du jour, une ligne par
/// unite du perimetre de l'appelant et la serie de 30 jours du graphe principal.
///
/// Toute valeur absente est null - jamais zero : zero est une mesure, null dit « je ne sais
/// pas » et la raison voyage dans <see cref="DirectionalTile.Notes"/>.
/// </summary>
public sealed record DirectionalDashboardResponse(
    DateOnly BusinessDate,
    DirectionalPeriod Period,
    DateOnly From,
    DateOnly To,
    string ComparisonLabel,
    DateOnly ComparisonFrom,
    DateOnly ComparisonTo,
    DateOnly PreviousYearFrom,
    DateOnly PreviousYearTo,
    string? HotelUnitCode,
    int UnitCount,
    IReadOnlyCollection<DirectionalTile> Tiles,
    IReadOnlyCollection<DirectionalAlert> Alerts,
    IReadOnlyCollection<DirectionalUnitRow> Units,
    IReadOnlyCollection<DirectionalChartPoint> GroupSeries,
    DirectionalBudgetMonth BudgetMonth,
    PilotageRatio? CollectionRate = null,
    PilotageBudgetToDate? BudgetToDate = null);

/// <summary>Codes stables des six tuiles, dans leur ordre d'affichage.</summary>
public static class DirectionalTileCodes
{
    public const string Revenue = "REVENUE";
    public const string Occupancy = "OCCUPANCY";
    public const string Adr = "ADR";
    public const string RevPar = "REVPAR";
    public const string CashIn = "CASH_IN";
    public const string Dso = "DSO";
}

public enum DirectionalValueKind
{
    Amount = 1,

    Percent = 2,

    Days = 3
}

/// <summary>
/// Une tuile : la valeur de la periode, la valeur de la comparaison courte (J-7, M-1 ou periode
/// precedente) et celle de N-1, chacune avec son ecart relatif (regle <c>KpiMath.Variation</c> :
/// null quand la reference est nulle ou absente). <see cref="Withheld"/> : chiffre retenu faute
/// de lecture du module source (tresorerie, creances).
/// </summary>
public sealed record DirectionalTile(
    string Code,
    string Label,
    DirectionalValueKind Kind,
    KpiPolarity Polarity,
    decimal? Value,
    KpiQuality Quality,
    IReadOnlyCollection<string> Notes,
    decimal? ComparisonValue,
    decimal? ComparisonVariancePercent,
    decimal? PreviousYearValue,
    decimal? PreviousYearVariancePercent,
    bool Withheld = false);

/// <summary>L'etat de la saisie d'une unite a la date choisie (pastille « Saisie »).</summary>
public enum DirectionalEntryState
{
    Missing = 0,

    Draft = 1,

    Submitted = 2,

    Validated = 3,

    Rejected = 4
}

/// <summary>
/// Une unite : saisie a la date, CA valide et provisoire de la periode, occupation / ADR /
/// RevPAR du moteur KPI, ecart de CA valide contre la comparaison courte, budget du mois et
/// sparkline de 30 jours.
/// </summary>
public sealed record DirectionalUnitRow(
    string HotelUnitCode,
    string HotelUnitName,
    bool IsActive,
    DirectionalEntryState EntryState,
    decimal? ValidatedRevenue,
    decimal SubmittedRevenue,
    decimal? OccupancyRatePercent,
    decimal? Adr,
    decimal? RevPar,
    IReadOnlyCollection<string> Notes,
    decimal? ComparisonValidatedRevenue,
    decimal? ComparisonVariancePercent,
    decimal? BudgetMonthTarget,
    decimal? BudgetMonthRevenue,
    decimal? BudgetAchievementPercent,
    IReadOnlyCollection<DirectionalSeriesPoint> Sparkline,
    decimal? ConfirmedReceipts = null,
    decimal? CollectionRatePercent = null,
    decimal? BudgetToDateTarget = null,
    decimal? BudgetToDateAchievementPercent = null);

/// <summary>Un jour d'une serie d'unite : CA valide (null sans recette validee) et occupation.</summary>
public sealed record DirectionalSeriesPoint(
    DateOnly Date,
    decimal? ValidatedRevenue,
    decimal? OccupancyRatePercent);

/// <summary>
/// Un jour du graphe principal : CA valide du perimetre ce jour-la, le meme sept jours plus tot
/// et un an plus tot. Null quand aucune recette validee n'existe ce jour-la.
/// </summary>
public sealed record DirectionalChartPoint(
    DateOnly Date,
    decimal? ValidatedRevenue,
    decimal? WeekBeforeValidatedRevenue,
    decimal? YearBeforeValidatedRevenue);

/// <summary>
/// Le mois de la colonne budget : la colonne rapporte le CA valide du 1er du mois a la date a
/// l'objectif du MOIS ENTIER (regle du PDG et du moteur KPI) ; tant que le mois n'est pas fini,
/// l'ecran le dit.
/// </summary>
public sealed record DirectionalBudgetMonth(
    DateOnly MonthStart,
    int DaysElapsed,
    int DaysInMonth,
    bool IsComplete);

public enum DirectionalAlertType
{
    MissingEntry = 1,

    RevenueDrop = 2,

    RejectedRevenue = 3,

    UnclosedDays = 4,

    CollectionGap = 5
}

/// <summary>
/// Une alerte du jour, dite en clair, rattachee a une unite - ou au perimetre entier
/// (<see cref="HotelUnitCode"/> null : ecart CA / encaissements du perimetre).
/// </summary>
public sealed record DirectionalAlert(
    DirectionalAlertType Type,
    string? HotelUnitCode,
    string? HotelUnitName,
    string Message,
    int? Count,
    decimal? VariancePercent);

/// <summary>
/// Le detail d'une unite a une date : la recette du jour ventilee par categorie, ses trois
/// indicateurs d'hebergement et la serie de 30 jours (CA valide et occupation).
/// </summary>
public sealed record DirectionalUnitDetailResponse(
    DateOnly BusinessDate,
    string HotelUnitCode,
    string HotelUnitName,
    DirectionalEntryState EntryState,
    decimal? EntryTotal,
    string? RejectionReason,
    IReadOnlyCollection<DirectionalCategoryAmount> Categories,
    decimal? OccupancyRatePercent,
    decimal? Adr,
    decimal? RevPar,
    IReadOnlyCollection<string> Notes,
    IReadOnlyCollection<DirectionalSeriesPoint> Series);

public sealed record DirectionalCategoryAmount(string CategoryCode, string CategoryLabel, decimal Amount);

/// <summary>Un fichier exporte (Excel ou PDF) du tableau directionnel.</summary>
public sealed record DirectionalExportFile(string FileName, string ContentType, byte[] Content);

public enum DirectionalExportFormat
{
    Xlsx = 1,

    Pdf = 2
}
