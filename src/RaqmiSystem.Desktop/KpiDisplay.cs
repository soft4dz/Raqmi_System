using System.Globalization;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Mise en forme commune des indicateurs du moteur KPI : l'ecran Bibliotheque KPI et les
/// panneaux d'indicateurs des tableaux de bord (directionnel, PDG, cockpit DEC) affichent une
/// valeur, une tendance ou un verdict de la meme facon. Aucune regle de calcul ici : tout
/// arrive fait de /api/v1/kpis, ces fonctions ne font que l'ecrire.
/// </summary>
internal static class KpiDisplay
{
    /// <summary>
    /// Le formatage suit l'unite declaree par le catalogue - et une valeur absente est TOUJOURS
    /// un tiret, jamais un zero : zero signifie "mesuré et nul", le tiret "la question ne se
    /// pose pas ou il manque une donnée", et les confondre est exactement ce que le moteur
    /// s'interdit.
    /// </summary>
    internal static string FormatValue(decimal? value, KpiUnit unit, CultureInfo culture)
    {
        if (value is null)
        {
            return "—";
        }

        return unit switch
        {
            KpiUnit.Currency => value.Value.ToString("N2", culture),
            KpiUnit.Percentage => string.Format(culture, "{0:N1} %", value.Value),
            KpiUnit.Count or KpiUnit.Nights => value.Value.ToString("N0", culture),
            KpiUnit.Days or KpiUnit.Hours or KpiUnit.Score => value.Value.ToString("N1", culture),
            _ => value.Value.ToString("N2", culture)
        };
    }

    internal static string FormatSignedPercent(decimal? value, CultureInfo culture)
    {
        return value is null
            ? "—"
            : string.Format(culture, "{0}{1:N1} %", value.Value > 0 ? "+" : string.Empty, value.Value);
    }

    internal static string BuildTrendText(KpiMeasureResponse measure, CultureInfo culture)
    {
        var glyph = measure.Trend switch
        {
            KpiTrend.Up => "▲",
            KpiTrend.Down => "▼",
            KpiTrend.Flat => "▬",
            _ => string.Empty
        };

        return measure.PreviousVariancePercent is null
            ? glyph
            : $"{glyph} {FormatSignedPercent(measure.PreviousVariancePercent, culture)} vs N-1";
    }

    internal static string BuildHealthLabel(KpiHealth health)
    {
        return health switch
        {
            KpiHealth.Favorable => "Favorable",
            KpiHealth.Watch => "Vigilance",
            KpiHealth.Critical => "Critique",
            _ => string.Empty
        };
    }

    internal static string BuildQualityLabel(KpiQuality quality)
    {
        return quality switch
        {
            KpiQuality.Valid => "Complète",
            KpiQuality.Partial => "Partielle",
            KpiQuality.MissingData => "Donnée manquante",
            _ => "Sans objet"
        };
    }

    /// <summary>
    /// L'infobulle qui rend un chiffre discutable : la formule, ce qui est compte exactement,
    /// et - quand la valeur manque - la raison, telle que le serveur l'a donnee.
    /// </summary>
    internal static string BuildMeasureTooltip(KpiMeasureResponse measure)
    {
        var parts = new List<string>
        {
            measure.Name,
            "Formule : " + measure.Formula,
            "Compté : " + measure.SourceDetail
        };

        if (measure.MissingData.Count > 0)
        {
            parts.Add(string.Join(Environment.NewLine, measure.MissingData));
        }

        return string.Join(Environment.NewLine + Environment.NewLine, parts);
    }

    /// <summary>
    /// La couleur d'une tendance depend du SENS DE LECTURE de l'indicateur : un food cost qui
    /// monte est une fleche rouge, une occupation qui monte une fleche verte. La combinaison
    /// est faite ici, sur la polarite renvoyee par le serveur - jamais devinee du nom.
    ///
    /// Rend le NOM de la couleur du theme, pas la couleur : l'ecran la pose par
    /// <see cref="ThemeKey"/>, et elle suit ainsi la bascule clair / sombre.
    /// </summary>
    internal static string ResolveTrendBrushKey(KpiMeasureResponse measure)
    {
        if (measure.Trend is KpiTrend.Unknown or KpiTrend.Flat
            || measure.Polarity == KpiPolarity.Neutral)
        {
            return "TextMutedBrush";
        }

        var improving = (measure.Trend == KpiTrend.Up) == (measure.Polarity == KpiPolarity.HigherIsBetter);

        return improving ? "StatusValidatedForegroundBrush" : "StatusRejectedForegroundBrush";
    }

    internal static string ResolveHealthBrushKey(KpiHealth health)
    {
        return health switch
        {
            KpiHealth.Favorable => "StatusValidatedForegroundBrush",
            KpiHealth.Watch => "StatusSubmittedForegroundBrush",
            KpiHealth.Critical => "StatusRejectedForegroundBrush",
            _ => "TextMutedBrush"
        };
    }
}
