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
/// En haut, le COCKPIT (GET /pilotage/group-dashboard/v2/cockpit) : quatre chiffres-cles en
/// barres de cible (realise, trait noir = cible, trait gris = N-1), l'atterrissage de la
/// periode, la carte des unites, les faits marquants et les decisions en attente. Dessous,
/// replies par defaut, le tableau complet (GET /pilotage/group-dashboard/v2) sur la meme
/// periode, et le mix segments / canaux.
///
/// Ecran de LECTURE PURE : la vue ne recalcule aucun chiffre, elle met a l'echelle ce que le
/// serveur rend et choisit des teintes (noms de ressources du theme). Vue de module autonome :
/// elle ne connait ni MainWindow ni les autres vues ; elle DEMANDE l'ouverture d'un module par
/// <see cref="OpenModuleRequested"/> et ne propose que les decisions que le profil peut traiter.
/// </summary>
public partial class GroupDashboardView : UserControl
{
    private const string AllUnitsCode = "";

    // Hauteur utile des barres d'atterrissage (px).
    private const double LandingBarHeight = 140d;

    private static readonly string[] MonthLabels = ["Jan", "Fév", "Mar", "Avr", "Mai", "Juin", "Juil", "Août", "Sep", "Oct", "Nov", "Déc"];

    // Teintes des categories de CA (noms de ressources du theme, jamais de couleur en dur).
    private static readonly string[] CategoryBrushKeys =
    [
        "AccentActionBrush",
        "StatusValidatedForegroundBrush",
        "StatusSubmittedForegroundBrush",
        "TextMutedBrush"
    ];

    // Teintes du mix segments / canaux.
    private static readonly string[] MixBrushKeys =
    [
        "AccentActionBrush",
        "PrimaryBrush",
        "StatusValidatedForegroundBrush",
        "StatusSubmittedForegroundBrush",
        "StatusRejectedForegroundBrush",
        "TextMutedBrush",
        "BorderStrongBrush"
    ];

    private ModuleViewContext? context;
    private Func<string, bool> canOpenModule = _ => false;
    private GroupCockpitResponse? lastCockpit;
    private GroupOverviewResponse? lastOverview;
    private CockpitPeriodKind periodKind = CockpitPeriodKind.Month;

    // Date de reference de la periode ; null = la veille (periode en cours).
    private DateOnly? reference;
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
    /// Demande d'ouverture d'un module (code <see cref="CockpitTargetModules"/>) depuis une
    /// decision en attente ; la fenetre s'y abonne et garde la permission du module.
    /// </summary>
    public event Action<string>? OpenModuleRequested;

    /// <summary>
    /// Memorise le contexte prete par la fenetre et la regle d'acces aux modules cibles des
    /// decisions. Aucun appel reseau ici : le premier chargement est declenche par LoadAsync().
    /// </summary>
    public void Initialize(ModuleViewContext context, Func<string, bool>? canOpenModule = null)
    {
        this.context = context;
        this.canOpenModule = canOpenModule ?? (_ => false);
    }

    /// <summary>
    /// (Re)charge le cockpit puis le tableau complet sur la periode et l'unite choisies. Sort
    /// silencieusement tant qu'aucun contexte n'est fourni ou que l'utilisateur n'est pas connecte.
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
    /// Vide cockpit, sections, graphes, grilles et periode : appele a la deconnexion pour ne
    /// jamais laisser les chiffres (ni la liste d'unites) d'un utilisateur a l'ecran du suivant.
    /// </summary>
    public void ResetState()
    {
        lastCockpit = null;
        lastOverview = null;
        knownUnits = [];
        periodKind = CockpitPeriodKind.Month;
        reference = null;

        CockpitTitleText.Text = "Groupe";
        CockpitSubtitleText.Text = string.Empty;
        HeadlinesItemsControl.ItemsSource = null;
        HeatmapItemsControl.ItemsSource = null;
        HighlightsItemsControl.ItemsSource = null;
        DecisionsItemsControl.ItemsSource = null;
        SegmentsItemsControl.ItemsSource = null;
        ChannelsItemsControl.ItemsSource = null;
        SegmentStackGrid.Children.Clear();
        SegmentStackGrid.ColumnDefinitions.Clear();
        ChannelStackGrid.Children.Clear();
        ChannelStackGrid.ColumnDefinitions.Clear();
        MixSummaryText.Text = string.Empty;
        MixNotesText.Text = string.Empty;
        ApplyLanding(null);
        NoHeatmapText.Visibility = Visibility.Collapsed;
        NoHighlightText.Visibility = Visibility.Collapsed;
        NoDecisionText.Visibility = Visibility.Collapsed;

        SectionsPanel.Apply(null);
        BudgetGauge.Value = null;
        CollectionGauge.Value = null;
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
        AlertsExpander.IsExpanded = false;
        SectionsExpander.IsExpanded = false;
        RankingExpander.IsExpanded = false;
        ChartsExpander.IsExpanded = false;
        MixExpander.IsExpanded = false;
        InitializeDefaults();
    }

    private void InitializeDefaults()
    {
        ApplyUnitOptions(null);
        PaintPeriodSwitch();
    }

    // ------------------------------------------------------------------ Commandes

    private async void RefreshMenuItem_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void PeriodKindButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || !Enum.TryParse<CockpitPeriodKind>(tag, out var kind))
        {
            return;
        }

        periodKind = kind;
        PaintPeriodSwitch();
        await LoadAsync();
    }

    // Periode precedente / suivante : la reference devient le dernier jour de la periode voisine ;
    // la periode en cours revient a la reference par defaut (la veille).
    private async void ShiftPeriodButton_Click(object sender, RoutedEventArgs e)
    {
        if (lastCockpit is not { } cockpit || (sender as FrameworkElement)?.Tag is not string tag)
        {
            return;
        }

        if (tag == "-1")
        {
            reference = cockpit.From.AddDays(-1);
        }
        else
        {
            if (cockpit.InProgress)
            {
                return;
            }

            var next = GroupCockpitWindows.Period(periodKind, cockpit.To.AddDays(1));
            var yesterday = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
            reference = next.To >= yesterday ? null : next.To;
        }

        await LoadAsync();
    }

    // Segment actif : fond d'action, texte contraste ; les autres reprennent le style.
    private void PaintPeriodSwitch()
    {
        foreach (var (button, kind) in new[]
        {
            (MonthPeriodButton, CockpitPeriodKind.Month),
            (QuarterPeriodButton, CockpitPeriodKind.Quarter),
            (YearPeriodButton, CockpitPeriodKind.Year)
        })
        {
            if (kind == periodKind)
            {
                button.SetResourceReference(BackgroundProperty, "AccentActionBrush");
                button.SetResourceReference(ForegroundProperty, "AccentActionForegroundBrush");
                button.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.ClearValue(ForegroundProperty);
                button.ClearValue(FontWeightProperty);
            }
        }
    }

    private async void UnitFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!suppressReload && lastCockpit is not null)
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

    // La note du comite : le cockpit sur une page A4, rendue par le serveur avec les memes droits.
    private async void CommitteeNoteButton_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadGroupCockpitNoteAsync(current.ApiBaseUrl, periodKind, reference, SelectedUnitCode());
            await SaveDownloadAsync(current, file, ".pdf", "Document PDF (*.pdf)|*.pdf", "Note du comité enregistrée : ");
        });
    }

    // Exports du tableau complet, sur la periode du cockpit.
    private async void ExportMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated || lastCockpit is not { } cockpit)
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
                cockpit.From,
                cockpit.To,
                SelectedUnitCode(),
                format);

            await SaveDownloadAsync(
                current,
                file,
                format == DirectionalExportFormat.Pdf ? ".pdf" : ".xlsx",
                format == DirectionalExportFormat.Pdf ? "Document PDF (*.pdf)|*.pdf" : "Classeur Excel (*.xlsx)|*.xlsx",
                "Export enregistré : ");
        });
    }

    /// <summary>
    /// La matrice jour x unite sur la periode LUE du cockpit (du debut de periode a la date
    /// d'analyse : une periode en cours s'arrete a la veille), meme filtre d'unite.
    /// </summary>
    private async void DailyMatrixMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated || lastCockpit is not { } cockpit)
        {
            return;
        }

        var format = (sender as FrameworkElement)?.Tag as string == "Pdf"
            ? DirectionalExportFormat.Pdf
            : DirectionalExportFormat.Xlsx;

        await current.RunAsync(async () =>
        {
            var file = await current.ApiClient.DownloadDailyMatrixAsync(
                current.ApiBaseUrl,
                cockpit.From,
                cockpit.AnalysisTo < cockpit.From ? cockpit.From : cockpit.AnalysisTo,
                SelectedUnitCode(),
                format);

            await SaveDownloadAsync(
                current,
                file,
                format == DirectionalExportFormat.Pdf ? ".pdf" : ".xlsx",
                format == DirectionalExportFormat.Pdf ? "Document PDF (*.pdf)|*.pdf" : "Classeur Excel (*.xlsx)|*.xlsx",
                "Matrice enregistrée : ");
        });
    }

    private async Task SaveDownloadAsync(ModuleViewContext current, Api.DownloadedDocument file, string extension, string filter, string doneMessage)
    {
        var dialog = new SaveFileDialog
        {
            FileName = file.FileName,
            DefaultExt = extension,
            AddExtension = true,
            Filter = filter,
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

    private void DecisionButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string module && canOpenModule(module))
        {
            OpenModuleRequested?.Invoke(module);
        }
    }

    private async void HeatRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string code && lastCockpit is { } cockpit)
        {
            var name = cockpit.Heatmap.FirstOrDefault(row => row.HotelUnitCode == code)?.HotelUnitName ?? code;
            await OpenUnitDetailAsync(code, name, cockpit.From, cockpit.To);
        }
    }

    private async void UnitsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Seul un double-clic sur une LIGNE ouvre le detail (pas sur l'en-tete ni l'ascenseur).
        if (ItemsControl.ContainerFromElement(UnitsDataGrid, e.OriginalSource as DependencyObject) is not DataGridRow { Item: UnitRowDisplay row }
            || lastOverview is not { } overview)
        {
            return;
        }

        await OpenUnitDetailAsync(row.HotelUnitCode, row.HotelUnitName, overview.From, overview.To);
    }

    // Le detail d'une unite : la fenetre existante, sur la periode affichee.
    private async Task OpenUnitDetailAsync(string code, string name, DateOnly from, DateOnly to)
    {
        if (context is not { } current)
        {
            return;
        }

        GroupOverviewResponse? detail = null;

        await current.RunAsync(async () =>
        {
            detail = await current.ApiClient.GetGroupOverviewUnitAsync(current.ApiBaseUrl, from, to, code);
        });

        if (detail is null)
        {
            return;
        }

        new GroupUnitDetailWindow(detail, name)
        {
            Owner = Window.GetWindow(this)
        }.ShowDialog();
    }

    // ------------------------------------------------------------------ Lecture

    private string? SelectedUnitCode()
    {
        return UnitFilterComboBox.SelectedItem is UnitOption { Code.Length: > 0 } option ? option.Code : null;
    }

    private async Task LoadDashboardAsync(ModuleViewContext current)
    {
        var unitCode = SelectedUnitCode();
        var cockpit = await current.ApiClient.GetGroupCockpitAsync(current.ApiBaseUrl, periodKind, reference, unitCode);

        // Le tableau complet suit la periode du cockpit (le serveur le lit lui aussi a la veille).
        var overview = await current.ApiClient.GetGroupOverviewAsync(current.ApiBaseUrl, cockpit.From, cockpit.To, unitCode);

        lastCockpit = cockpit;
        lastOverview = overview;

        if (unitCode is null)
        {
            knownUnits = overview.Units
                .OrderBy(unit => unit.HotelUnitCode, StringComparer.Ordinal)
                .Select(unit => new UnitOption(unit.HotelUnitCode, unit.HotelUnitCode + " · " + unit.HotelUnitName))
                .ToArray();
        }

        ApplyUnitOptions(unitCode);
        PaintPeriodSwitch();
        NextPeriodButton.IsEnabled = !cockpit.InProgress;

        ApplyCockpit(cockpit);
        ApplyOverview(overview);

        current.SetStatus(string.Format(
            CultureInfo.CurrentCulture,
            "Tableau de bord PDG — {0} chargé (du {1:dd/MM/yyyy} au {2:dd/MM/yyyy}).",
            CockpitFormat.MonthTitle(cockpit.Period, cockpit.From),
            ToDateTime(cockpit.From),
            ToDateTime(cockpit.AnalysisTo)));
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

    // ------------------------------------------------------------------ Cockpit

    private void ApplyCockpit(GroupCockpitResponse cockpit)
    {
        var who = cockpit.HotelUnitCode ?? (cockpit.IsGroupWide ? "Groupe" : "Votre périmètre");
        CockpitTitleText.Text = who + " — " + CockpitFormat.MonthTitle(cockpit.Period, cockpit.From);
        CockpitSubtitleText.Text = string.Format(
            CockpitFormat.French,
            "{0} au {1:dd/MM} · {2} unité{3} · comparé au budget et à {4}",
            cockpit.InProgress ? "Arrêté" : "Clos",
            ToDateTime(cockpit.AnalysisTo),
            cockpit.UnitCount,
            cockpit.UnitCount > 1 ? "s" : string.Empty,
            cockpit.PreviousYearFrom.Year);

        HeadlinesItemsControl.ItemsSource = cockpit.Headlines.Select(headline => BuildHeadline(headline, cockpit.PreviousYearFrom.Year)).ToArray();

        ApplyLanding(cockpit);

        var heat = cockpit.Heatmap.Select(BuildHeatRow).ToArray();
        HeatmapItemsControl.ItemsSource = heat;
        NoHeatmapText.Visibility = heat.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var highlights = cockpit.Highlights.Select(BuildHighlight).ToArray();
        HighlightsItemsControl.ItemsSource = highlights;
        NoHighlightText.Visibility = highlights.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Une decision que le profil ne peut pas traiter (module ferme) n'est pas proposee.
        var decisions = cockpit.Decisions
            .Where(decision => canOpenModule(decision.TargetModule))
            .Select(BuildDecision)
            .ToArray();
        DecisionsItemsControl.ItemsSource = decisions;
        NoDecisionText.Visibility = decisions.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyMix(cockpit);
    }

    private static HeadlineDisplay BuildHeadline(CockpitHeadline headline, int previousYear)
    {
        var culture = CockpitFormat.French;
        var label = headline.Code == CockpitHeadlineCodes.CashDays ? headline.Label + " (en jours)" : headline.Label;
        var notes = headline.Notes.Count == 0 ? null : string.Join(Environment.NewLine, headline.Notes);

        if (headline.Value is not { } value)
        {
            return HeadlineDisplay.Missing(label, headline.Notes.FirstOrDefault() ?? "Donnée manquante.", notes);
        }

        var valueText = headline.Code switch
        {
            CockpitHeadlineCodes.Revenue => CockpitFormat.Amount(value),
            CockpitHeadlineCodes.CashDays => CockpitFormat.Days(value),
            _ => CockpitFormat.Number(value)
        };

        var extra = headline.Code switch
        {
            CockpitHeadlineCodes.Revenue => headline.Target is null ? "CA validé à date" : "budget à date " + CockpitFormat.Amount(headline.Target),
            CockpitHeadlineCodes.GopPar => headline.MarginPercent is null ? "par chambre disponible" : "marge " + CockpitFormat.Percent(headline.MarginPercent),
            CockpitHeadlineCodes.RevPar => string.Format(culture, "Occ. {0} × ADR {1}", CockpitFormat.Percent(headline.OccupancyRatePercent), CockpitFormat.Number(headline.Adr)),
            CockpitHeadlineCodes.CashDays => headline.DsoDays is null ? "de charges couvertes" : "de charges couvertes · DSO " + CockpitFormat.Days(headline.DsoDays),
            _ => string.Empty
        };

        string gapText;
        string gapKey;

        if (headline.TargetGapPercent is { } gap)
        {
            var against = headline.Code switch
            {
                CockpitHeadlineCodes.CashDays => " vs seuil " + CockpitFormat.Days(headline.Target),
                CockpitHeadlineCodes.GopPar => " vs objectif",
                _ => " vs budget"
            };
            gapText = CockpitFormat.SignedPercent(gap, 1) + against;
            gapKey = headline.Code == CockpitHeadlineCodes.CashDays ? ToneForeground(headline.Tone) : gap >= 0m ? "StatusValidatedForegroundBrush" : "StatusRejectedForegroundBrush";
        }
        else
        {
            gapText = headline.Code == CockpitHeadlineCodes.GopPar ? "pas d'objectif" : "pas de budget";
            gapKey = "TextMutedBrush";
        }

        var tail = " · " + (headline.PreviousYearChangePercent is null
            ? "N-1 —"
            : CockpitFormat.SignedPercent(headline.PreviousYearChangePercent) + " vs " + previousYear.ToString(CultureInfo.InvariantCulture));

        var scale = headline.ScaleMax;
        var fillKey = headline.Code == CockpitHeadlineCodes.CashDays && headline.Tone == CockpitTone.Watch
            ? "StatusSubmittedForegroundBrush"
            : headline.Code == CockpitHeadlineCodes.CashDays && headline.Tone == CockpitTone.Bad
                ? "StatusRejectedForegroundBrush"
                : "AccentActionBrush";

        var tooltip = string.Join(
            Environment.NewLine,
            new[]
            {
                headline.TargetLabel is null ? null : headline.TargetLabel + " : " + FormatHeadlineValue(headline, headline.Target),
                "N-1 : " + FormatHeadlineValue(headline, headline.PreviousYearValue),
                notes
            }.Where(line => !string.IsNullOrEmpty(line)));

        return new HeadlineDisplay(
            label,
            valueText,
            extra,
            gapText,
            gapKey,
            tail,
            fillKey,
            Star(Ratio(value, scale)),
            Star(1d - Ratio(value, scale)),
            Star(Ratio(headline.Target, scale)),
            Star(1d - Ratio(headline.Target, scale)),
            headline.Target is null || scale <= 0m ? Visibility.Collapsed : Visibility.Visible,
            Star(Ratio(headline.PreviousYearValue, scale)),
            Star(1d - Ratio(headline.PreviousYearValue, scale)),
            headline.PreviousYearValue is null || scale <= 0m ? Visibility.Collapsed : Visibility.Visible,
            tooltip)
        {
            CountUp = new CountUpValue(value, valueText, frame => headline.Code switch
            {
                CockpitHeadlineCodes.Revenue => CockpitFormat.Amount(frame),
                CockpitHeadlineCodes.CashDays => CockpitFormat.Days(frame),
                _ => CockpitFormat.Number(frame)
            })
        };
    }

    private static string FormatHeadlineValue(CockpitHeadline headline, decimal? value) => headline.Code switch
    {
        CockpitHeadlineCodes.Revenue => CockpitFormat.Amount(value),
        CockpitHeadlineCodes.CashDays => CockpitFormat.Days(value),
        _ => CockpitFormat.Number(value)
    };

    private static double Ratio(decimal? value, decimal scale) =>
        value is null || scale <= 0m ? 0d : (double)Math.Clamp(value.Value / scale, 0m, 1m);

    private static GridLength Star(double value) => new(Math.Max(0d, value), GridUnitType.Star);

    // Les quatre barres verticales de l'atterrissage, a l'echelle de la plus haute.
    private void ApplyLanding(GroupCockpitResponse? cockpit)
    {
        var landing = cockpit?.Landing;
        var values = new[] { landing?.Realised, landing?.OnTheBooks, landing?.ToCapture, landing?.Budget };
        var max = values.Where(value => value is not null).Select(value => value!.Value).DefaultIfEmpty(0m).Max();

        RealisedBar.Height = BarHeight(landing?.Realised, max);
        OnTheBooksBar.Height = BarHeight(landing?.OnTheBooks, max);
        ToCaptureBar.Height = BarHeight(landing?.ToCapture, max);
        BudgetBar.Height = BarHeight(landing?.Budget, max);

        RealisedValueText.Text = CockpitFormat.Amount(landing?.Realised);
        OnTheBooksValueText.Text = CockpitFormat.Amount(landing?.OnTheBooks);
        ToCaptureValueText.Text = CockpitFormat.Amount(landing?.ToCapture);
        BudgetValueText.Text = CockpitFormat.Amount(landing?.Budget);

        LandingTitleText.Text = (cockpit?.Period switch
        {
            CockpitPeriodKind.Quarter => "Atterrissage du trimestre",
            CockpitPeriodKind.Year => "Atterrissage de l'année",
            _ => "Atterrissage du mois"
        }) + " — où finira-t-on ?";

        LandingValueRun.Text = CockpitFormat.Amount(landing?.Landing);
        LandingGapRun.Text = landing?.LandingGapPercent is null
            ? " (pas de budget)"
            : " (" + CockpitFormat.SignedPercent(landing.LandingGapPercent, 1) + " vs budget)";
        ThemeKey.SetForeground(
            LandingGapRun,
            landing?.LandingGapPercent is not { } gap ? "TextMutedBrush" : gap >= 0m ? "StatusValidatedForegroundBrush" : "StatusRejectedForegroundBrush");

        PaceRun.Text = landing is null
            ? string.Empty
            : cockpit!.InProgress
                ? " · rythme de réservation " + CockpitFormat.SignedPercent(landing.PacePercent, 1) + " vs " + landing.PreviousYear.ToString(CultureInfo.InvariantCulture)
                : " · période close";
        LandingNotesText.Text = landing is null ? string.Empty : string.Join(" ", landing.Notes);
        LandingNotesText.Visibility = string.IsNullOrEmpty(LandingNotesText.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static double BarHeight(decimal? value, decimal max)
    {
        if (value is not { } amount || amount <= 0m || max <= 0m)
        {
            return 0d;
        }

        return Math.Max(3d, LandingBarHeight * (double)(amount / max));
    }

    private static HeatRowDisplay BuildHeatRow(CockpitHeatRow row) => new(
        row.HotelUnitCode,
        row.HotelUnitCode + " · " + row.HotelUnitName + " — cliquez pour le détail de l'unité",
        BuildHeatCell(row.Revenue),
        BuildHeatCell(row.RevPar),
        BuildHeatCell(row.Gop),
        BuildHeatCell(row.Cash),
        BuildHeatCell(row.Entry));

    private static HeatCellDisplay BuildHeatCell(CockpitHeatCell cell) => new(
        cell.Text,
        cell.Tooltip,
        cell.Tone switch
        {
            CockpitTone.Good => "StatusValidatedBackgroundBrush",
            CockpitTone.Watch => "StatusSubmittedBackgroundBrush",
            CockpitTone.Bad => "StatusRejectedBackgroundBrush",
            _ => "SurfaceSubtleBrush"
        },
        cell.Tone == CockpitTone.Neutral ? "TextMutedBrush" : ToneForeground(cell.Tone));

    private static string ToneForeground(CockpitTone tone) => tone switch
    {
        CockpitTone.Good => "StatusValidatedForegroundBrush",
        CockpitTone.Watch => "StatusSubmittedForegroundBrush",
        CockpitTone.Bad => "StatusRejectedForegroundBrush",
        _ => "TextSecondaryBrush"
    };

    private static HighlightDisplay BuildHighlight(CockpitHighlight highlight) => new(
        highlight.Text,
        highlight.Severity switch
        {
            CockpitSeverity.Critical => "StatusRejectedForegroundBrush",
            CockpitSeverity.Attention => "StatusSubmittedForegroundBrush",
            _ => "AccentActionBrush"
        },
        highlight.Severity switch
        {
            CockpitSeverity.Critical => "Critique",
            CockpitSeverity.Attention => "À surveiller",
            _ => "Information"
        });

    private static DecisionDisplay BuildDecision(CockpitDecision decision) => new(
        decision.Label,
        decision.Amount is null ? string.Empty : "Montant : " + CockpitFormat.Amount(decision.Amount),
        decision.Amount is null ? Visibility.Collapsed : Visibility.Visible,
        decision.ActionLabel + " →",
        decision.TargetModule,
        decision.TargetModule switch
        {
            CockpitTargetModules.Treasury => "Ouvrir la trésorerie (ordres de paiement)",
            CockpitTargetModules.Approvals => "Ouvrir les validations",
            CockpitTargetModules.Budget => "Ouvrir le budget",
            CockpitTargetModules.Closing => "Ouvrir la clôture journalière",
            CockpitTargetModules.Revenue => "Ouvrir les recettes journalières",
            _ => null
        });

    // Mix segments / canaux : barre empilee (nuitees) et lignes detaillees.
    private void ApplyMix(GroupCockpitResponse cockpit)
    {
        var mix = cockpit.Mix;
        var culture = CockpitFormat.French;
        var previousYear = cockpit.PreviousYearFrom.Year.ToString(CultureInfo.InvariantCulture);

        MixSummaryText.Text = string.Format(
            culture,
            "Nuitées réalisées du {0:dd/MM} au {1:dd/MM} : {2:N0} (N-1 : {3:N0}) · part OTA {4}{5}.",
            ToDateTime(cockpit.From),
            ToDateTime(cockpit.AnalysisTo),
            mix.RoomNights,
            mix.PreviousYearRoomNights,
            CockpitFormat.Percent(mix.OtaSharePercent),
            mix.OtaShareChangePoints is null ? string.Empty : " (" + CockpitFormat.SignedPoints(mix.OtaShareChangePoints) + " vs " + previousYear + ")");
        MixExpander.Tag = mix.OtaSharePercent is null ? null : "part OTA " + CockpitFormat.Percent(mix.OtaSharePercent);

        SegmentsItemsControl.ItemsSource = ApplyMixRows(mix.Segments, SegmentStackGrid, previousYear);
        ChannelsItemsControl.ItemsSource = ApplyMixRows(mix.Channels, ChannelStackGrid, previousYear);
        MixNotesText.Text = string.Join(" ", mix.Notes);
        MixNotesText.Visibility = mix.Notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static IReadOnlyList<MixRowDisplay> ApplyMixRows(IReadOnlyCollection<CockpitMixRow> rows, Grid stack, string previousYear)
    {
        var culture = CockpitFormat.French;
        var list = rows.OrderByDescending(row => row.RoomNights).ToArray();
        var withNights = list.Where(row => row.RoomNights > 0).ToArray();

        stack.Children.Clear();
        stack.ColumnDefinitions.Clear();

        var display = new List<MixRowDisplay>();

        for (var index = 0; index < list.Length; index++)
        {
            var row = list[index];
            var brushKey = MixBrushKeys[index % MixBrushKeys.Length];
            var position = Array.IndexOf(withNights, row);

            if (position >= 0)
            {
                stack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.RoomNights, GridUnitType.Star) });

                var segment = new Border
                {
                    Margin = new Thickness(position == 0 ? 0 : 1, 0, 0, 0),
                    CornerRadius = new CornerRadius(position == 0 ? 4 : 0, position == withNights.Length - 1 ? 4 : 0, position == withNights.Length - 1 ? 4 : 0, position == 0 ? 4 : 0),
                    ToolTip = string.Format(culture, "{0} : {1:N0} nuitées ({2})", row.Label, row.RoomNights, CockpitFormat.Percent(row.SharePercent, 1))
                };
                segment.SetResourceReference(Border.BackgroundProperty, brushKey);
                Grid.SetColumn(segment, stack.ColumnDefinitions.Count - 1);
                stack.Children.Add(segment);
            }

            display.Add(new MixRowDisplay(
                row.Label,
                brushKey,
                row.IsOta ? Visibility.Visible : Visibility.Collapsed,
                row.RoomNights.ToString("N0", culture),
                CockpitFormat.Percent(row.SharePercent, 1),
                row.ShareChangePoints is null ? "—" : CockpitFormat.SignedPoints(row.ShareChangePoints),
                row.ShareChangePoints is null or 0m ? "TextMutedBrush" : "TextSecondaryBrush",
                CockpitFormat.Amount(row.RoomRevenue),
                string.Format(
                    culture,
                    "{0} ({1}) : {2:N0} nuitées, {3} du CA hébergement ; part N-1 {4} ({5})",
                    row.Label,
                    row.Code,
                    row.RoomNights,
                    CockpitFormat.Percent(row.RevenueSharePercent, 1),
                    CockpitFormat.Percent(row.PreviousYearSharePercent, 1),
                    previousYear)));
        }

        return display;
    }

    // ------------------------------------------------------------------ Tableau complet

    private void ApplyOverview(GroupOverviewResponse overview)
    {
        var culture = CultureInfo.CurrentCulture;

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
        ApplyGauges(overview);
        HiddenSectionsText.Text = SectionsPanel.HiddenSectionsText;
        HiddenSectionsText.Visibility = string.IsNullOrEmpty(SectionsPanel.HiddenSectionsText) ? Visibility.Collapsed : Visibility.Visible;

        var alerts = overview.Alerts.Select(BuildAlert).ToArray();
        AlertsItemsControl.ItemsSource = alerts;
        AlertsExpander.Header = alerts.Length == 0
            ? "Alertes de direction"
            : string.Format(culture, "Alertes de direction ({0})", alerts.Length);
        NoAlertText.Visibility = alerts.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var rows = overview.Units.Select(BuildUnitRow).ToArray();
        UnitsDataGrid.ItemsSource = rows;
        RankingExpander.Tag = string.Format(culture, "{0} unité(s), triées par CA validé", rows.Length);
        NoUnitText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyMonthlyCharts(overview, MonthlyChart, OccupancyChart);
        MonthlyChartTitle.Text = string.Format(culture, "CA validé par mois — {0}", overview.Charts.Year);
        OccupancyChartTitle.Text = string.Format(culture, "Taux d'occupation par mois — {0}", overview.Charts.Year);
        ApplyCategories(overview.Charts.Categories);
        TopUnitsItemsControl.ItemsSource = BuildTopUnits(overview.Units);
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
            CollectionText = KpiDisplay.FormatValue(row.CollectionRatePercent, KpiUnit.Percentage, culture),
            CollectionSort = row.CollectionRatePercent ?? decimal.MinValue,
            CollectionBrushKey = CollectionRateRules.IsGapAlert(row.CollectionRatePercent) ? "StatusRejectedForegroundBrush" : "TextSecondaryBrush",
            CollectionTooltip = row.CollectionRatePercent is null
                ? "Pas de taux : aucun CA validé sur la période, ou encaissements non communiqués (droit de lecture de la trésorerie)."
                : "Encaissements confirmés / CA validé de la période (alerte au-delà de 25 % d'écart).",
            UnclosedDayCount = row.UnclosedDayCount,
            UnclosedBrushKey = row.UnclosedDayCount > 0 ? "StatusRejectedForegroundBrush" : "TextPrimaryBrush"
        };
    }

    /// <summary>
    /// Les jauges des indicateurs par domaine : realisation du budget A DATE de la periode lue
    /// (CA valide / objectif de la meme fenetre) et taux d'encaissement de la section Tresorerie ;
    /// tiret quand le serveur n'a pas de valeur, « n.c. » sans lecture de la tresorerie.
    /// </summary>
    private void ApplyGauges(GroupOverviewResponse overview)
    {
        var culture = CultureInfo.CurrentCulture;
        var budget = overview.BudgetToDate;
        BudgetGauge.Value = budget?.AchievementPercent is { } achievement ? (double)achievement : null;
        BudgetGauge.ToolTip = budget is null
            ? null
            : string.Join(
                Environment.NewLine,
                new[]
                {
                    "CA validé de la période / budget à date de la même période (objectif mensuel × jours couverts / jours du mois).",
                    string.Format(culture, "CA validé : {0} · budget à date : {1}", FormatAmount(budget.Revenue), FormatAmount(budget.Target))
                }.Concat(budget.Notes));

        var rate = overview.Sections
            .SelectMany(section => section.Indicators)
            .FirstOrDefault(indicator => indicator.Code == KpiCodes.CollectionRate);
        CollectionGauge.Value = rate is { Withheld: false, Value: { } value } ? (double)value : null;
        CollectionGauge.ValueText = rate is { Withheld: true } ? "n.c." : null;
        CollectionGauge.ToolTip = rate is null
            ? null
            : rate.Withheld
                ? "Non communiqué : le taux d'encaissement exige le droit de lecture de la trésorerie."
                : string.Join(
                    Environment.NewLine,
                    new[] { "Encaissements confirmés / CA validé × 100, même période, même périmètre." }.Concat(rate.Notes));
    }

    internal static string FormatAmount(decimal? value) =>
        value is null ? "—" : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    internal static string FormatPercent(decimal? value) =>
        value is null ? "—" : string.Format(CultureInfo.CurrentCulture, "{0:N1} %", value.Value);

    internal static double? ToDouble(decimal? value) => value is null ? null : (double)value.Value;

    internal static DateTime ToDateTime(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private sealed record HeadlineDisplay(
        string Label,
        string ValueText,
        string ExtraText,
        string GapText,
        string GapKey,
        string TailText,
        string FillKey,
        GridLength FillWidth,
        GridLength FillRest,
        GridLength TargetLeft,
        GridLength TargetRight,
        Visibility TargetVisibility,
        GridLength PreviousLeft,
        GridLength PreviousRight,
        Visibility PreviousVisibility,
        string? Tooltip)
    {
        /// <summary>Le compteur du chiffre-cle (null : texte fixe, jamais anime).</summary>
        public CountUpValue? CountUp { get; init; }

        public CountUpValue ValueCountUp => CountUp ?? CountUpValue.Static(ValueText);

        // Donnee manquante ou retenue : un tiret, la raison en bas de carte, aucune barre.
        public static HeadlineDisplay Missing(string label, string reason, string? tooltip) => new(
            label,
            "—",
            string.Empty,
            string.Empty,
            "TextMutedBrush",
            reason,
            "AccentActionBrush",
            new GridLength(0d, GridUnitType.Star),
            new GridLength(1d, GridUnitType.Star),
            new GridLength(0d, GridUnitType.Star),
            new GridLength(1d, GridUnitType.Star),
            Visibility.Collapsed,
            new GridLength(0d, GridUnitType.Star),
            new GridLength(1d, GridUnitType.Star),
            Visibility.Collapsed,
            tooltip);
    }

    private sealed record HeatCellDisplay(string Text, string? Tooltip, string BackgroundKey, string ForegroundKey);

    private sealed record HeatRowDisplay(
        string Code,
        string RowTooltip,
        HeatCellDisplay Revenue,
        HeatCellDisplay RevPar,
        HeatCellDisplay Gop,
        HeatCellDisplay Cash,
        HeatCellDisplay Entry);

    private sealed record HighlightDisplay(string Text, string DotKey, string SeverityLabel);

    private sealed record DecisionDisplay(
        string Label,
        string Detail,
        Visibility DetailVisibility,
        string ActionText,
        string Module,
        string? ActionTooltip);

    private sealed record MixRowDisplay(
        string Label,
        string BrushKey,
        Visibility OtaVisibility,
        string NightsText,
        string ShareText,
        string ChangeText,
        string ChangeKey,
        string RevenueText,
        string Tooltip);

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

        public string CollectionText { get; init; } = "—";

        public decimal CollectionSort { get; init; }

        public string CollectionBrushKey { get; init; } = "TextMutedBrush";

        public string CollectionTooltip { get; init; } = string.Empty;

        public int UnclosedDayCount { get; init; }

        public string UnclosedBrushKey { get; init; } = string.Empty;
    }
}
