using System.Globalization;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le taux d'encaissement et sa regle d'alerte, partages par le tableau directionnel, le tableau
/// du PDG et le rapport quotidien. LE TAUX N'EST PAS RECALCULE ICI : c'est la mesure
/// <see cref="KpiCodes.CollectionRate"/> du moteur KPI (encaissements confirmes / CA valide x 100,
/// sur les memes faits restreints a la fenetre et au perimetre).
///
/// L'ALERTE « ECART CA / ENCAISSEMENTS » (reprise de Hotel Metrics, sur le CA VALIDE seulement) :
/// |CA valide - encaissements| / CA valide &gt; 25 %, c'est-a-dire un taux d'encaissement
/// inferieur a 75 % ou superieur a 125 %. Elle n'est levee que si le taux est mesurable (CA valide
/// non nul) : sans CA, il n'y a pas d'ecart a constater, seulement une donnee manquante.
/// </summary>
public static class CollectionRateRules
{
    /// <summary>Seuil de l'alerte : ecart relatif entre CA valide et encaissements, en pour cent.</summary>
    public const decimal GapAlertThresholdPercent = 25m;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>L'ecart relatif |CA - encaissements| / CA x 100, lu sur le taux ; null sans taux.</summary>
    public static decimal? GapPercent(decimal? collectionRatePercent)
    {
        return collectionRatePercent is { } rate ? KpiMath.Round(Math.Abs(100m - rate)) : null;
    }

    /// <summary>Vrai quand l'ecart depasse strictement le seuil (25 % pile ne declenche pas).</summary>
    public static bool IsGapAlert(decimal? collectionRatePercent)
    {
        return GapPercent(collectionRatePercent) is { } gap && gap > GapAlertThresholdPercent;
    }

    /// <summary>La phrase de l'alerte, avec les deux montants pour qu'elle se verifie a la main.</summary>
    public static string GapMessage(decimal collectionRatePercent, decimal? revenue, decimal? receipts)
    {
        return string.Format(
            French,
            "Écart CA validé / encaissements de {0:N1} % (taux d'encaissement {1:N1} % : {2:N2} encaissés pour {3:N2} de CA validé).",
            GapPercent(collectionRatePercent) ?? 0m,
            collectionRatePercent,
            receipts ?? 0m,
            revenue ?? 0m);
    }

    /// <summary>
    /// Le taux d'une mesure du moteur, porte avec ses deux termes et ses notes ; la note de CA
    /// partiel du perimetre s'ajoute (un taux calcule sur 3 unites sur 5 est partiel lui aussi).
    /// </summary>
    public static PilotageRatio ToRatio(KpiMeasure measure, KpiMeasure? validatedRevenue = null)
    {
        ArgumentNullException.ThrowIfNull(measure);

        var notes = new List<string>(measure.MissingData);

        if (validatedRevenue is { Quality: KpiQuality.Partial } && measure.Value is not null)
        {
            notes.AddRange(validatedRevenue.MissingData);
        }

        return new PilotageRatio(
            measure.Value,
            measure.Numerator,
            measure.Denominator,
            notes.Distinct(StringComparer.Ordinal).ToArray());
    }
}

/// <summary>
/// Un rapport affiche par les tableaux de pilotage (taux d'encaissement) : la valeur en pour cent,
/// ses deux termes pour la verification, les valeurs de comparaison (J-7 / M-1 / periode
/// precedente et N-1) quand l'ecran en a, et les raisons d'une valeur absente. Null, jamais zero,
/// quand le rapport n'est pas mesurable. <see cref="Withheld"/> : retenu faute de droit de lecture
/// du module source (tresorerie).
/// </summary>
public sealed record PilotageRatio(
    decimal? Value,
    decimal? Numerator,
    decimal? Denominator,
    IReadOnlyCollection<string> Notes,
    decimal? ComparisonValue = null,
    decimal? PreviousYearValue = null,
    bool Withheld = false)
{
    /// <summary>Le meme rapport, retenu : toutes les valeurs a null, la raison dite.</summary>
    public PilotageRatio Withhold(string reason) => new(null, null, null, [reason], null, null, true);
}

/// <summary>
/// La realisation du budget DE LA PERIODE affichee (jauge « Réalisation du budget », rapport
/// quotidien) : CA valide de la fenetre rapporte au budget a date de la meme fenetre - pour chaque
/// mois touche, l'objectif du mois x jours couverts / jours du mois (regle du cockpit,
/// <see cref="GroupCockpitCalculator.BudgetToDate"/>). Jamais l'objectif annuel pour une periode
/// plus courte (defaut releve dans Hotel Metrics). Null quand aucun plan fige ne couvre la fenetre.
/// </summary>
public sealed record PilotageBudgetToDate(
    decimal? Revenue,
    decimal? Target,
    decimal? AchievementPercent,
    IReadOnlyCollection<string> Notes)
{
    public const string NoBudget = "Aucun plan budgétaire approuvé ne couvre la période : pas d'objectif à date.";

    /// <summary>Le budget a date des unites lues sur la fenetre, a partir des objectifs mensuels du moteur.</summary>
    public static decimal? TargetFor(
        IReadOnlyCollection<KpiBudgetTargetFact> targets,
        IReadOnlySet<string> unitCodes,
        DirectionalWindow window)
    {
        ArgumentNullException.ThrowIfNull(targets);

        return GroupCockpitCalculator.BudgetToDate(
            targets.Select(target => new CockpitBudgetLineFact(target.HotelUnitCode, target.Year, target.Month, string.Empty, target.AmountTarget)).ToArray(),
            unitCodes,
            window,
            null);
    }

    public static PilotageBudgetToDate Build(KpiMeasure revenue, decimal? target)
    {
        ArgumentNullException.ThrowIfNull(revenue);

        if (target is null)
        {
            return new PilotageBudgetToDate(revenue.Value, null, null, [NoBudget]);
        }

        if (revenue.Value is not { } value)
        {
            return new PilotageBudgetToDate(null, target, null, revenue.MissingData);
        }

        return new PilotageBudgetToDate(
            value,
            target,
            target.Value > 0m ? KpiMath.Percent(value, target.Value) : null,
            revenue.MissingData);
    }
}
