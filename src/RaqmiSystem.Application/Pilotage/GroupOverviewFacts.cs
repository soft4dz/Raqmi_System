using RaqmiSystem.Application.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Tout ce que le calculateur du PDG relit, rapatrie par le service :
/// - <see cref="Units"/> : les unites lues, DEJA restreintes au perimetre de l'appelant et au
///   filtre d'unite ;
/// - <see cref="IsGroupWide"/> : vrai pour un compte global sans filtre d'unite - seul cas ou les
///   indicateurs « groupe » (ordres de paiement, ecritures comptables, qui ne portent pas d'unite)
///   ont un sens ;
/// - <see cref="Current"/> / <see cref="PreviousYear"/> : les faits COMPLETS du moteur KPI sur la
///   fenetre d'analyse et sur la meme fenetre un an plus tot (<c>KpiFactLoader.LoadAsync</c>) ;
/// - <see cref="Year"/> / <see cref="PreviousYearSeries"/> : les faits d'exploitation de l'annee
///   des graphes et de l'annee precedente (<c>KpiFactLoader.LoadOperatingAsync</c>) ;
/// - <see cref="SubmittedRevenues"/> : les recettes Soumises de la periode (alerte 48 h, provisoire) ;
/// - <see cref="ClosedDays"/> : les clotures de la periode ;
/// - <see cref="DsoThresholdDays"/> : le seuil critique du DSO (bibliotheque KPI, sinon 60 jours).
/// Les faits peuvent deborder du perimetre : le calculateur ne lit que les unites de
/// <see cref="Units"/>.
/// </summary>
public sealed record GroupOverviewFacts(
    IReadOnlyCollection<DirectionalUnitInfo> Units,
    bool IsGroupWide,
    KpiFactSet Current,
    KpiFactSet PreviousYear,
    KpiFactSet Year,
    KpiFactSet PreviousYearSeries,
    IReadOnlyCollection<GroupRevenueFact> SubmittedRevenues,
    IReadOnlyCollection<GroupClosedDayFact> ClosedDays,
    decimal DsoThresholdDays);

/// <summary>
/// LES FENETRES DU PDG - une seule definition, partagee par le service (qui charge) et le
/// calculateur (qui relit).
///
/// - Fenetre d'analyse : [du, au] pour une periode passee ; une periode en cours est arretee a la
///   VEILLE du jour metier (la journee du jour n'est pas encore saisie). Une periode qui commence
///   aujourd'hui ou plus tard se lit sur son premier jour (rien n'est encore realise).
/// - N-1 : la fenetre d'analyse un an plus tot (<c>KpiMath.PreviousYearPeriod</c>), donc « a
///   date » pour une periode en cours.
/// - Base budgetaire : les mois entiers que touche la fenetre d'analyse (regle du moteur KPI et
///   du PDG : l'objectif est mensuel, un mois entame compte en entier).
/// - Graphes : les douze mois de l'annee de fin de periode, coupes a la veille.
/// </summary>
public static class GroupOverviewWindows
{
    /// <summary>Fenetre maximale d'une demande (le calcul de l'occupation est jour par jour).</summary>
    public const int MaxWindowDays = 366;

    public static DirectionalWindow Analysis(DateOnly from, DateOnly to, DateOnly today)
    {
        if (to < today)
        {
            return new DirectionalWindow(from, to);
        }

        var yesterday = today.AddDays(-1);
        return new DirectionalWindow(from, yesterday >= from ? yesterday : from);
    }

    public static DirectionalWindow PreviousYear(DirectionalWindow window) => DirectionalWindows.PreviousYear(window);

    public static DirectionalWindow BudgetBase(DirectionalWindow analysis)
    {
        var first = new DateOnly(analysis.From.Year, analysis.From.Month, 1);
        var lastMonth = new DateOnly(analysis.To.Year, analysis.To.Month, 1);
        return new DirectionalWindow(first, lastMonth.AddMonths(1).AddDays(-1));
    }

    public static DirectionalWindow ChartYear(int year) => new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
}
