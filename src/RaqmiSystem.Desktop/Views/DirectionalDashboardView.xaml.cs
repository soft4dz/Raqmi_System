using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using Microsoft.Win32;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Desktop.Controls;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Tableau de bord directionnel (module 24) : la journee, le mois ou l'annee a date, unite par
/// unite, sur le perimetre du compte connecte.
///
/// Ecran de LECTURE PURE : tous les chiffres viennent de GET /pilotage/directional-dashboard ;
/// la vue ne fait que les ecrire (tirets pour l'absent, teinte de l'ecart selon le sens de
/// lecture de l'indicateur, barres et courbes mises a l'echelle de ce que le serveur rend).
/// Vue autonome : elle ne connait pas MainWindow ; l'ouverture d'une unite dans Recettes est
/// DEMANDEE par <see cref="OpenRevenueRequested"/>, la fenetre decide.
/// </summary>
public partial class DirectionalDashboardView : UserControl
{
    private const string AllUnitsCode = "";

    private ModuleViewContext? context;
    private DirectionalDashboardResponse? lastDashboard;
    private bool suppressReload;

    // Les unites du perimetre, telles que la derniere lecture sans filtre les a rendues : la
    // liste du filtre ne se vide pas quand une seule unite est affichee.
    private IReadOnlyList<UnitOption> knownUnits = [];

    public DirectionalDashboardView()
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        InitializeDefaults();
    }

    /// <summary>Demande d'ouvrir l'onglet Recettes sur une unite et une date.</summary>
    public event Action<string, DateOnly>? OpenRevenueRequested;

    public void Initialize(ModuleViewContext context)
    {
        this.context = context;
    }

    public async Task LoadAsync()
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(async () => await LoadDashboardAsync(current));
    }

    public void ResetState()
    {
        lastDashboard = null;
        knownUnits = [];
        TilesItemsControl.ItemsSource = null;
        AlertsItemsControl.ItemsSource = null;
        AlertsBorder.Visibility = Visibility.Collapsed;
        UnitsDataGrid.ItemsSource = null;
        MainChart.Series = null;
        MainChart.PointTooltips = null;
        BudgetGauge.Value = null;
        CollectionGauge.Value = null;
        BudgetNoteText.Visibility = Visibility.Collapsed;
        PeriodSummaryText.Text = string.Empty;
        ScopeSummaryText.Text = "Chiffres du jour, du mois ou de l'année, unité par unité.";
        InitializeDefaults();
    }

    private void InitializeDefaults()
    {
        suppressReload = true;

        // La veille du jour metier d'Alger : la journee que les unites saisissent.
        DatePicker.SelectedDate = BusinessClock.Today().AddDays(-1).ToDateTime(TimeOnly.MinValue);
        DayPeriodRadio.IsChecked = true;
        UnitFilterComboBox.ItemsSource = new[] { new UnitOption(AllUnitsCode, "Toutes les unités") };
        UnitFilterComboBox.SelectedIndex = 0;

        suppressReload = false;
    }

    // ------------------------------------------------------------------ Commandes

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void PreviousDayButton_Click(object sender, RoutedEventArgs e) => await ShiftDateAsync(-1);

    private async void NextDayButton_Click(object sender, RoutedEventArgs e) => await ShiftDateAsync(1);

    private async Task ShiftDateAsync(int days)
    {
        var current = DatePicker.SelectedDate ?? DateTime.Today.AddDays(-1);

        suppressReload = true;
        DatePicker.SelectedDate = current.Date.AddDays(days);
        suppressReload = false;

        await LoadAsync();
    }

    private async void DatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!suppressReload && lastDashboard is not null)
        {
            await LoadAsync();
        }
    }

    private async void PeriodRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!suppressReload && lastDashboard is not null)
        {
            await LoadAsync();
        }
    }

    private async void UnitFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!suppressReload && lastDashboard is not null)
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

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        var format = (sender as FrameworkElement)?.Tag as string == "Pdf"
            ? DirectionalExportFormat.Pdf
            : DirectionalExportFormat.Xlsx;

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadDirectionalDashboardExportAsync(
                current.ApiBaseUrl,
                SelectedDate(),
                SelectedPeriod(),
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

    /// <summary>La matrice jour x unite du 1er du mois de la date choisie a cette date, meme filtre d'unite.</summary>
    private async void DailyMatrixMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        var pdf = (sender as FrameworkElement)?.Tag as string == "Pdf";
        var date = SelectedDate();

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadDailyMatrixAsync(
                current.ApiBaseUrl,
                new DateOnly(date.Year, date.Month, 1),
                date,
                SelectedUnitCode(),
                pdf ? DirectionalExportFormat.Pdf : DirectionalExportFormat.Xlsx);

            await SaveAsync(current, file, pdf, "Matrice enregistrée : ");
        });
    }

    /// <summary>Le rapport quotidien J-1 (PDF d'une page) de la date choisie, meme filtre d'unite.</summary>
    private async void DailyReportButton_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadDailyReportAsync(current.ApiBaseUrl, SelectedDate(), SelectedUnitCode());
            await SaveAsync(current, file, pdf: true, "Rapport enregistré : ");
        });
    }

    private async Task SaveAsync(ModuleViewContext current, Api.DownloadedDocument file, bool pdf, string doneMessage)
    {
        var dialog = new SaveFileDialog
        {
            FileName = file.FileName,
            DefaultExt = pdf ? ".pdf" : ".xlsx",
            AddExtension = true,
            Filter = pdf ? "Document PDF (*.pdf)|*.pdf" : "Classeur Excel (*.xlsx)|*.xlsx",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, file.Content);
            current.SetStatus(doneMessage + dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            current.SetStatus("Fichier non enregistré : " + ex.Message, isError: true);
        }
    }

    private async void UnitsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Seul un double-clic sur une LIGNE ouvre le detail (pas sur l'en-tete ni l'ascenseur).
        if (ItemsControl.ContainerFromElement(UnitsDataGrid, e.OriginalSource as DependencyObject) is not DataGridRow { Item: UnitRowDisplay row }
            || context is not { } current)
        {
            return;
        }

        var date = SelectedDate();
        DirectionalUnitDetailResponse? detail = null;

        await current.RunAsync(async () =>
        {
            detail = await current.ApiClient.GetDirectionalUnitDetailAsync(current.ApiBaseUrl, date, row.HotelUnitCode);
        });

        if (detail is null)
        {
            return;
        }

        var window = new DirectionalUnitDetailWindow(detail)
        {
            Owner = Window.GetWindow(this)
        };

        if (window.ShowDialog() == true && window.OpenRevenueRequested)
        {
            OpenRevenueRequested?.Invoke(detail.HotelUnitCode, detail.BusinessDate);
        }
    }

    // ------------------------------------------------------------------ Lecture

    private DateOnly SelectedDate()
    {
        return DatePicker.SelectedDate is { } selected
            ? DateOnly.FromDateTime(selected)
            : BusinessClock.Today().AddDays(-1);
    }

    private DirectionalPeriod SelectedPeriod()
    {
        if (MonthPeriodRadio.IsChecked == true)
        {
            return DirectionalPeriod.MonthToDate;
        }

        return YearPeriodRadio.IsChecked == true ? DirectionalPeriod.YearToDate : DirectionalPeriod.Day;
    }

    private string? SelectedUnitCode()
    {
        return UnitFilterComboBox.SelectedItem is UnitOption { Code.Length: > 0 } option ? option.Code : null;
    }

    private async Task LoadDashboardAsync(ModuleViewContext current)
    {
        var unitCode = SelectedUnitCode();

        var dashboard = await current.ApiClient.GetDirectionalDashboardAsync(
            current.ApiBaseUrl,
            SelectedDate(),
            SelectedPeriod(),
            unitCode);

        lastDashboard = dashboard;
        var culture = CultureInfo.CurrentCulture;

        if (unitCode is null)
        {
            knownUnits = dashboard.Units
                .Select(unit => new UnitOption(unit.HotelUnitCode, unit.HotelUnitCode + " · " + unit.HotelUnitName))
                .ToArray();

            ApplyUnitOptions(unitCode);

            ScopeSummaryText.Text = string.Format(
                culture,
                "{0} unité{1} sur votre périmètre",
                dashboard.UnitCount,
                dashboard.UnitCount > 1 ? "s" : string.Empty);
        }
        else
        {
            ScopeSummaryText.Text = string.Format(culture, "Unité {0} · {1} unité(s) sur votre périmètre", unitCode, Math.Max(knownUnits.Count, 1));
        }

        PeriodSummaryText.Text = string.Format(
            culture,
            "{0} au {1:dd/MM/yyyy} (du {2:dd/MM/yyyy} au {3:dd/MM/yyyy}) · comparé à {4} (du {5:dd/MM/yyyy} au {6:dd/MM/yyyy}) et à N-1 (du {7:dd/MM/yyyy} au {8:dd/MM/yyyy})",
            DirectionalWindows.ToFrench(dashboard.Period),
            ToDateTime(dashboard.BusinessDate),
            ToDateTime(dashboard.From),
            ToDateTime(dashboard.To),
            dashboard.ComparisonLabel,
            ToDateTime(dashboard.ComparisonFrom),
            ToDateTime(dashboard.ComparisonTo),
            ToDateTime(dashboard.PreviousYearFrom),
            ToDateTime(dashboard.PreviousYearTo));

        TilesItemsControl.ItemsSource = dashboard.Tiles.Select(tile => BuildTile(tile, dashboard.ComparisonLabel, dashboard.CollectionRate)).ToArray();

        var alerts = dashboard.Alerts
            .Select(alert => new AlertDisplay(alert.HotelUnitCode is null ? "Périmètre" : alert.HotelUnitCode + " · " + alert.HotelUnitName, alert.Message))
            .ToArray();

        AlertsItemsControl.ItemsSource = alerts;
        AlertsTitleText.Text = string.Format(culture, "Alertes du jour ({0})", alerts.Length);
        AlertsBorder.Visibility = alerts.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        ComparisonColumn.Header = "Écart " + dashboard.ComparisonLabel;
        UnitsDataGrid.ItemsSource = dashboard.Units.Select(unit => BuildUnitRow(unit, dashboard.ComparisonLabel)).ToArray();

        ApplyBudgetNote(dashboard.BudgetMonth);
        ApplyMainChart(dashboard.GroupSeries);
        ApplyGauges(dashboard);

        current.SetStatus(string.Format(culture, "Tableau de bord directionnel du {0:dd/MM/yyyy} chargé.", ToDateTime(dashboard.BusinessDate)));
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

    private void ApplyBudgetNote(DirectionalBudgetMonth month)
    {
        if (month.IsComplete)
        {
            BudgetNoteText.Visibility = Visibility.Collapsed;
            return;
        }

        BudgetNoteText.Text = string.Format(
            CultureInfo.CurrentCulture,
            "Budget du mois : {0} jour{1} écoulé{1} sur {2}. Le CA validé s'arrête à la date choisie ; l'objectif est celui du mois entier.",
            month.DaysElapsed,
            month.DaysElapsed > 1 ? "s" : string.Empty,
            month.DaysInMonth);
        BudgetNoteText.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Les deux jauges : realisation du budget A DATE de la periode affichee (CA valide / objectif
    /// de la fenetre) et taux d'encaissement ; tiret et raison en info-bulle quand le serveur
    /// n'a pas de valeur (pas de plan, pas de CA valide, tresorerie non lisible).
    /// </summary>
    private void ApplyGauges(DirectionalDashboardResponse dashboard)
    {
        var culture = CultureInfo.CurrentCulture;
        var budget = dashboard.BudgetToDate;
        BudgetGauge.Value = ToDouble(budget?.AchievementPercent);
        BudgetGauge.ToolTip = budget is null
            ? null
            : string.Join(
                Environment.NewLine,
                new[]
                {
                    "CA validé de la période / budget à date de la même période (objectif mensuel × jours couverts / jours du mois).",
                    string.Format(culture, "CA validé : {0} · budget à date : {1}", FormatAmount(budget.Revenue), FormatAmount(budget.Target))
                }.Concat(budget.Notes));

        var rate = dashboard.CollectionRate;
        CollectionGauge.Value = rate is null || rate.Withheld ? null : ToDouble(rate.Value);
        CollectionGauge.ValueText = rate is { Withheld: true } ? "n.c." : null;
        CollectionGauge.ToolTip = rate is null
            ? null
            : rate.Withheld
                ? "Non communiqué : le taux d'encaissement exige le droit de lecture de la trésorerie."
                : CollectionSubLine(rate, dashboard.ComparisonLabel).Tooltip;
    }

    private void ApplyMainChart(IReadOnlyCollection<DirectionalChartPoint> points)
    {
        var culture = CultureInfo.CurrentCulture;
        var list = points.ToArray();

        MainChart.Series =
        [
            new TrendChartSeries("N-1", list.Select(point => ToDouble(point.YearBeforeValidatedRevenue)).ToArray(), "TextMutedBrush", 1.5d, Dashed: true),
            new TrendChartSeries("J-7", list.Select(point => ToDouble(point.WeekBeforeValidatedRevenue)).ToArray(), "StatusSubmittedForegroundBrush", 1.5d),
            new TrendChartSeries("CA validé", list.Select(point => ToDouble(point.ValidatedRevenue)).ToArray(), "AccentActionBrush", 2.5d)
        ];

        MainChart.PointTooltips = list
            .Select(point => string.Format(
                culture,
                "{0:dddd dd/MM/yyyy}{4}CA validé : {1}{4}J-7 : {2}{4}N-1 : {3}",
                ToDateTime(point.Date),
                FormatAmount(point.ValidatedRevenue),
                FormatAmount(point.WeekBeforeValidatedRevenue),
                FormatAmount(point.YearBeforeValidatedRevenue),
                Environment.NewLine))
            .ToArray();

        MainChart.StartLabel = list.Length == 0 ? null : ToDateTime(list[0].Date).ToString("dd/MM", culture);
        MainChart.EndLabel = list.Length == 0 ? null : ToDateTime(list[^1].Date).ToString("dd/MM", culture);
    }

    // ------------------------------------------------------------------ Mise en forme

    private static TileDisplay BuildTile(DirectionalTile tile, string comparisonLabel, PilotageRatio? collectionRate)
    {
        var culture = CultureInfo.CurrentCulture;
        var (subLine, subLineTooltip) = tile.Code is DirectionalTileCodes.Revenue or DirectionalTileCodes.CashIn
            ? CollectionSubLine(collectionRate, comparisonLabel)
            : (string.Empty, null);

        if (tile.Withheld)
        {
            return new TileDisplay(
                tile.Label,
                "—",
                string.Empty,
                "TextMutedBrush",
                string.Empty,
                "Non communiqué : ce chiffre exige le droit de lecture du module source (trésorerie ou créances).",
                subLine,
                subLineTooltip,
                CountUpValue.Static("—"));
        }

        var tooltip = new List<string> { TileDefinition(tile.Code) };

        if (tile.Quality == KpiQuality.Partial)
        {
            tooltip.Add("Valeur partielle.");
        }

        tooltip.AddRange(tile.Notes);
        tooltip.Add(string.Format(culture, "{0} : {1}", comparisonLabel, FormatTile(tile, tile.ComparisonValue)));
        tooltip.Add(string.Format(culture, "N-1 : {0}", FormatTile(tile, tile.PreviousYearValue)));

        var valueText = FormatTile(tile, tile.Value);

        if (tile.Quality == KpiQuality.Partial && tile.Value is not null)
        {
            valueText += " *";
        }

        return new TileDisplay(
            tile.Label,
            valueText,
            tile.ComparisonVariancePercent is null
                ? "vs " + comparisonLabel + " : —"
                : KpiDisplay.FormatSignedPercent(tile.ComparisonVariancePercent, culture) + " vs " + comparisonLabel,
            VarianceBrushKey(tile.ComparisonVariancePercent, tile.Polarity),
            "N-1 : " + KpiDisplay.FormatSignedPercent(tile.PreviousYearVariancePercent, culture),
            string.Join(Environment.NewLine, tooltip),
            subLine,
            subLineTooltip,
            new CountUpValue(tile.Value, valueText, value => FormatTile(tile, value)));
    }

    /// <summary>
    /// La sous-ligne « Taux d'encaissement » des tuiles CA et Encaissements : la valeur du serveur
    /// (encaissements confirmes / CA valide), rien sans droit de lecture de la tresorerie.
    /// </summary>
    internal static (string Text, string? Tooltip) CollectionSubLine(PilotageRatio? rate, string comparisonLabel)
    {
        if (rate is null || rate.Withheld)
        {
            return (string.Empty, null);
        }

        var culture = CultureInfo.CurrentCulture;
        var tooltip = new List<string>
        {
            "Taux d'encaissement = encaissements confirmés / CA validé × 100, même période, même périmètre.",
            string.Format(culture, "{0} encaissés pour {1} de CA validé.", FormatAmount(rate.Numerator), FormatAmount(rate.Denominator)),
            string.Format(culture, "{0} : {1} · N-1 : {2}", comparisonLabel, KpiDisplay.FormatValue(rate.ComparisonValue, KpiUnit.Percentage, culture), KpiDisplay.FormatValue(rate.PreviousYearValue, KpiUnit.Percentage, culture)),
            string.Format(culture, "Alerte au-delà de {0:N0} % d'écart entre CA validé et encaissements.", CollectionRateRules.GapAlertThresholdPercent)
        };
        tooltip.AddRange(rate.Notes);

        return ("Taux d'encaissement : " + KpiDisplay.FormatValue(rate.Value, KpiUnit.Percentage, culture), string.Join(Environment.NewLine, tooltip));
    }

    private static string TileDefinition(string code)
    {
        return code switch
        {
            DirectionalTileCodes.Revenue => "Somme des recettes au statut « Validée » (brouillons, soumises et rejetées exclues).",
            DirectionalTileCodes.Occupancy => "Nuitées occupées / nuitées disponibles (chambres actives hors indisponibilités) — moteur KPI.",
            DirectionalTileCodes.Adr => "Recette hébergement validée / nuitées vendues (gratuités exclues) — moteur KPI.",
            DirectionalTileCodes.RevPar => "Recette hébergement validée / nuitées disponibles — moteur KPI.",
            DirectionalTileCodes.CashIn => "Encaissements au statut « Confirmé » de la période.",
            DirectionalTileCodes.Dso => "Délai de règlement clients par épuisement : âge de la plus ancienne facture émise qu'absorbe l'encours.",
            _ => string.Empty
        };
    }

    private static string VarianceBrushKey(decimal? variance, KpiPolarity polarity)
    {
        if (variance is null || variance.Value == 0m || polarity == KpiPolarity.Neutral)
        {
            return "TextMutedBrush";
        }

        var improving = variance.Value > 0m == (polarity == KpiPolarity.HigherIsBetter);
        return improving ? "StatusValidatedForegroundBrush" : "StatusRejectedForegroundBrush";
    }

    private static UnitRowDisplay BuildUnitRow(DirectionalUnitRow row, string comparisonLabel)
    {
        var culture = CultureInfo.CurrentCulture;

        var (statusText, statusKey) = row.EntryState switch
        {
            DirectionalEntryState.Draft => ("Brouillon", "Draft"),
            DirectionalEntryState.Submitted => ("Soumise — à valider", "Submitted"),
            DirectionalEntryState.Validated => ("Validée", "Validated"),
            DirectionalEntryState.Rejected => ("Rejetée", "Rejected"),
            _ => ("Non saisie", "Missing")
        };

        var hasBudget = row.BudgetAchievementPercent is not null;
        var sparkline = row.Sparkline.ToArray();

        return new UnitRowDisplay
        {
            HotelUnitCode = row.HotelUnitCode,
            HotelUnitName = row.IsActive ? row.HotelUnitName : row.HotelUnitName + " (désactivée)",
            EntryStatusText = statusText,
            EntryStatusKey = statusKey,
            RevenueText = FormatAmount(row.ValidatedRevenue),
            RevenueSort = row.ValidatedRevenue ?? decimal.MinValue,
            RevenueTooltip = row.SubmittedRevenue > 0m
                ? string.Format(culture, "Provisoire (soumis, en attente de validation) : {0:N2}", row.SubmittedRevenue)
                : "Recettes au statut « Validée » de la période.",
            OccupancyText = row.OccupancyRatePercent is null ? "—" : string.Format(culture, "{0:N1} %", row.OccupancyRatePercent.Value),
            OccupancySort = row.OccupancyRatePercent ?? -1m,
            AdrText = FormatAmount(row.Adr),
            AdrSort = row.Adr ?? -1m,
            RevParText = FormatAmount(row.RevPar),
            RevParSort = row.RevPar ?? -1m,
            NotesTooltip = row.Notes.Count == 0 ? null : string.Join(Environment.NewLine, row.Notes),
            ComparisonText = KpiDisplay.FormatSignedPercent(row.ComparisonVariancePercent, culture),
            ComparisonSort = row.ComparisonVariancePercent ?? decimal.MinValue,
            ComparisonBrushKey = VarianceBrushKey(row.ComparisonVariancePercent, KpiPolarity.HigherIsBetter),
            ComparisonTooltip = string.Format(culture, "CA validé {0} : {1}", comparisonLabel, FormatAmount(row.ComparisonValidatedRevenue)),
            CollectionText = KpiDisplay.FormatValue(row.CollectionRatePercent, KpiUnit.Percentage, culture),
            CollectionSort = row.CollectionRatePercent ?? decimal.MinValue,
            CollectionBrushKey = CollectionRateRules.IsGapAlert(row.CollectionRatePercent) ? "StatusRejectedForegroundBrush" : "TextSecondaryBrush",
            CollectionTooltip = row.CollectionRatePercent is null
                ? "Pas de taux : aucun CA validé sur la période, ou encaissements non communiqués (droit de lecture de la trésorerie)."
                : string.Format(culture, "{0} encaissés pour {1} de CA validé.", FormatAmount(row.ConfirmedReceipts), FormatAmount(row.ValidatedRevenue)),
            HasBudget = hasBudget,
            BudgetText = row.BudgetAchievementPercent is null ? "—" : string.Format(culture, "{0:N1} %", row.BudgetAchievementPercent.Value),
            BudgetSort = row.BudgetAchievementPercent ?? decimal.MinValue,
            BudgetBarWidth = row.BudgetAchievementPercent is null
                ? 0d
                : Math.Max(0d, Math.Min(64d, (double)row.BudgetAchievementPercent.Value * 0.64d)),
            BudgetTooltip = row.BudgetMonthTarget is null
                ? "Aucun plan budgétaire approuvé ne couvre ce mois pour cette unité."
                : string.Format(
                    culture,
                    "Objectif du mois entier : {0:N2}{2}CA validé du mois à date : {1}",
                    row.BudgetMonthTarget.Value,
                    FormatAmount(row.BudgetMonthRevenue),
                    Environment.NewLine),
            Sparkline =
            [
                new TrendChartSeries("CA validé", sparkline.Select(point => ToDouble(point.ValidatedRevenue)).ToArray(), "AccentActionBrush", 1.5d)
            ],
            SparklineTooltip = BuildSparklineTooltip(sparkline, culture)
        };
    }

    private static string BuildSparklineTooltip(IReadOnlyList<DirectionalSeriesPoint> points, CultureInfo culture)
    {
        if (points.Count == 0)
        {
            return string.Empty;
        }

        var withRevenue = points.Where(point => point.ValidatedRevenue is not null).ToArray();

        return string.Format(
            culture,
            "CA validé du {0:dd/MM} au {1:dd/MM} : {2} jour(s) validé(s) sur {3}{4}Plus haut : {5}",
            ToDateTime(points[0].Date),
            ToDateTime(points[^1].Date),
            withRevenue.Length,
            points.Count,
            Environment.NewLine,
            withRevenue.Length == 0 ? "—" : FormatAmount(withRevenue.Max(point => point.ValidatedRevenue)));
    }

    private static string FormatTile(DirectionalTile tile, decimal? value)
    {
        var unit = tile.Kind switch
        {
            DirectionalValueKind.Percent => KpiUnit.Percentage,
            DirectionalValueKind.Days => KpiUnit.Days,
            _ => KpiUnit.Currency
        };

        var text = KpiDisplay.FormatValue(value, unit, CultureInfo.CurrentCulture);
        return tile.Kind == DirectionalValueKind.Days && value is not null ? text + " j" : text;
    }

    internal static string FormatAmount(decimal? value) =>
        value is null ? "—" : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    internal static double? ToDouble(decimal? value) => value is null ? null : (double)value.Value;

    internal static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private sealed record UnitOption(string Code, string Label);

    private sealed record TileDisplay(
        string Label,
        string ValueText,
        string ComparisonText,
        string ComparisonBrushKey,
        string PreviousYearText,
        string Tooltip,
        string SubLineText = "",
        string? SubLineTooltip = null,
        CountUpValue? ValueCountUp = null)
    {
        public bool HasSubLine => SubLineText.Length > 0;
    }

    private sealed record AlertDisplay(string UnitText, string Message);

    private sealed class UnitRowDisplay
    {
        public string HotelUnitCode { get; init; } = string.Empty;

        public string HotelUnitName { get; init; } = string.Empty;

        public string EntryStatusText { get; init; } = string.Empty;

        public string EntryStatusKey { get; init; } = string.Empty;

        public string RevenueText { get; init; } = string.Empty;

        public decimal RevenueSort { get; init; }

        public string RevenueTooltip { get; init; } = string.Empty;

        public string OccupancyText { get; init; } = string.Empty;

        public decimal OccupancySort { get; init; }

        public string AdrText { get; init; } = string.Empty;

        public decimal AdrSort { get; init; }

        public string RevParText { get; init; } = string.Empty;

        public decimal RevParSort { get; init; }

        public string? NotesTooltip { get; init; }

        public string ComparisonText { get; init; } = string.Empty;

        public decimal ComparisonSort { get; init; }

        public string ComparisonBrushKey { get; init; } = string.Empty;

        public string ComparisonTooltip { get; init; } = string.Empty;

        public bool HasBudget { get; init; }

        public string BudgetText { get; init; } = string.Empty;

        public decimal BudgetSort { get; init; }

        public double BudgetBarWidth { get; init; }

        public string BudgetTooltip { get; init; } = string.Empty;

        public IReadOnlyList<TrendChartSeries> Sparkline { get; init; } = [];

        public string SparklineTooltip { get; init; } = string.Empty;

        public string CollectionText { get; init; } = "—";

        public decimal CollectionSort { get; init; }

        public string CollectionBrushKey { get; init; } = "TextMutedBrush";

        public string? CollectionTooltip { get; init; }
    }
}
