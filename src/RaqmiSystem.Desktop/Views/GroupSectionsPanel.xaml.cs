using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Desktop.Controls;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Les sections du tableau du PDG : une carte titree et repliable par section, une tuile par
/// indicateur. Lecture pure : la valeur, l'ecart N-1, la realisation du budget et la part du CA
/// sont ceux du serveur ; la vue ne choisit que la teinte (selon le sens de lecture de
/// l'indicateur) et les tirets. Une section entierement retenue (droit de lecture absent) n'est
/// pas affichee ; ses chiffres ne sont de toute facon pas transmis.
/// </summary>
public partial class GroupSectionsPanel : UserControl
{
    // L'etat replie survit a un rechargement : le PDG qui a replie la RH ne la voit pas revenir.
    private readonly HashSet<string> collapsedSections = new(StringComparer.Ordinal);

    public GroupSectionsPanel()
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
    }

    /// <summary>Affiche les sections lisibles ; null vide le panneau.</summary>
    public void Apply(GroupOverviewResponse? overview)
    {
        if (overview is null)
        {
            SectionsItemsControl.ItemsSource = null;
            return;
        }

        // Le taux d'encaissement (section Tresorerie) se lit aussi en sous-ligne des tuiles CA et
        // Encaissements ; retenu sans droit de lecture de la tresorerie, il n'apparait nulle part.
        var collection = overview.Sections
            .SelectMany(section => section.Indicators)
            .FirstOrDefault(indicator => indicator.Code == KpiCodes.CollectionRate && !indicator.Withheld);

        var withheldTitles = overview.Sections.Where(section => section.Withheld).Select(section => section.Title).ToArray();

        SectionsItemsControl.ItemsSource = overview.Sections
            .Where(section => !section.Withheld)
            .Select(section => new SectionDisplay(
                section.Code,
                section.Title,
                SectionCaption(section.Code, overview),
                section.Indicators.Select(indicator => BuildTile(indicator, collection)).ToArray(),
                !collapsedSections.Contains(section.Code)))
            .ToArray();

        HiddenSectionsText = withheldTitles.Length == 0
            ? string.Empty
            : "Sections non communiquées (droit de lecture du module source absent) : " + string.Join(", ", withheldTitles) + ".";
    }

    /// <summary>Phrase a afficher par l'hote quand des sections sont masquees, vide sinon.</summary>
    public string HiddenSectionsText { get; private set; } = string.Empty;

    private void SectionHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SectionDisplay section)
        {
            return;
        }

        section.IsExpanded = !section.IsExpanded;

        if (section.IsExpanded)
        {
            collapsedSections.Remove(section.Code);
        }
        else
        {
            collapsedSections.Add(section.Code);
        }
    }

    private static string SectionCaption(string code, GroupOverviewResponse overview)
    {
        return code switch
        {
            GroupSectionCodes.Activity => "Recettes validées, par catégorie, comparées à N-1 et au budget des mois couverts.",
            GroupSectionCodes.Lodging => "Indicateurs du moteur KPI sur les chambres actives du périmètre.",
            GroupSectionCodes.Cash => overview.IsGroupWide
                ? "Flux de la période, sorties engagées à venir (à partir d'aujourd'hui), créances à la fin de période."
                : "Les décaissements et sorties engagées ne sont pas rattachés à une unité : lisibles au niveau du groupe uniquement.",
            GroupSectionCodes.Profitability => "GOP et EBE tirés des écritures, selon le rattachement des comptes de la bibliothèque KPI (groupe uniquement).",
            GroupSectionCodes.Workforce => "Effectif, masse salariale et absentéisme des bulletins de paie de la période.",
            GroupSectionCodes.GuestsAndFood => "Satisfaction et fidélité des clients, coût matière de la restauration.",
            _ => string.Empty
        };
    }

    internal static TileDisplay BuildTile(GroupIndicator indicator, GroupIndicator? collectionRate = null)
    {
        var culture = CultureInfo.CurrentCulture;

        if (indicator.Withheld)
        {
            return new TileDisplay(
                indicator.Label,
                "—",
                "TextMutedBrush",
                "Non communiqué",
                "TextMutedBrush",
                string.Empty,
                string.Join(Environment.NewLine, indicator.Notes));
        }

        var tooltip = new List<string>();

        if (indicator.Quality == KpiQuality.Partial)
        {
            tooltip.Add("Valeur partielle (*).");
        }
        else if (indicator.Quality == KpiQuality.MissingData)
        {
            tooltip.Add("Donnée manquante : la valeur n'est pas calculable, elle n'est jamais remplacée par zéro.");
        }
        else if (indicator.Quality == KpiQuality.NotApplicable)
        {
            tooltip.Add("Sans objet sur ce périmètre.");
        }

        tooltip.AddRange(indicator.Notes);
        tooltip.Add("N-1 : " + Format(indicator.PreviousYearValue, indicator.Unit, culture));

        if (indicator.BudgetTarget is { } target)
        {
            tooltip.Add("Objectif des mois couverts : " + target.ToString("N2", culture));
        }

        var valueText = Format(indicator.Value, indicator.Unit, culture);

        if (indicator.Quality == KpiQuality.Partial && indicator.Value is not null)
        {
            valueText += " *";
        }

        var previousYearText = indicator.PreviousYearVariancePercent is null
            ? (indicator.PreviousYearValue is null ? "N-1 : —" : "N-1 : " + Format(indicator.PreviousYearValue, indicator.Unit, culture))
            : KpiDisplay.FormatSignedPercent(indicator.PreviousYearVariancePercent, culture) + " vs N-1";

        var secondary = new List<string>();

        if (indicator.BudgetAchievementPercent is { } achievement)
        {
            secondary.Add(string.Format(culture, "Budget réalisé : {0:N1} %", achievement));
        }

        if (indicator.SharePercent is { } share)
        {
            secondary.Add(string.Format(culture, "{0:N1} % du CA", share));
        }

        if (collectionRate is not null && indicator.Code is KpiCodes.RevenueTotal or KpiCodes.CashIn)
        {
            secondary.Add("Taux d'encaissement : " + KpiDisplay.FormatValue(collectionRate.Value, KpiUnit.Percentage, culture));
        }

        if (indicator.Code == KpiCodes.CollectionRate)
        {
            tooltip.Insert(0, string.Format(culture, "Encaissements confirmés / CA validé × 100 ; alerte au-delà de {0:N0} % d'écart.", CollectionRateRules.GapAlertThresholdPercent));
        }

        return new TileDisplay(
            indicator.Label,
            valueText,
            indicator.Value is null ? "TextMutedBrush" : "TextPrimaryBrush",
            previousYearText,
            VarianceBrushKey(indicator.PreviousYearVariancePercent, indicator.Polarity),
            string.Join(" · ", secondary),
            string.Join(Environment.NewLine, tooltip))
        {
            CountUp = indicator.Value is null ? null : new CountUpValue(indicator.Value, valueText, frame => Format(frame, indicator.Unit, culture))
        };
    }

    internal static string Format(decimal? value, KpiUnit unit, CultureInfo culture)
    {
        var text = KpiDisplay.FormatValue(value, unit, culture);
        return unit == KpiUnit.Days && value is not null ? text + " j" : text;
    }

    internal static string VarianceBrushKey(decimal? variance, KpiPolarity polarity)
    {
        if (variance is null || variance.Value == 0m || polarity == KpiPolarity.Neutral)
        {
            return "TextMutedBrush";
        }

        var improving = variance.Value > 0m == (polarity == KpiPolarity.HigherIsBetter);
        return improving ? "StatusValidatedForegroundBrush" : "StatusRejectedForegroundBrush";
    }

    internal sealed record TileDisplay(
        string Label,
        string ValueText,
        string ValueBrushKey,
        string PreviousYearText,
        string PreviousYearBrushKey,
        string SecondaryText,
        string Tooltip)
    {
        /// <summary>Le compteur de la valeur (null : texte fixe, jamais anime).</summary>
        public CountUpValue? CountUp { get; init; }

        public CountUpValue ValueCountUp => CountUp ?? CountUpValue.Static(ValueText);
    }

    private sealed class SectionDisplay(
        string code,
        string title,
        string caption,
        IReadOnlyList<TileDisplay> tiles,
        bool isExpanded) : INotifyPropertyChanged
    {
        private bool expanded = isExpanded;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Code { get; } = code;

        public string Title { get; } = title;

        public string Caption { get; } = caption;

        public IReadOnlyList<TileDisplay> Tiles { get; } = tiles;

        public string Chevron => expanded ? "▾" : "▸";

        public bool IsExpanded
        {
            get => expanded;
            set
            {
                if (expanded == value)
                {
                    return;
                }

                expanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chevron)));
            }
        }
    }
}
