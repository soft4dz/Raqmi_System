using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using Microsoft.Win32;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Desktop.Controls;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Tableau de bord du PDG (module 24.2) : la vision groupe de la direction, sur le perimetre
/// d'unites du compte connecte (un compte global voit tout le groupe).
///
/// Ecran de LECTURE PURE : tous les chiffres viennent de GET /pilotage/group-dashboard/v2 ; la
/// vue ne fait que les ecrire (tirets pour l'absent, teinte de l'ecart selon le sens de lecture
/// de l'indicateur, barres et courbes mises a l'echelle de ce que le serveur rend). Les chiffres
/// d'un module que le compte ne lit pas ne sont pas transmis : la section disparait.
///
/// Vue de module autonome : elle ne connait ni MainWindow ni les autres vues, tout passe par le
/// <see cref="ModuleViewContext"/> recu dans Initialize().
/// </summary>
public partial class GroupDashboardView : UserControl
{
    private const string AllUnitsCode = "";

    private static readonly string[] MonthLabels = ["Jan", "Fév", "Mar", "Avr", "Mai", "Juin", "Juil", "Août", "Sep", "Oct", "Nov", "Déc"];

    // Teintes des categories de CA (noms de ressources du theme, jamais de couleur en dur).
    private static readonly string[] CategoryBrushKeys =
    [
        "AccentActionBrush",
        "StatusValidatedForegroundBrush",
        "StatusSubmittedForegroundBrush",
        "TextMutedBrush"
    ];

    private ModuleViewContext? context;
    private GroupOverviewResponse? lastOverview;
    private bool suppressReload;

    // Les unites du perimetre, telles que la derniere lecture sans filtre les a rendues : la
    // liste du filtre ne se vide pas quand une seule unite est affichee.
    private IReadOnlyList<UnitOption> knownUnits = [];

    public GroupDashboardView()
    {
        InitializeComponent();

        // Les montants suivent la culture du poste, comme le reste du client.
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);

        InitializeDefaults();
    }

    /// <summary>
    /// Memorise le contexte prete par la fenetre. Aucun appel reseau ici : le premier
    /// chargement est declenche par LoadAsync().
    /// </summary>
    public void Initialize(ModuleViewContext context)
    {
        this.context = context;
    }

    /// <summary>
    /// (Re)charge le tableau sur la periode et l'unite choisies. Sort silencieusement tant
    /// qu'aucun contexte n'est fourni ou que l'utilisateur n'est pas connecte.
    /// </summary>
    public async Task LoadAsync()
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(async () => await LoadDashboardAsync(current));
    }

    /// <summary>
    /// Vide sections, graphes, grilles et periode : appele a la deconnexion pour ne jamais
    /// laisser les chiffres (ni la liste d'unites) d'un utilisateur a l'ecran du suivant.
    /// </summary>
    public void ResetState()
    {
        lastOverview = null;
        knownUnits = [];
        SectionsPanel.Apply(null);
        AlertsItemsControl.ItemsSource = null;
        UnitsDataGrid.ItemsSource = null;
        TopUnitsItemsControl.ItemsSource = null;
        CategoryLegendItemsControl.ItemsSource = null;
        CategoryStackGrid.Children.Clear();
        CategoryStackGrid.ColumnDefinitions.Clear();
        MonthlyChart.Series = null;
        MonthlyChart.Markers = null;
        MonthlyChart.Categories = null;
        MonthlyChart.PointTooltips = null;
        OccupancyChart.Series = null;
        OccupancyChart.PointTooltips = null;
        PeriodSummaryText.Text = string.Empty;
        BudgetNoteText.Visibility = Visibility.Collapsed;
        HiddenSectionsText.Visibility = Visibility.Collapsed;
        NoAlertText.Visibility = Visibility.Collapsed;
        NoCategoryText.Visibility = Visibility.Collapsed;
        NoUnitText.Visibility = Visibility.Collapsed;
        InitializeDefaults();
    }

    // Periode par defaut : le mois courant, en heure locale du poste (DateTime.Today, jamais
    // l'horloge UTC). Le serveur le lit jusqu'a la veille.
    private void InitializeDefaults()
    {
        var today = DateTime.Today;

        FromDatePicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        ToDatePicker.SelectedDate = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        ApplyUnitOptions(null);
    }

    // ------------------------------------------------------------------ Commandes

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    // Periodes usuelles : elles posent les deux dates (heure locale du poste) puis rechargent.
    private async void PeriodPresetButton_Click(object sender, RoutedEventArgs e)
    {
        var today = DateTime.Today;
        var firstOfMonth = new DateTime(today.Year, today.Month, 1);

        (DateTime From, DateTime To)? period = ((sender as FrameworkElement)?.Tag as string) switch
        {
            "CurrentMonth" => (firstOfMonth, firstOfMonth.AddMonths(1).AddDays(-1)),
            "PreviousMonth" => (firstOfMonth.AddMonths(-1), firstOfMonth.AddDays(-1)),
            "CurrentYear" => (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31)),
            _ => null
        };

        if (period is not { } chosen)
        {
            return;
        }

        FromDatePicker.SelectedDate = chosen.From;
        ToDatePicker.SelectedDate = chosen.To;
        await LoadAsync();
    }

    private async void UnitFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!suppressReload && lastOverview is not null)
        {
            await LoadAsync();
        }
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (ExportButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = ExportButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private async void ExportMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated || !TryReadPeriod(current, out var from, out var to))
        {
            return;
        }

        var format = (sender as FrameworkElement)?.Tag as string == "Pdf"
            ? DirectionalExportFormat.Pdf
            : DirectionalExportFormat.Xlsx;

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadGroupOverviewExportAsync(
                current.ApiBaseUrl,
                from,
                to,
                SelectedUnitCode(),
                format);

            var dialog = new SaveFileDialog
            {
                FileName = file.FileName,
                DefaultExt = format == DirectionalExportFormat.Pdf ? ".pdf" : ".xlsx",
                AddExtension = true,
                Filter = format == DirectionalExportFormat.Pdf
                    ? "Document PDF (*.pdf)|*.pdf"
                    : "Classeur Excel (*.xlsx)|*.xlsx",
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            {
                return;
            }

            try
            {
                await File.WriteAllBytesAsync(dialog.FileName, file.Content);
                current.SetStatus("Export enregistré : " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                current.SetStatus("Export non enregistré : " + ex.Message, isError: true);
            }
        });
    }

    private async void UnitsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Seul un double-clic sur une LIGNE ouvre le detail (pas sur l'en-tete ni l'ascenseur).
        if (ItemsControl.ContainerFromElement(UnitsDataGrid, e.OriginalSource as DependencyObject) is not DataGridRow { Item: UnitRowDisplay row }
            || context is not { } current
            || lastOverview is not { } overview)
        {
            return;
        }

        GroupOverviewResponse? detail = null;

        await current.RunAsync(async () =>
        {
            detail = await current.ApiClient.GetGroupOverviewUnitAsync(current.ApiBaseUrl, overview.From, overview.To, row.HotelUnitCode);
        });

        if (detail is null)
        {
            return;
        }

        new GroupUnitDetailWindow(detail, row.HotelUnitName)
        {
            Owner = Window.GetWindow(this)
        }.ShowDialog();
    }

    // ------------------------------------------------------------------ Lecture

    private bool TryReadPeriod(ModuleViewContext current, out DateOnly from, out DateOnly to)
    {
        from = default;
        to = default;

        if (FromDatePicker.SelectedDate is not DateTime fromDate || ToDatePicker.SelectedDate is not DateTime toDate)
        {
            current.SetStatus("Sélectionnez une période complète (dates « du » et « au »).", isError: true);
            return false;
        }

        // Simple confort de saisie : la meme regle (et la limite de 366 jours) fait autorite
        // cote serveur, qui repond 400.
        if (toDate < fromDate)
        {
            current.SetStatus("La date « du » doit précéder la date « au ».", isError: true);
            return false;
        }

        from = DateOnly.FromDateTime(fromDate);
        to = DateOnly.FromDateTime(toDate);
        return true;
    }

    private string? SelectedUnitCode()
    {
        return UnitFilterComboBox.SelectedItem is UnitOption { Code.Length: > 0 } option ? option.Code : null;
    }

    private async Task LoadDashboardAsync(ModuleViewContext current)
    {
        if (!TryReadPeriod(current, out var from, out var to))
        {
            return;
        }

        var unitCode = SelectedUnitCode();
        var overview = await current.ApiClient.GetGroupOverviewAsync(current.ApiBaseUrl, from, to, unitCode);

        lastOverview = overview;
        var culture = CultureInfo.CurrentCulture;

        if (unitCode is null)
        {
            knownUnits = overview.Units
                .OrderBy(unit => unit.HotelUnitCode, StringComparer.Ordinal)
                .Select(unit => new UnitOption(unit.HotelUnitCode, unit.HotelUnitCode + " · " + unit.HotelUnitName))
                .ToArray();
        }

        ApplyUnitOptions(unitCode);

        ScopeSummaryText.Text = overview.HotelUnitCode is not null
            ? string.Format(culture, "Unité {0} : chiffres de cette seule unité, comparés à N-1 et au budget.", overview.HotelUnitCode)
            : overview.IsGroupWide
                ? string.Format(culture, "Groupe entier : {0} unité(s), comparées à N-1 et au budget.", overview.UnitCount)
                : string.Format(culture, "Votre périmètre : {0} unité(s). Les chiffres des autres unités et les flux du groupe ne sont pas inclus.", overview.UnitCount);

        PeriodSummaryText.Text = string.Format(
            culture,
            "Période du {0:dd/MM/yyyy} au {1:dd/MM/yyyy}{2} · N-1 du {3:dd/MM/yyyy} au {4:dd/MM/yyyy}.",
            ToDateTime(overview.From),
            ToDateTime(overview.To),
            overview.InProgress ? string.Format(culture, ", lue jusqu'au {0:dd/MM/yyyy} (période en cours)", ToDateTime(overview.AnalysisTo)) : string.Empty,
            ToDateTime(overview.PreviousYearFrom),
            ToDateTime(overview.PreviousYearTo));

        if (overview.InProgress)
        {
            BudgetNoteText.Text = string.Format(
                culture,
                "Budget : {0} jour(s) écoulé(s) sur {1} ({2:N1} %). Le CA validé s'arrête à la veille ; l'objectif est celui des mois entiers couverts.",
                overview.Budget.ElapsedDays,
                overview.Budget.BudgetDays,
                overview.Budget.ElapsedSharePercent);
            BudgetNoteText.Visibility = Visibility.Visible;
        }
        else
        {
            BudgetNoteText.Visibility = Visibility.Collapsed;
        }

        SectionsPanel.Apply(overview);
        HiddenSectionsText.Text = SectionsPanel.HiddenSectionsText;
        HiddenSectionsText.Visibility = string.IsNullOrEmpty(SectionsPanel.HiddenSectionsText) ? Visibility.Collapsed : Visibility.Visible;

        var alerts = overview.Alerts.Select(BuildAlert).ToArray();
        AlertsItemsControl.ItemsSource = alerts;
        AlertsTitleText.Text = alerts.Length == 0
            ? "Alertes de direction"
            : string.Format(culture, "Alertes de direction ({0})", alerts.Length);
        NoAlertText.Visibility = alerts.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var rows = overview.Units.Select(BuildUnitRow).ToArray();
        UnitsDataGrid.ItemsSource = rows;
        NoUnitText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyMonthlyCharts(overview, MonthlyChart, OccupancyChart);
        MonthlyChartTitle.Text = string.Format(culture, "CA validé par mois — {0}", overview.Charts.Year);
        OccupancyChartTitle.Text = string.Format(culture, "Taux d'occupation par mois — {0}", overview.Charts.Year);
        ApplyCategories(overview.Charts.Categories);
        TopUnitsItemsControl.ItemsSource = BuildTopUnits(overview.Units);

        current.SetStatus(string.Format(culture, "Tableau de bord PDG du {0:dd/MM/yyyy} au {1:dd/MM/yyyy} chargé.", ToDateTime(overview.From), ToDateTime(overview.To)));
    }

    private void ApplyUnitOptions(string? selectedCode)
    {
        suppressReload = true;

        var options = new List<UnitOption> { new(AllUnitsCode, "Toutes les unités") };
        options.AddRange(knownUnits);
        UnitFilterComboBox.ItemsSource = options;
        UnitFilterComboBox.SelectedItem = options.FirstOrDefault(option => option.Code == (selectedCode ?? AllUnitsCode)) ?? options[0];

        suppressReload = false;
    }

    // ------------------------------------------------------------------ Graphes

    /// <summary>
    /// Les deux graphes mensuels (CA face a N-1 et a l'objectif ; occupation face a N-1).
    /// Partage avec la fenetre de detail d'une unite.
    /// </summary>
    internal static void ApplyMonthlyCharts(GroupOverviewResponse overview, ColumnChart revenueChart, TrendChart occupancyChart)
    {
        var culture = CultureInfo.CurrentCulture;
        var months = overview.Charts.Months.OrderBy(month => month.Month).ToArray();

        revenueChart.Categories = months.Select(month => MonthLabels[month.Month - 1]).ToArray();
        revenueChart.Series =
        [
            new ColumnChartSeries("N-1", months.Select(month => ToDouble(month.PreviousYearValidatedRevenue)).ToArray(), "BorderStrongBrush"),
            new ColumnChartSeries("CA validé", months.Select(month => ToDouble(month.ValidatedRevenue)).ToArray(), "AccentActionBrush")
        ];
        revenueChart.Markers = new ColumnChartSeries("Objectif", months.Select(month => ToDouble(month.BudgetTarget)).ToArray(), "StatusSubmittedForegroundBrush");
        revenueChart.PointTooltips = months
            .Select(month => string.Format(
                culture,
                "{0} {1}{2}{6}CA validé : {3}{6}N-1 : {4}{6}Objectif du mois : {5}",
                MonthLabels[month.Month - 1],
                overview.Charts.Year,
                month.IsPartial ? " (à date)" : string.Empty,
                FormatAmount(month.ValidatedRevenue),
                FormatAmount(month.PreviousYearValidatedRevenue),
                FormatAmount(month.BudgetTarget),
                Environment.NewLine))
            .ToArray();

        occupancyChart.Series =
        [
            new TrendChartSeries("N-1", months.Select(month => ToDouble(month.PreviousYearOccupancyRatePercent)).ToArray(), "TextMutedBrush", 1.5d, Dashed: true),
            new TrendChartSeries("Occupation", months.Select(month => ToDouble(month.OccupancyRatePercent)).ToArray(), "StatusValidatedForegroundBrush", 2.5d)
        ];
        occupancyChart.PointTooltips = months
            .Select(month => string.Format(
                culture,
                "{0} {1} : {2}{4}N-1 : {3}",
                MonthLabels[month.Month - 1],
                overview.Charts.Year,
                FormatPercent(month.OccupancyRatePercent),
                FormatPercent(month.PreviousYearOccupancyRatePercent),
                Environment.NewLine))
            .ToArray();
        occupancyChart.StartLabel = MonthLabels[0];
        occupancyChart.EndLabel = MonthLabels[^1];
    }

    // Barre empilee des categories : les largeurs sont des colonnes en etoile proportionnelles
    // aux montants rendus par le serveur ; la legende reprend montant et part.
    private void ApplyCategories(IReadOnlyCollection<GroupCategoryShare> categories)
    {
        var culture = CultureInfo.CurrentCulture;
        var list = categories.Where(category => category.Amount > 0m).ToArray();

        CategoryStackGrid.Children.Clear();
        CategoryStackGrid.ColumnDefinitions.Clear();

        var legend = new List<CategoryDisplay>();

        for (var index = 0; index < list.Length; index++)
        {
            var category = list[index];
            var brushKey = CategoryBrushKeys[index % CategoryBrushKeys.Length];

            CategoryStackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)category.Amount, GridUnitType.Star) });

            var segment = new Border
            {
                Margin = new Thickness(index == 0 ? 0 : 1, 0, 0, 0),
                CornerRadius = new CornerRadius(index == 0 ? 4 : 0, index == list.Length - 1 ? 4 : 0, index == list.Length - 1 ? 4 : 0, index == 0 ? 4 : 0),
                ToolTip = string.Format(culture, "{0} : {1:N2} ({2})", category.Label, category.Amount, FormatPercent(category.SharePercent))
            };
            segment.SetResourceReference(Border.BackgroundProperty, brushKey);
            Grid.SetColumn(segment, index);
            CategoryStackGrid.Children.Add(segment);

            legend.Add(new CategoryDisplay(category.Label, category.Amount.ToString("N2", culture), FormatPercent(category.SharePercent), brushKey));
        }

        CategoryLegendItemsControl.ItemsSource = legend;
        NoCategoryText.Visibility = list.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Cinq premieres et cinq dernieres unites au CA valide (sans doublon quand il y en a peu).
    private static IReadOnlyList<TopUnitDisplay> BuildTopUnits(IReadOnlyCollection<GroupOverviewUnitRow> units)
    {
        var culture = CultureInfo.CurrentCulture;
        var ranked = units.Where(unit => unit.ValidatedRevenue is not null).OrderByDescending(unit => unit.ValidatedRevenue).ToArray();

        if (ranked.Length == 0)
        {
            return [];
        }

        var max = (double)Math.Max(1m, ranked[0].ValidatedRevenue!.Value);
        var shown = ranked.Length <= 10 ? ranked : [.. ranked.Take(5), .. ranked.TakeLast(5)];

        return shown
            .Select((unit, index) => new TopUnitDisplay(
                (ranked.Length > 10 && index == 5 ? "… " : string.Empty) + unit.HotelUnitCode + " · " + unit.HotelUnitName,
                FormatAmount(unit.ValidatedRevenue),
                Math.Max(2d, 220d * (double)unit.ValidatedRevenue!.Value / max),
                unit.PreviousYearVariancePercent is null
                    ? "AccentActionBrush"
                    : GroupSectionsPanel.VarianceBrushKey(unit.PreviousYearVariancePercent, KpiPolarity.HigherIsBetter),
                string.Format(culture, "Part du CA : {0} · vs N-1 : {1}", FormatPercent(unit.GroupSharePercent), KpiDisplay.FormatSignedPercent(unit.PreviousYearVariancePercent, culture))))
            .ToArray();
    }

    // ------------------------------------------------------------------ Mise en forme

    private static AlertDisplay BuildAlert(GroupOverviewAlert alert)
    {
        var attention = alert.Severity == GroupAlertSeverity.Attention;

        return new AlertDisplay(
            GroupAlertDisplay.ToFrench(alert.Severity),
            attention ? "StatusRejectedBackgroundBrush" : "StatusDraftBackgroundBrush",
            attention ? "StatusRejectedForegroundBrush" : "StatusDraftForegroundBrush",
            GroupAlertDisplay.ToFrench(alert.Type),
            alert.HotelUnitCode is null ? "Groupe" : alert.HotelUnitCode + " · " + alert.HotelUnitName,
            alert.Message);
    }

    private static UnitRowDisplay BuildUnitRow(GroupOverviewUnitRow row)
    {
        var culture = CultureInfo.CurrentCulture;

        return new UnitRowDisplay
        {
            HotelUnitCode = row.HotelUnitCode,
            HotelUnitName = row.IsActive ? row.HotelUnitName : row.HotelUnitName + " (désactivée)",
            NotesTooltip = row.Notes.Count == 0 ? null : string.Join(Environment.NewLine, row.Notes),
            RevenueText = FormatAmount(row.ValidatedRevenue),
            RevenueSort = row.ValidatedRevenue ?? decimal.MinValue,
            ShareText = FormatPercent(row.GroupSharePercent),
            ShareSort = row.GroupSharePercent ?? -1m,
            PreviousYearText = KpiDisplay.FormatSignedPercent(row.PreviousYearVariancePercent, culture),
            PreviousYearSort = row.PreviousYearVariancePercent ?? decimal.MinValue,
            PreviousYearBrushKey = GroupSectionsPanel.VarianceBrushKey(row.PreviousYearVariancePercent, KpiPolarity.HigherIsBetter),
            PreviousYearTooltip = "CA validé N-1 : " + FormatAmount(row.PreviousYearValidatedRevenue),
            OccupancyText = FormatPercent(row.OccupancyRatePercent),
            OccupancySort = row.OccupancyRatePercent ?? -1m,
            AdrText = FormatAmount(row.Adr),
            AdrSort = row.Adr ?? -1m,
            RevParText = FormatAmount(row.RevPar),
            RevParSort = row.RevPar ?? -1m,
            HasBudget = row.BudgetAchievementPercent is not null,
            BudgetText = FormatPercent(row.BudgetAchievementPercent),
            BudgetSort = row.BudgetAchievementPercent ?? decimal.MinValue,

            // Largeur de la barre : simple mise a l'echelle du pourcentage du serveur (64 px = 100 %).
            BudgetBarWidth = row.BudgetAchievementPercent is null
                ? 0d
                : Math.Max(0d, Math.Min(64d, (double)row.BudgetAchievementPercent.Value * 0.64d)),
            BudgetTooltip = row.BudgetTarget is null
                ? "Aucun plan budgétaire approuvé ne couvre la période pour cette unité."
                : string.Format(culture, "Objectif des mois couverts : {0:N2}{2}CA validé : {1}", row.BudgetTarget.Value, FormatAmount(row.ValidatedRevenue), Environment.NewLine),
            ReceiptsText = FormatAmount(row.ConfirmedReceipts),
            ReceiptsSort = row.ConfirmedReceipts ?? decimal.MinValue,
            ReceiptsTooltip = row.ConfirmedReceipts is null
                ? "Non communiqué : ce chiffre exige le droit de lecture de la trésorerie."
                : "Encaissements confirmés de la période.",
            UnclosedDayCount = row.UnclosedDayCount,
            UnclosedBrushKey = row.UnclosedDayCount > 0 ? "StatusRejectedForegroundBrush" : "TextPrimaryBrush"
        };
    }

    internal static string FormatAmount(decimal? value) =>
        value is null ? "—" : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    internal static string FormatPercent(decimal? value) =>
        value is null ? "—" : string.Format(CultureInfo.CurrentCulture, "{0:N1} %", value.Value);

    internal static double? ToDouble(decimal? value) => value is null ? null : (double)value.Value;

    internal static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private sealed record UnitOption(string Code, string Label);

    private sealed record AlertDisplay(
        string SeverityLabel,
        string SeverityBackgroundKey,
        string SeverityForegroundKey,
        string TypeLabel,
        string UnitText,
        string Message);

    private sealed record CategoryDisplay(string Label, string AmountText, string ShareText, string BrushKey);

    private sealed record TopUnitDisplay(string Label, string AmountText, double BarWidth, string BrushKey, string Tooltip);

    private sealed class UnitRowDisplay
    {
        public string HotelUnitCode { get; init; } = string.Empty;

        public string HotelUnitName { get; init; } = string.Empty;

        public string? NotesTooltip { get; init; }

        public string RevenueText { get; init; } = string.Empty;

        public decimal RevenueSort { get; init; }

        public string ShareText { get; init; } = string.Empty;

        public decimal ShareSort { get; init; }

        public string PreviousYearText { get; init; } = string.Empty;

        public decimal PreviousYearSort { get; init; }

        public string PreviousYearBrushKey { get; init; } = string.Empty;

        public string PreviousYearTooltip { get; init; } = string.Empty;

        public string OccupancyText { get; init; } = string.Empty;

        public decimal OccupancySort { get; init; }

        public string AdrText { get; init; } = string.Empty;

        public decimal AdrSort { get; init; }

        public string RevParText { get; init; } = string.Empty;

        public decimal RevParSort { get; init; }

        public bool HasBudget { get; init; }

        public string BudgetText { get; init; } = string.Empty;

        public decimal BudgetSort { get; init; }

        public double BudgetBarWidth { get; init; }

        public string BudgetTooltip { get; init; } = string.Empty;

        public string ReceiptsText { get; init; } = string.Empty;

        public decimal ReceiptsSort { get; init; }

        public string ReceiptsTooltip { get; init; } = string.Empty;

        public int UnclosedDayCount { get; init; }

        public string UnclosedBrushKey { get; init; } = string.Empty;
    }
}
