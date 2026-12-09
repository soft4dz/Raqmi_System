using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Alimentation comptable (module 5.6).
///
/// LE BOUTON DE CENTRALISATION RESTE ETEINT TANT QU'UN APERCU N'A PAS ETE DEMANDE, et il ne
/// s'allume que si l'apercu ne porte AUCUN blocage. On ne comptabilise pas ce qu'on n'a pas vu :
/// c'est la regle d'un comptable, et l'ecran la fait respecter au lieu de la rappeler.
///
/// L'APERCU EST RECALCULE PAR LE SERVEUR, jamais reconstitue ici. Le meme code produit l'apercu et
/// l'ecriture, donc ce qui est montre EST ce qui sera ecrit - une seconde implementation cote
/// client finirait par montrer autre chose que ce qu'elle poste.
/// </summary>
public partial class AccountingFeedView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    /// <summary>L'apercu affiche, ou nul tant qu'aucun n'a ete demande.</summary>
    private SalesCentralisationPreview? preview;

    public AccountingFeedView()
    {
        InitializeComponent();

        var today = DateTime.Today;
        DatePicker.SelectedDate = today.AddDays(-1);
        FromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        ToPicker.SelectedDate = today;
        AutoToPicker.SelectedDate = today;
        AutoFromPicker.SelectedDate = today.AddMonths(-1);
        AutoStartsOnPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        preview = null;
        PreviewGrid.ItemsSource = null;
        RunsGrid.ItemsSource = null;
        SchemesGrid.ItemsSource = null;
        PendingGrid.ItemsSource = null;
        PostingsGrid.ItemsSource = null;
        AutoSettingsGrid.ItemsSource = null;
        BlockingPanel.Visibility = Visibility.Collapsed;
        BalanceText.Text = string.Empty;
        ClearPreviewTotals();
        ClearSchemeForm();
    }

    public Task LoadAsync() => Run(LoadInnerAsync);

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        IsEnabled = false;

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
            ApplyPermissions();
        }
    }

    /// <summary>
    /// Confort d'interface : le serveur refuse de toute facon. DEFINIR le schema et CENTRALISER
    /// sont deux cles distinctes - la premiere decide quels comptes recoivent le chiffre
    /// d'affaires, la seconde est un geste d'exploitation repete.
    /// </summary>
    private void ApplyPermissions()
    {
        var configure = context?.HasPermission(PermissionCatalog.PostingConfigure) == true;
        var run = context?.HasPermission(PermissionCatalog.PostingRun) == true;

        SchemeFormPanel.IsEnabled = configure;
        AutoSettingsPanel.IsEnabled = configure;
        AutoRunButton.IsEnabled = run;

        // Rien a comptabiliser tant que l'apercu n'existe pas, qu'il bloque, ou qu'il est vide.
        CentraliseButton.IsEnabled = run
            && preview is { Blocking.Count: 0, InvoiceCount: > 0 };
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void RangeChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadRunsAsync);

    private async void PreviewClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TryReadTarget(out var unit, out var date))
        {
            return;
        }

        var token = generation;
        var result = await context!.ApiClient.PreviewCentralisationAsync(context.ApiBaseUrl, unit, date);

        if (token != generation)
        {
            return;
        }

        ShowPreview(result);
    });

    private async void CentraliseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TryReadTarget(out var unit, out var date))
        {
            return;
        }

        var run = await context!.ApiClient.CentraliseSalesAsync(context.ApiBaseUrl, unit, date);

        context.SetStatus(
            $"Journée du {run.BusinessDate:dd/MM/yyyy} portée en brouillon : {run.InvoiceCount} facture(s), "
            + $"{run.TotalInclVat.ToString("N2", CultureInfo.CurrentCulture)} TTC. "
            + "Elle attend d'être comptabilisée dans Comptabilité SCF.");

        // L'apercu est redemande : il porte desormais le blocage « journee deja centralisee »,
        // ce qui eteint le bouton et evite un second clic sans rien expliquer.
        ShowPreview(await context.ApiClient.PreviewCentralisationAsync(context.ApiBaseUrl, unit, date));

        await LoadRunsAsync();
    });

    private async void SaveSchemeClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        await context!.ApiClient.SavePostingSchemeAsync(
            context.ApiBaseUrl,
            new SaveSalesPostingSchemeRequest(
                SchemeJournalBox.Text,
                SchemeCustomerBox.Text,
                NullIfBlank(SchemeUnitBox.Text),
                NullIfBlank(Revenue0Box.Text),
                NullIfBlank(Revenue9Box.Text),
                NullIfBlank(Revenue19Box.Text),
                NullIfBlank(Vat9Box.Text),
                NullIfBlank(Vat19Box.Text)));

        await LoadSchemesAsync();
    });

    /// <summary>Choisir un schema le charge dans le formulaire : le modifier est le geste courant.</summary>
    private void SchemeSelected(object sender, SelectionChangedEventArgs e)
    {
        if (SchemesGrid.SelectedItem is not SalesPostingSchemeResponse scheme)
        {
            return;
        }

        SchemeUnitBox.Text = scheme.HotelUnitCode ?? string.Empty;
        SchemeJournalBox.Text = scheme.JournalCode;
        SchemeCustomerBox.Text = scheme.CustomerAccountCode;
        Revenue0Box.Text = scheme.RevenueAccountVat0 ?? string.Empty;
        Revenue9Box.Text = scheme.RevenueAccountVat9 ?? string.Empty;
        Revenue19Box.Text = scheme.RevenueAccountVat19 ?? string.Empty;
        Vat9Box.Text = scheme.VatAccountVat9 ?? string.Empty;
        Vat19Box.Text = scheme.VatAccountVat19 ?? string.Empty;
    }

    private void ShowPreview(SalesCentralisationPreview result)
    {
        preview = result;

        PreviewGrid.ItemsSource = result.Lines;
        PreviewInvoicesText.Text = result.InvoiceCount.ToString(CultureInfo.CurrentCulture);
        PreviewExclVatText.Text = result.TotalExclVat.ToString("N2", CultureInfo.CurrentCulture);
        PreviewVatText.Text = result.TotalVat.ToString("N2", CultureInfo.CurrentCulture);
        PreviewInclVatText.Text = result.TotalInclVat.ToString("N2", CultureInfo.CurrentCulture);

        var debit = result.Lines.Sum(line => line.Debit);
        var credit = result.Lines.Sum(line => line.Credit);

        BalanceText.Text = result.Lines.Count == 0
            ? string.Empty
            : debit == credit
                ? $"Équilibrée — {debit.ToString("N2", CultureInfo.CurrentCulture)} au débit comme au crédit."
                : $"DÉSÉQUILIBRÉE — {debit.ToString("N2", CultureInfo.CurrentCulture)} au débit, "
                    + $"{credit.ToString("N2", CultureInfo.CurrentCulture)} au crédit.";

        BlockingPanel.Visibility = result.Blocking.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BlockingText.Text = string.Join("  ", result.Blocking);

        if (result.Blocking.Count == 0 && result.InvoiceCount == 0)
        {
            BlockingPanel.Visibility = Visibility.Visible;
            BlockingText.Text = "Aucune facture émise pour cette unité ce jour-là : il n'y a rien à porter.";
        }

        ApplyPermissions();
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        await LoadSchemesAsync();
        await LoadRunsAsync();
        await LoadAutomaticAsync();
    }

    private async Task LoadSchemesAsync()
    {
        var token = generation;
        var schemes = await context!.ApiClient.GetPostingSchemesAsync(context.ApiBaseUrl);

        if (token == generation)
        {
            SchemesGrid.ItemsSource = schemes;
        }
    }

    private async Task LoadRunsAsync()
    {
        if (context is null
            || FromPicker.SelectedDate is not DateTime from
            || ToPicker.SelectedDate is not DateTime to)
        {
            return;
        }

        var token = generation;
        var runs = await context.ApiClient.GetCentralisationsAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));

        if (token != generation)
        {
            return;
        }

        RunsGrid.ItemsSource = runs;

        MetricRunsText.Text = runs.Count.ToString(CultureInfo.CurrentCulture);
        MetricInvoicesText.Text = runs.Sum(run => run.InvoiceCount).ToString(CultureInfo.CurrentCulture);
        MetricRevenueText.Text = runs.Sum(run => run.TotalExclVat).ToString("N2", CultureInfo.CurrentCulture);
        MetricVatText.Text = runs.Sum(run => run.TotalVat).ToString("N2", CultureInfo.CurrentCulture);
    }

    private bool TryReadTarget(out string unit, out DateOnly date)
    {
        unit = UnitBox.Text?.Trim() ?? string.Empty;
        date = default;

        if (string.IsNullOrWhiteSpace(unit))
        {
            context!.SetStatus("Indiquez l'unité dont vous voulez porter la journée.", true);
            return false;
        }

        if (DatePicker.SelectedDate is not DateTime selected)
        {
            context!.SetStatus("Choisissez la journée à porter.", true);
            return false;
        }

        date = DateOnly.FromDateTime(selected);

        return true;
    }

    private void ClearPreviewTotals()
    {
        PreviewInvoicesText.Text = "—";
        PreviewExclVatText.Text = "—";
        PreviewVatText.Text = "—";
        PreviewInclVatText.Text = "—";
        MetricRunsText.Text = "—";
        MetricInvoicesText.Text = "—";
        MetricRevenueText.Text = "—";
        MetricVatText.Text = "—";
    }

    private void ClearSchemeForm()
    {
        SchemeUnitBox.Clear();
        SchemeJournalBox.Clear();
        SchemeCustomerBox.Clear();
        Revenue0Box.Clear();
        Revenue9Box.Clear();
        Revenue19Box.Clear();
        Vat9Box.Clear();
        Vat19Box.Clear();
    }


    // ------------------------------------------------------ Ecritures automatiques (P1-6)

    private async void AutoRefreshClick(object sender, RoutedEventArgs e) => await Run(LoadAutomaticAsync);

    /// <summary>
    /// Le meme passage que celui du serveur, tout de suite. Le resultat dit ce qui a ete fait ET ce
    /// qui a ete refuse, piece par piece : un refus muet laisserait croire que tout est porte.
    /// </summary>
    private async void AutoRunClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var report = await context!.ApiClient.RunAutomaticPostingsAsync(context.ApiBaseUrl, NullIfBlank(AutoUnitBox.Text));

        AutoRunText.Text =
            $"{report.Generated} écriture(s) générée(s), {report.Posted} comptabilisée(s), {report.Reversed} contre-passée(s), "
            + $"{report.DraftsCancelled} brouillon(s) annulé(s), {report.Abandoned} brouillon(s) abandonné(s) libéré(s), "
            + $"{report.Pending} pièce(s) en attente."
            + (report.Problems.Count > 0 ? "  Refus : " + string.Join("  ", report.Problems) : string.Empty);

        context.SetStatus(report.Problems.Count > 0
            ? "Passage terminé avec des refus : voir le détail."
            : "Passage des écritures automatiques terminé.", report.Problems.Count > 0);

        await LoadAutomaticAsync();
    });

    private async void SaveAutoSettingsClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (AutoStartsOnPicker.SelectedDate is not DateTime startsOn)
        {
            context!.SetStatus("La date de départ est obligatoire : rien d'antérieur ne sera porté.", true);
            return;
        }

        await context!.ApiClient.SaveAutomaticPostingSettingsAsync(
            context.ApiBaseUrl,
            new SaveAutomaticPostingSettingsRequest(
                AutoEnabledCheckBox.IsChecked == true,
                DateOnly.FromDateTime(startsOn),
                NullIfBlank(AutoSettingsUnitBox.Text),
                AutoPostImmediatelyCheckBox.IsChecked == true,
                NullIfBlank(AutoCashJournalBox.Text),
                NullIfBlank(AutoBankJournalBox.Text),
                NullIfBlank(AutoCashAccountBox.Text),
                NullIfBlank(AutoCardAccountBox.Text),
                NullIfBlank(AutoChequeAccountBox.Text),
                NullIfBlank(AutoTransferAccountBox.Text),
                NullIfBlank(AutoUnallocatedAccountBox.Text),
                NullIfBlank(AutoPurchaseJournalBox.Text),
                NullIfBlank(AutoSupplierAccountBox.Text),
                NullIfBlank(AutoExpenseAccountBox.Text),
                NullIfBlank(AutoPurchaseVatAccountBox.Text),
                NullIfBlank(AutoStampDutyAccountBox.Text)));

        context.SetStatus("Réglages des écritures automatiques enregistrés.");
        await LoadAutomaticAsync();
    });

    private void AutoSettingsSelected(object sender, SelectionChangedEventArgs e)
    {
        if (AutoSettingsGrid.SelectedItem is not AutomaticPostingSettingsResponse settings)
        {
            return;
        }

        AutoSettingsUnitBox.Text = settings.HotelUnitCode ?? string.Empty;
        AutoStartsOnPicker.SelectedDate = settings.StartsOn.ToDateTime(TimeOnly.MinValue);
        AutoEnabledCheckBox.IsChecked = settings.IsEnabled;
        AutoPostImmediatelyCheckBox.IsChecked = settings.PostImmediately;
        AutoCashJournalBox.Text = settings.CashJournalCode ?? string.Empty;
        AutoBankJournalBox.Text = settings.BankJournalCode ?? string.Empty;
        AutoCashAccountBox.Text = settings.CashAccountCode ?? string.Empty;
        AutoCardAccountBox.Text = settings.CardAccountCode ?? string.Empty;
        AutoChequeAccountBox.Text = settings.ChequeAccountCode ?? string.Empty;
        AutoTransferAccountBox.Text = settings.TransferAccountCode ?? string.Empty;
        AutoUnallocatedAccountBox.Text = settings.UnallocatedReceiptAccountCode ?? string.Empty;
        AutoPurchaseJournalBox.Text = settings.PurchaseJournalCode ?? string.Empty;
        AutoSupplierAccountBox.Text = settings.SupplierAccountCode ?? string.Empty;
        AutoExpenseAccountBox.Text = settings.PurchaseExpenseAccountCode ?? string.Empty;
        AutoPurchaseVatAccountBox.Text = settings.PurchaseVatAccountCode ?? string.Empty;
        AutoStampDutyAccountBox.Text = settings.StampDutyAccountCode ?? string.Empty;
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/>.</summary>
    private async Task LoadAutomaticAsync()
    {
        if (context is null)
        {
            return;
        }

        var token = generation;
        var unit = NullIfBlank(AutoUnitBox.Text);
        var to = AutoToPicker.SelectedDate is DateTime end ? DateOnly.FromDateTime(end) : DateOnly.FromDateTime(DateTime.Today);
        var from = AutoFromPicker.SelectedDate is DateTime start ? DateOnly.FromDateTime(start) : to.AddMonths(-1);

        var settings = await context.ApiClient.GetAutomaticPostingSettingsAsync(context.ApiBaseUrl);
        var pending = await context.ApiClient.GetPendingPostingsAsync(context.ApiBaseUrl, unit);
        var postings = await context.ApiClient.GetAutomaticPostingsAsync(context.ApiBaseUrl, from, to, unit);

        if (token != generation)
        {
            return;
        }

        AutoSettingsGrid.ItemsSource = settings;
        PendingGrid.ItemsSource = pending
            .Select(row => new PendingPostingView(
                row.SourceType, row.SourceNumber, row.HotelUnitCode, row.SourceDate, row.Amount, row.JournalCode,
                row.Blocking.Count == 0 ? "prête : portée au prochain passage" : string.Join(" ; ", row.Blocking)))
            .ToList();
        PostingsGrid.ItemsSource = postings;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Une piece en attente, la raison en une colonne.</summary>
public sealed record PendingPostingView(
    RaqmiSystem.Domain.Accounting.AutomaticPostingSource SourceType,
    string SourceNumber,
    string HotelUnitCode,
    DateOnly SourceDate,
    decimal Amount,
    string? JournalCode,
    string BlockingText);
