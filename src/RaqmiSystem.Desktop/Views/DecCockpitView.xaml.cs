using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Cockpit DEC : le poste de controle quotidien de la Direction de l'Exploitation
/// et du Controle. Files de travail du jour (recettes soumises a valider, retard
/// de cloture, recettes rejetees, ordres de paiement en attente), sante du jour
/// par unite, indicateurs de charge. Lecture pure : tous les chiffres viennent du
/// serveur (GetDecCockpitAsync), la vue ne fait que du formatage d'affichage.
///
/// Vue de module autonome : elle ne connait ni MainWindow ni les autres vues,
/// tout passe par le <see cref="ModuleViewContext"/> recu dans Initialize().
/// La navigation vers les modules concernes est DEMANDEE via l'evenement
/// <see cref="NavigateRequested"/> ; c'est la fenetre qui s'y abonne et navigue.
/// </summary>
public partial class DecCockpitView : UserControl
{
    // Index des onglets cibles dans MainTabs (voir MainWindow.xaml.cs :
    // NavigateToModule / CanOpenModule). La vue ne navigue pas elle-meme :
    // elle transmet cet index via NavigateRequested.
    private const int RevenueTabIndex = 2;
    private const int ClosingTabIndex = 5;
    private const int TreasuryTabIndex = 6;

    private ModuleViewContext? context;

    /// <summary>
    /// Demande de navigation vers l'onglet de module donne (index de MainTabs).
    /// Cablage attendu cote fenetre, dans InitializeModuleViews :
    /// DecCockpitView.NavigateRequested += tabIndex =&gt;
    ///     { if (CanOpenModule(tabIndex)) NavigateToModule(tabIndex); };
    /// </summary>
    public event Action<int>? NavigateRequested;

    public DecCockpitView()
    {
        InitializeComponent();

        // Les StringFormat XAML (N2, dd/MM/yyyy) suivent la meme culture que le
        // code : sans cela, WPF formate en en-US quelle que soit la culture du poste.
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);

        InitializeDefaults();
    }

    /// <summary>
    /// Memorise le contexte prete par la fenetre. Aucun appel reseau ici : le
    /// premier chargement est declenche par LoadAsync(). Module en lecture pure
    /// sous dashboard.read : aucun bouton d'ecriture a conditionner.
    /// </summary>
    public void Initialize(ModuleViewContext context)
    {
        this.context = context;
    }

    /// <summary>
    /// (Re)charge le cockpit pour la date selectionnee. Sort silencieusement tant
    /// qu'aucun contexte n'est fourni ou que l'utilisateur n'est pas connecte.
    /// </summary>
    public async Task LoadAsync()
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(() => LoadCockpitAsync(current));
    }

    /// <summary>
    /// Vide grilles et indicateurs : appele a la deconnexion pour ne jamais
    /// laisser les donnees d'un utilisateur a l'ecran du suivant.
    /// </summary>
    public void ResetState()
    {
        PendingValidationDataGrid.ItemsSource = null;
        ClosingBacklogDataGrid.ItemsSource = null;
        RejectedDataGrid.ItemsSource = null;
        PaymentOrdersDataGrid.ItemsSource = null;
        HealthDataGrid.ItemsSource = null;

        PendingValidationCountText.Text = "0";
        ClosingBacklogCountText.Text = "0";
        RejectedCountText.Text = "0";
        PaymentOrdersCountText.Text = "0";

        foreach (var (value, caption) in IndicatorTexts())
        {
            SetIndicator(value, caption, "—", string.Empty, "TextPrimaryBrush");
        }

        InitializeDefaults();
    }

    private IEnumerable<(TextBlock Value, TextBlock Caption)> IndicatorTexts()
    {
        yield return (IndicatorPendingCountText, IndicatorPendingAmountText);
        yield return (IndicatorBacklogDaysText, IndicatorOldestClosingText);
        yield return (IndicatorRejectedText, IndicatorRejectedCaptionText);
        yield return (IndicatorPaymentOrdersText, IndicatorPaymentOrdersAmountText);
        yield return (IndicatorAttentionText, IndicatorAttentionCaptionText);
    }

    // Une tuile d'indicateur : la valeur prend la teinte semantique du theme quand la file
    // n'est pas vide (par reference de ressource, pour suivre la bascule clair / sombre).
    private static void SetIndicator(TextBlock value, TextBlock caption, string valueText, string captionText, string brushKey)
    {
        value.Text = valueText;
        value.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        caption.Text = captionText;
        caption.ToolTip = string.IsNullOrEmpty(captionText) ? null : captionText;
    }

    // Date par defaut : aujourd'hui, en heure locale du poste (DateTime.Today,
    // jamais l'horloge UTC - convention constante du depot pour les calendriers).
    private void InitializeDefaults()
    {
        CockpitDatePicker.SelectedDate = DateTime.Today;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || !current.ApiClient.IsAuthenticated)
        {
            return;
        }

        await current.RunAsync(async () =>
        {
            await LoadCockpitAsync(current);
            current.SetStatus("Cockpit DEC actualisé.");
        });
    }

    private async Task LoadCockpitAsync(ModuleViewContext current)
    {
        var date = CockpitDatePicker.SelectedDate is DateTime selected
            ? DateOnly.FromDateTime(selected)
            : DateOnly.FromDateTime(DateTime.Today);

        var cockpit = await current.ApiClient.GetDecCockpitAsync(current.ApiBaseUrl, date);
        var culture = CultureInfo.CurrentCulture;

        // Files de travail : listes deja triees par age decroissant par le serveur.
        PendingValidationDataGrid.ItemsSource = cockpit.PendingValidations;
        ClosingBacklogDataGrid.ItemsSource = cockpit.ClosingBacklog
            .Select(unit => BacklogRow.From(unit, culture))
            .ToArray();
        RejectedDataGrid.ItemsSource = cockpit.RejectedRevenues;
        PaymentOrdersDataGrid.ItemsSource = cockpit.PendingPaymentOrders
            .Select(order => PaymentOrderRow.From(order, cockpit.Date))
            .ToArray();
        HealthDataGrid.ItemsSource = cockpit.UnitHealth
            .Select(row => HealthRow.From(row, culture))
            .ToArray();

        // Les gros nombres des cartes : ce sont les compteurs renvoyes par l'API,
        // jamais un Items.Count recalcule localement.
        PendingValidationCountText.Text = cockpit.PendingValidationCount.ToString(culture);
        ClosingBacklogCountText.Text = cockpit.ClosingBacklogDayCount.ToString(culture);
        RejectedCountText.Text = cockpit.RejectedCount.ToString(culture);
        // Null = file RETENUE par le serveur (pas de lecture de la tresorerie) : un tiret, pas
        // un zero qui laisserait croire qu'aucun ordre n'attend.
        PaymentOrdersCountText.Text = cockpit.PendingPaymentOrderCount is { } orderCount
            ? orderCount.ToString(culture)
            : "—";
        PaymentOrdersCountText.ToolTip = cockpit.PendingPaymentOrderCount is null
            ? "Non communiqué : la file des ordres de paiement exige le droit de lecture sur la trésorerie."
            : null;

        ApplyIndicators(cockpit, culture);

        // La base de calcul est dite avec les chiffres, comme sur le tableau de bord PDG : la
        // colonne « Occupation du jour » affiche « chambres occupées / chambres actives », les
        // memes numerateur et denominateur que l'ecran Hébergement & occupation.
        HealthSubtitleTextBlock.Text = string.Format(
            culture,
            "Recette du {0}, clôture du {0} et occupation du {1} (chambres occupées / chambres actives, "
                + "tout séjour non annulé et non no-show occupant sa chambre). "
                + "Une unité sans recette d'hier et sans clôture est surlignée.",
            cockpit.Yesterday.ToString("dd/MM/yyyy", culture),
            cockpit.Date.ToString("dd/MM/yyyy", culture));
    }

    // Les cinq tuiles de charge. Les valeurs sont les compteurs et montants de l'API ; le seul
    // decompte local est celui des lignes que le serveur a marquees « a surveiller ».
    private void ApplyIndicators(DecCockpitResponse cockpit, CultureInfo culture)
    {
        var pending = cockpit.PendingValidationCount;
        SetIndicator(
            IndicatorPendingCountText,
            IndicatorPendingAmountText,
            pending.ToString(culture),
            pending > 0
                ? string.Format(culture, "{0:N2} à valider", cockpit.PendingValidationAmount)
                : "Rien en attente",
            pending > 0 ? "StatusSubmittedForegroundBrush" : "TextPrimaryBrush");

        var backlogUnits = cockpit.ClosingBacklog.Count;
        SetIndicator(
            IndicatorBacklogDaysText,
            IndicatorOldestClosingText,
            cockpit.ClosingBacklogDayCount.ToString(culture),
            cockpit.OldestClosingDelay is { } delay
                ? string.Format(
                    culture,
                    "{0} unité{1} · la plus ancienne le {2:dd/MM} ({3} j)",
                    backlogUnits,
                    backlogUnits > 1 ? "s" : string.Empty,
                    delay.BusinessDate.ToDateTime(TimeOnly.MinValue),
                    delay.AgeDays)
                : "Aucun retard de clôture",
            cockpit.ClosingBacklogDayCount > 0 ? "StatusRejectedForegroundBrush" : "TextPrimaryBrush");

        SetIndicator(
            IndicatorRejectedText,
            IndicatorRejectedCaptionText,
            cockpit.RejectedCount.ToString(culture),
            cockpit.RejectedCount > 0 ? "à corriger par les unités" : "Aucune correction attendue",
            cockpit.RejectedCount > 0 ? "StatusRejectedForegroundBrush" : "TextPrimaryBrush");

        // Null = file RETENUE par le serveur (pas de lecture de la tresorerie) : un tiret
        // explique, jamais un zero qui laisserait croire qu'aucun ordre n'attend.
        if (cockpit.PendingPaymentOrderCount is { } orders)
        {
            SetIndicator(
                IndicatorPaymentOrdersText,
                IndicatorPaymentOrdersAmountText,
                orders.ToString(culture),
                orders > 0
                    ? string.Format(culture, "{0:N2} à approuver", cockpit.PendingPaymentOrderAmount ?? 0m)
                    : "Aucun ordre en attente",
                orders > 0 ? "StatusSubmittedForegroundBrush" : "TextPrimaryBrush");
        }
        else
        {
            SetIndicator(
                IndicatorPaymentOrdersText,
                IndicatorPaymentOrdersAmountText,
                "—",
                "Non communiqué : droit de lecture sur la trésorerie requis",
                "TextMutedBrush");
        }

        var attention = cockpit.UnitHealth.Count(row => row.NeedsAttention);
        SetIndicator(
            IndicatorAttentionText,
            IndicatorAttentionCaptionText,
            string.Format(culture, "{0} / {1}", attention, cockpit.UnitHealth.Count),
            attention > 0 ? "sans recette ni clôture d'hier" : "Toutes les unités sont à jour",
            attention > 0 ? "StatusSubmittedForegroundBrush" : "TextPrimaryBrush");
    }

    // Boutons "Ouvrir" des files de travail : la vue demande la navigation, la
    // fenetre l'execute (aucune reference a MainWindow ici). Le module cible
    // applique ses propres permissions de lecture.
    private void OpenRevenueRow_Click(object sender, RoutedEventArgs e)
    {
        NavigateRequested?.Invoke(RevenueTabIndex);
    }

    private void OpenClosingRow_Click(object sender, RoutedEventArgs e)
    {
        NavigateRequested?.Invoke(ClosingTabIndex);
    }

    private void OpenTreasuryRow_Click(object sender, RoutedEventArgs e)
    {
        NavigateRequested?.Invoke(TreasuryTabIndex);
    }

    /// <summary>
    /// Ligne d'affichage du retard de cloture : formatage pur, aucun chiffre recalcule. Les
    /// jours consecutifs s'ecrivent en plage (« 29/11 → 08/12 »), la liste complete reste en
    /// info-bulle.
    /// </summary>
    private sealed record BacklogRow(
        string HotelUnitCode,
        string? HotelUnitName,
        int MissingCount,
        string MissingDatesDisplay,
        string MissingDatesTooltip,
        DateOnly OldestMissingDate,
        int OldestAgeDays)
    {
        public static BacklogRow From(DecClosingBacklogUnit unit, CultureInfo culture)
        {
            var runs = DateRuns.Collapse(unit.MissingDates)
                .Select(run => run.First == run.Last
                    ? run.First.ToString("dd/MM", culture)
                    : string.Format(
                        culture,
                        "{0} → {1} ({2} j)",
                        run.First.ToString("dd/MM", culture),
                        run.Last.ToString("dd/MM", culture),
                        run.Last.DayNumber - run.First.DayNumber + 1));

            return new BacklogRow(
                unit.HotelUnitCode,
                unit.HotelUnitName,
                unit.MissingDates.Count,
                string.Join(", ", runs),
                "Journées non clôturées : "
                    + string.Join(", ", unit.MissingDates.Order().Select(day => day.ToString("dd/MM/yyyy", culture))),
                unit.OldestMissingDate,
                unit.OldestAgeDays);
        }
    }

    /// <summary>
    /// Ligne d'affichage d'un ordre de paiement en attente. Seule mise en forme ajoutee :
    /// l'echeance deja passee a la date du cockpit, signalee en rouge.
    /// </summary>
    private sealed record PaymentOrderRow(
        Guid Id,
        DateOnly OrderDate,
        string Beneficiary,
        decimal Amount,
        DateOnly DueDate,
        string BankAccountCode,
        int AgeDays,
        bool IsOverdue,
        string? DueTooltip)
    {
        public static PaymentOrderRow From(DecPendingPaymentOrderItem order, DateOnly cockpitDate)
        {
            var daysPast = cockpitDate.DayNumber - order.DueDate.DayNumber;

            return new PaymentOrderRow(
                order.Id,
                order.OrderDate,
                order.Beneficiary,
                order.Amount,
                order.DueDate,
                order.BankAccountCode,
                order.AgeDays,
                IsOverdue: daysPast > 0,
                DueTooltip: daysPast > 0
                    ? $"Échéance dépassée de {daysPast} jour{(daysPast > 1 ? "s" : string.Empty)} et ordre toujours en brouillon."
                    : null);
        }
    }

    /// <summary>
    /// Ligne d'affichage de la sante d'une unite : formatage pur des chiffres
    /// serveur. La recette d'hier est la validee, ou a defaut la soumise - le
    /// badge "Soumise" la marque alors comme provisoire ; un brouillon ou une
    /// rejetee n'est pas un chiffre exploitable et s'affiche en tiret.
    /// </summary>
    private sealed record HealthRow(
        string HotelUnitCode,
        string HotelUnitName,
        DailyRevenueStatus? RevenueStatus,
        string RevenueDisplay,
        bool YesterdayClosed,
        string OccupancyDisplay,
        bool NeedsAttention)
    {
        public static HealthRow From(DecUnitHealthRow row, CultureInfo culture)
        {
            var revenueDisplay = row.YesterdayRevenueTotal is { } total
                ? total.ToString("N2", culture)
                : "—";

            var occupancyDisplay = row.OccupancyRatePercent is { } rate
                ? string.Format(culture, "{0}/{1} · {2} %", row.OccupiedRooms, row.ActiveRooms, rate.ToString("N0", culture))
                : "—";

            return new HealthRow(
                row.HotelUnitCode,
                row.HotelUnitName,
                row.YesterdayRevenueStatus,
                revenueDisplay,
                row.YesterdayClosed,
                occupancyDisplay,
                row.NeedsAttention);
        }
    }
}
