namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// La periode lue par le tableau de bord directionnel, toujours ARRETEE a la date choisie :
/// le jour lui-meme, le mois a date (du 1er du mois a la date) ou l'annee a date (du 1er janvier
/// a la date). Le grain decide aussi de la fenetre de comparaison courte (voir
/// <see cref="DirectionalWindows"/>).
/// </summary>
public enum DirectionalPeriod
{
    Day = 1,

    MonthToDate = 2,

    YearToDate = 3
}

/// <summary>Une fenetre de dates, bornes incluses.</summary>
public sealed record DirectionalWindow(DateOnly From, DateOnly To)
{
    public int DayCount => To.DayNumber - From.DayNumber + 1;

    public bool Contains(DateOnly date) => date >= From && date <= To;
}

/// <summary>
/// LES FENETRES DU TABLEAU DIRECTIONNEL - une seule definition, partagee par le service (qui
/// charge les faits de chaque fenetre) et par le calculateur (qui les relit).
///
/// Comparaison courte, selon la periode :
/// - Jour : J-7, le meme jour de la semaine precedente (un lundi se compare a un lundi : comparer
///   a la veille melangerait semaine et week-end) ;
/// - Mois a date : M-1 a date, du 1er du mois precedent au meme quantieme (borne a la fin du mois
///   precedent : le 31 mars se compare au 1er-28 fevrier) ;
/// - Annee a date : la periode precedente de meme longueur, qui finit la veille du 1er janvier
///   (comparer l'annee a date a l'annee a date d'il y a une semaine ne mesurerait que la semaine).
///
/// N-1 : la meme fenetre un an plus tot, regle unique du moteur KPI et du dashboard PDG
/// (<c>KpiMath.PreviousYearPeriod</c> : le 29 fevrier devient le 28).
///
/// Series des graphes : les 30 jours finissant a la date ; leur superposition J-7 est la meme
/// serie decalee de 7 jours, leur superposition N-1 la meme serie un an plus tot.
/// </summary>
public static class DirectionalWindows
{
    public const int SeriesDays = 30;

    public const int WeekShiftDays = 7;

    public static DirectionalWindow Current(DateOnly date, DirectionalPeriod period)
    {
        return period switch
        {
            DirectionalPeriod.MonthToDate => new DirectionalWindow(new DateOnly(date.Year, date.Month, 1), date),
            DirectionalPeriod.YearToDate => new DirectionalWindow(new DateOnly(date.Year, 1, 1), date),
            _ => new DirectionalWindow(date, date)
        };
    }

    public static DirectionalWindow Comparison(DateOnly date, DirectionalPeriod period)
    {
        switch (period)
        {
            case DirectionalPeriod.MonthToDate:
            {
                // AddMonths borne le quantieme a la fin du mois precedent.
                var to = date.AddMonths(-1);
                return new DirectionalWindow(new DateOnly(to.Year, to.Month, 1), to);
            }

            case DirectionalPeriod.YearToDate:
            {
                var current = Current(date, period);
                var to = current.From.AddDays(-1);
                return new DirectionalWindow(to.AddDays(-(current.DayCount - 1)), to);
            }

            default:
            {
                var shifted = date.AddDays(-WeekShiftDays);
                return new DirectionalWindow(shifted, shifted);
            }
        }
    }

    public static string ComparisonLabel(DirectionalPeriod period)
    {
        return period switch
        {
            DirectionalPeriod.MonthToDate => "M-1",
            DirectionalPeriod.YearToDate => "période précédente",
            _ => "J-7"
        };
    }

    public static DirectionalWindow PreviousYear(DirectionalWindow window)
    {
        var (from, to) = Domain.Kpi.KpiMath.PreviousYearPeriod(window.From, window.To);
        return new DirectionalWindow(from, to);
    }

    /// <summary>Les 30 jours finissant a la date (serie des graphes).</summary>
    public static DirectionalWindow Series(DateOnly date)
    {
        return new DirectionalWindow(date.AddDays(-(SeriesDays - 1)), date);
    }

    /// <summary>Le mois de la date, du 1er a la date : la fenetre de la colonne budget.</summary>
    public static DirectionalWindow BudgetMonth(DateOnly date)
    {
        return new DirectionalWindow(new DateOnly(date.Year, date.Month, 1), date);
    }

    /// <summary>
    /// La fenetre de chargement « proche » : tout ce que le calculateur relit autour de la date
    /// (periode, comparaison courte, mois du budget, serie et sa superposition J-7).
    /// </summary>
    public static DirectionalWindow RecentLoad(DateOnly date, DirectionalPeriod period)
    {
        var current = Current(date, period);
        var comparison = Comparison(date, period);
        var series = Series(date);
        var from = Min(Min(current.From, comparison.From), Min(series.From.AddDays(-WeekShiftDays), BudgetMonth(date).From));
        return new DirectionalWindow(from, date);
    }

    /// <summary>La fenetre de chargement N-1 : la periode N-1 et la serie N-1.</summary>
    public static DirectionalWindow PreviousYearLoad(DateOnly date, DirectionalPeriod period)
    {
        var previous = PreviousYear(Current(date, period));
        var series = PreviousYear(Series(date));
        return new DirectionalWindow(Min(previous.From, series.From), Max(previous.To, series.To));
    }

    public static bool TryParsePeriod(string? value, out DirectionalPeriod period)
    {
        period = DirectionalPeriod.Day;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "day":
            case "jour":
                period = DirectionalPeriod.Day;
                return true;
            case "mtd":
            case "month":
            case "monthtodate":
                period = DirectionalPeriod.MonthToDate;
                return true;
            case "ytd":
            case "year":
            case "yeartodate":
                period = DirectionalPeriod.YearToDate;
                return true;
            default:
                return false;
        }
    }

    public static string ToQueryValue(DirectionalPeriod period)
    {
        return period switch
        {
            DirectionalPeriod.MonthToDate => "mtd",
            DirectionalPeriod.YearToDate => "ytd",
            _ => "day"
        };
    }

    public static string ToFrench(DirectionalPeriod period)
    {
        return period switch
        {
            DirectionalPeriod.MonthToDate => "Mois à date",
            DirectionalPeriod.YearToDate => "Année à date",
            _ => "Jour"
        };
    }

    private static DateOnly Min(DateOnly left, DateOnly right) => left < right ? left : right;

    private static DateOnly Max(DateOnly left, DateOnly right) => left > right ? left : right;
}
