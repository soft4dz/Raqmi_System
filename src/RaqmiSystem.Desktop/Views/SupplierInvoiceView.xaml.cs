using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Factures fournisseurs et rapprochement a trois voies (module 12.2).
///
/// LE RAPPROCHEMENT EST REDEMANDE AU SERVEUR A CHAQUE SELECTION, jamais conserve : une reception
/// saisie entre-temps par le magasin peut l'avoir change, et un ecart affiche d'apres un calcul de
/// tout a l'heure ferait ecrire un motif pour un probleme qui n'existe plus.
///
/// LE MOTIF EST A COTE DU BOUTON QUI L'EXIGE, et l'intitule du champ change avec le geste :
/// « Motif de l'ecart » quand le rapprochement ne tombe pas juste, « Motif du rejet ou de
/// l'annulation » sinon. Un seul champ, parce qu'un operateur ne remplit jamais deux motifs a la
/// fois - mais un intitule qui ment ferait saisir la mauvaise chose.
///
/// « REPRENDRE LES LIGNES DE LA COMMANDE » PRE-REMPLIT AVEC LE RESTE A FACTURER, pas avec la
/// quantite commandee : c'est ce qu'on attend d'une seconde facture sur la meme commande. Les
/// valeurs restent modifiables - le papier fait foi, pas la commande.
/// </summary>
public partial class SupplierInvoiceView : UserControl
{
    private static readonly OrderLineOption NoOrderLine = new(null, "Hors commande");

    private static readonly OrderOption NoOrder = new(null, "Aucune — facture hors commande", null);

    private readonly ObservableCollection<SupplierInvoiceLineEditorRow> lines = [];

    private ModuleViewContext? context;

    private IReadOnlyList<PurchaseOrderResponse> orders = [];

    private ThreeWayMatch? match;

    private int generation;

    private bool busy;

    public SupplierInvoiceView()
    {
        InitializeComponent();
        LinesGrid.ItemsSource = lines;
        lines.CollectionChanged += (_, _) => RefreshLinesTotal();
        AddLine();
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        Attachments.Initialize(value);
        ApplyPermissions();
    }

    public void ResetState()
    {
        Attachments.ResetState();
        generation++;
        InvoicesGrid.ItemsSource = null;
        SupplierBox.ItemsSource = null;
        OrderBox.ItemsSource = null;
        orders = [];
        match = null;
        ClearForm();
        RenderMatch();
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

    /// <summary>Confort d'interface : le serveur refuse de toute facon.</summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.SupplierInvoiceManage) == true;
        var approve = context?.HasPermission(PermissionCatalog.SupplierInvoiceApprove) == true;
        var selected = InvoicesGrid.SelectedItem as SupplierInvoiceResponse;
        var editable = selected?.Status == SupplierInvoiceStatus.Saisie;

        InvoiceFormPanel.IsEnabled = manage;

        // APPROUVER NE DEPEND PAS DE « SAISIR » : c'est precisement la separation que le module
        // installe, et l'ecran doit la rendre visible plutot que de griser les deux ensemble.
        ApproveButton.IsEnabled = approve && editable;
        RejectButton.IsEnabled = CancelButton.IsEnabled = manage && editable;
        ReasonBox.IsEnabled = (manage || approve) && editable;

        DiscussButton.IsEnabled = selected is not null
            && context?.HasPermission(PermissionCatalog.MessagingUse) == true;
    }

    /// <summary>
    /// « Discuter de ce dossier » : la messagerie ouvre la conversation rattachée à la facture,
    /// ou en prépare une. Le serveur revérifie que la facture existe et qu'on la voit.
    /// </summary>
    private void DiscussClick(object sender, RoutedEventArgs e)
    {
        if (context is null || InvoicesGrid.SelectedItem is not SupplierInvoiceResponse invoice)
        {
            return;
        }

        MessagingLaunch.Request(new MessagingDossier(DocumentSubjectType.SupplierInvoice, invoice.Id, invoice.Reference));
        context.NavigateTo(MessagingLaunch.TabIndex);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// Changer de fournisseur change la liste des commandes rapprochables : garder celles de
    /// l'ancien laisserait rattacher une facture a la commande d'un autre - que le serveur
    /// refuserait, mais apres coup.
    /// </summary>
    private void SupplierChanged(object sender, SelectionChangedEventArgs e) => RefreshOrderOptions();

    private void OrderChanged(object sender, SelectionChangedEventArgs e)
    {
        var options = BuildOrderLineOptions();

        foreach (var line in lines)
        {
            line.SetOrderLineOptions(options);
        }

        FillFromOrderButton.IsEnabled = SelectedOrder is not null;
    }

    private void AddLineClick(object sender, RoutedEventArgs e) => AddLine();

    private void RemoveLineClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SupplierInvoiceLineEditorRow row)
        {
            lines.Remove(row);
        }

        if (lines.Count == 0)
        {
            AddLine();
        }
    }

    /// <summary>
    /// Recopie les lignes de la commande avec ce qu'il RESTE a facturer - recu moins deja facture,
    /// borne a zero - et le prix commande. Tout reste modifiable : la facture papier fait foi.
    /// </summary>
    private void FillFromOrderClick(object sender, RoutedEventArgs e)
    {
        if (SelectedOrder is not { } order)
        {
            context?.SetStatus("Choisissez d'abord la commande à rapprocher.", true);
            return;
        }

        var options = BuildOrderLineOptions();
        lines.Clear();

        foreach (var line in order.Lines.OrderBy(current => current.LineNumber))
        {
            var row = new SupplierInvoiceLineEditorRow();
            row.SetOrderLineOptions(options);
            row.SelectedOrderLine = options.FirstOrDefault(option => option.Id == line.Id) ?? NoOrderLine;
            row.Designation = line.Designation;
            row.QuantityText = line.QuantityReceived.ToString("0.###", CultureInfo.CurrentCulture);
            row.UnitPriceText = line.UnitPrice.ToString("0.00", CultureInfo.CurrentCulture);
            row.PropertyChanged += LineChanged;
            lines.Add(row);
        }

        if (lines.Count == 0)
        {
            AddLine();
        }

        RefreshLinesTotal();
    }

    private void ClearFormClick(object sender, RoutedEventArgs e) => ClearForm();

    private async void RecordClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(UnitBox.Text))
        {
            context!.SetStatus("L'unité est requise : c'est l'hôtel qui paie la facture.", true);
            return;
        }

        if (SupplierBox.SelectedItem is not SupplierResponse supplier)
        {
            context!.SetStatus("Sélectionnez le fournisseur.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(NumberBox.Text))
        {
            context!.SetStatus("Le numéro du fournisseur est requis : c'est lui qui empêche le doublon.", true);
            return;
        }

        if (InvoiceDatePicker.SelectedDate is not DateTime invoiceDate
            || DueDatePicker.SelectedDate is not DateTime dueDate)
        {
            context!.SetStatus("La date de facture et l'échéance sont requises.", true);
            return;
        }

        if (!TryReadAmount(TotalBox.Text, out var total))
        {
            context!.SetStatus("Le total HT déclaré doit être un montant.", true);
            return;
        }

        if (!TryReadAmount(VatBox.Text, out var vat))
        {
            context!.SetStatus("La TVA déclarée doit être un montant.", true);
            return;
        }

        if (!TryBuildLines(out var requested))
        {
            return;
        }

        await context!.ApiClient.RecordSupplierInvoiceAsync(
            context.ApiBaseUrl,
            new RecordSupplierInvoiceRequest(
                UnitBox.Text.Trim(),
                supplier.Code,
                NumberBox.Text.Trim(),
                DateOnly.FromDateTime(invoiceDate),
                DateOnly.FromDateTime(dueDate),
                total,
                vat,
                requested,
                SelectedOrder?.Id));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void ApproveClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var invoice))
        {
            return;
        }

        // LA GARDE EST COTE SERVEUR, qui refait le rapprochement. Ce controle-ci n'evite qu'un
        // aller-retour : il ne remplace pas celui du service, et ne doit pas pretendre le faire.
        if (match?.HasVariance == true && string.IsNullOrWhiteSpace(ReasonBox.Text))
        {
            context!.SetStatus(
                "Le rapprochement montre un écart : écrivez pourquoi vous approuvez quand même.", true);
            return;
        }

        await context!.ApiClient.ApproveSupplierInvoiceAsync(
            context.ApiBaseUrl, invoice.Id, new ApproveSupplierInvoiceRequest(NullIfBlank(ReasonBox.Text)));

        ReasonBox.Clear();
        await LoadInnerAsync();
    });

    private async void RejectClick(object sender, RoutedEventArgs e) => await CloseAsync(cancel: false);

    private async void CancelClick(object sender, RoutedEventArgs e) => await CloseAsync(cancel: true);

    private Task CloseAsync(bool cancel) => Run(async () =>
    {
        if (!TrySelected(out var invoice))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire : c'est ce qu'on relira dans six mois.", true);
            return;
        }

        var request = new CloseSupplierInvoiceRequest(ReasonBox.Text.Trim());

        if (cancel)
        {
            await context!.ApiClient.CancelSupplierInvoiceAsync(context.ApiBaseUrl, invoice.Id, request);
        }
        else
        {
            await context!.ApiClient.RejectSupplierInvoiceAsync(context.ApiBaseUrl, invoice.Id, request);
        }

        ReasonBox.Clear();
        await LoadInnerAsync();
    });

    private void InvoiceSelected(object sender, SelectionChangedEventArgs e)
    {
        // Appels non attendus a dessein : le gestionnaire de selection est synchrone, et les deux
        // panneaux gerent eux-memes leurs erreurs via context.RunAsync.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.SupplierInvoice,
            (InvoicesGrid.SelectedItem as SupplierInvoiceResponse)?.Id);

        _ = LoadMatchAsync();

        ApplyPermissions();
    }

    /// <summary>
    /// Recharge le rapprochement de la ligne selectionnee. Le jeton de generation evite qu'une
    /// reponse en retard ecrase le rapprochement d'une AUTRE facture selectionnee entre-temps.
    /// </summary>
    private Task LoadMatchAsync() => Run(async () =>
    {
        var token = generation;

        if (InvoicesGrid.SelectedItem is not SupplierInvoiceResponse invoice)
        {
            match = null;
            RenderMatch();
            return;
        }

        var loaded = await context!.ApiClient.GetSupplierInvoiceMatchAsync(context.ApiBaseUrl, invoice.Id);

        if (token != generation
            || (InvoicesGrid.SelectedItem as SupplierInvoiceResponse)?.Id != invoice.Id)
        {
            return;
        }

        match = loaded;
        RenderMatch();
    });

    private void RenderMatch()
    {
        var invoice = InvoicesGrid.SelectedItem as SupplierInvoiceResponse;

        MatchHeaderText.Text = invoice is null
            ? "RAPPROCHEMENT À TROIS VOIES"
            : $"RAPPROCHEMENT — {invoice.Reference} / {invoice.SupplierNumber}";

        MatchGrid.ItemsSource = match?.Lines;
        FindingsList.ItemsSource = match?.Findings;

        FindingsPanel.Visibility = match is { Findings.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

        // L'INTITULE DU MOTIF SUIT LE GESTE ATTENDU : un champ nomme « motif de l'ecart » devant
        // une facture conforme ferait chercher un ecart qui n'existe pas.
        ReasonLabelText.Text = match?.HasVariance == true
            ? "Motif de l'écart — obligatoire pour approuver *"
            : "Motif du rejet ou de l'annulation";

        if (match is null)
        {
            MatchSummaryText.Text = invoice is null
                ? "Sélectionnez une facture pour voir les trois voies côte à côte."
                : string.Empty;

            return;
        }

        var order = string.IsNullOrWhiteSpace(match.PurchaseOrderNumber)
            ? "hors commande"
            : "commande " + match.PurchaseOrderNumber;

        MatchSummaryText.Text = match.Findings.Count == 0
            ? $"Les trois voies concordent ({order}). Somme des lignes {Money(match.LinesTotalExclVat)} "
              + $"pour un total déclaré de {Money(match.DeclaredTotalExclVat)}."
            : $"{order.ToUpperInvariant()[..1]}{order[1..]} — somme des lignes {Money(match.LinesTotalExclVat)}, "
              + $"total déclaré {Money(match.DeclaredTotalExclVat)}, écart de prix cumulé "
              + $"{Money(match.TotalAmountVariance)}.";
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;

        var invoices = await context!.ApiClient.GetSupplierInvoicesAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true);
        var suppliers = await context.ApiClient.GetSuppliersAsync(context.ApiBaseUrl, null, false);

        // Les commandes rapprochables : ni brouillon (elle n'engage rien), ni annulee.
        var allOrders = await context.ApiClient.GetPurchaseOrdersAsync(
            context.ApiBaseUrl, null, null, null, null, null);

        if (token != generation)
        {
            return;
        }

        orders = allOrders
            .Where(order => order.Status is PurchaseOrderStatus.Approved
                or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received)
            .ToList();

        var selectedId = (InvoicesGrid.SelectedItem as SupplierInvoiceResponse)?.Id;
        InvoicesGrid.ItemsSource = invoices;
        InvoicesGrid.SelectedItem = selectedId is null
            ? null
            : invoices.FirstOrDefault(invoice => invoice.Id == selectedId);

        var supplierCode = (SupplierBox.SelectedItem as SupplierResponse)?.Code;
        SupplierBox.ItemsSource = suppliers.ToList();
        SupplierBox.SelectedItem = suppliers.FirstOrDefault(supplier =>
            string.Equals(supplier.Code, supplierCode, StringComparison.Ordinal));

        RefreshOrderOptions();

        var live = invoices.Where(invoice => invoice.Status == SupplierInvoiceStatus.Saisie).ToList();
        var variances = live.Count(invoice => invoice.HasVariance);
        var approved = invoices.Where(invoice => invoice.Status == SupplierInvoiceStatus.Approuvee).ToList();
        var overdue = approved.Count(invoice => invoice.IsOverdue);

        MetricPendingText.Text = live.Count.ToString(CultureInfo.CurrentCulture);
        MetricVarianceText.Text = variances.ToString(CultureInfo.CurrentCulture);
        MetricOverdueText.Text = overdue.ToString(CultureInfo.CurrentCulture);
        MetricPayableText.Text = Money(approved.Sum(invoice => invoice.DeclaredTotalInclVat));

        MetricVarianceText.SetResourceReference(
            StyleProperty, variances > 0 ? "MetricValueAlertText" : "MetricValueText");
        MetricOverdueText.SetResourceReference(
            StyleProperty, overdue > 0 ? "MetricValueAlertText" : "MetricValueText");

        await LoadMatchInnerAsync();
    }

    /// <summary>Rafraichit le rapprochement sans repasser par <see cref="Run"/>.</summary>
    private async Task LoadMatchInnerAsync()
    {
        var token = generation;

        if (InvoicesGrid.SelectedItem is not SupplierInvoiceResponse invoice)
        {
            match = null;
            RenderMatch();
            return;
        }

        var loaded = await context!.ApiClient.GetSupplierInvoiceMatchAsync(context.ApiBaseUrl, invoice.Id);

        if (token != generation)
        {
            return;
        }

        match = loaded;
        RenderMatch();
    }

    private PurchaseOrderResponse? SelectedOrder => (OrderBox.SelectedItem as OrderOption)?.Order;

    private void RefreshOrderOptions()
    {
        var supplierCode = (SupplierBox.SelectedItem as SupplierResponse)?.Code;
        var previous = (OrderBox.SelectedItem as OrderOption)?.Id;

        var options = new List<OrderOption> { NoOrder };

        if (supplierCode is not null)
        {
            options.AddRange(orders
                .Where(order => string.Equals(order.SupplierCode, supplierCode, StringComparison.Ordinal))
                .OrderByDescending(order => order.OrderDate)
                .Select(order => new OrderOption(
                    order.Id,
                    $"{order.Number ?? "sans numéro"} — {order.OrderDate:dd/MM/yyyy} — "
                    + $"{order.TotalQuantityReceived:0.###}/{order.TotalQuantityOrdered:0.###} reçus",
                    order)));
        }

        OrderBox.ItemsSource = options;
        OrderBox.SelectedItem = options.FirstOrDefault(option => option.Id == previous) ?? NoOrder;
    }

    private IReadOnlyList<OrderLineOption> BuildOrderLineOptions()
    {
        var options = new List<OrderLineOption> { NoOrderLine };

        if (SelectedOrder is { } order)
        {
            options.AddRange(order.Lines
                .OrderBy(line => line.LineNumber)
                .Select(line => new OrderLineOption(
                    line.Id,
                    $"{line.ItemCode} — {line.QuantityReceived:0.###}/{line.Quantity:0.###} reçus")));
        }

        return options;
    }

    private void AddLine()
    {
        var row = new SupplierInvoiceLineEditorRow();
        row.SetOrderLineOptions(BuildOrderLineOptions());
        row.PropertyChanged += LineChanged;
        lines.Add(row);
    }

    private void LineChanged(object? sender, PropertyChangedEventArgs e) => RefreshLinesTotal();

    /// <summary>
    /// La somme des lignes en face du total declare. L'ECART SE VOIT AVANT L'ENREGISTREMENT :
    /// c'est le moment ou la ligne oubliee se retrouve, le papier encore en main.
    /// </summary>
    private void RefreshLinesTotal()
    {
        var total = lines.Sum(line => line.LineTotalExclVat);
        var text = $"Somme des lignes : {Money(total)} HT";

        if (TryReadAmount(TotalBox.Text, out var declared) && declared > 0m)
        {
            var gap = decimal.Round(declared - total, 2);

            text += Math.Abs(gap) <= 0.01m
                ? " — conforme au total déclaré."
                : $" — {Money(Math.Abs(gap))} d'écart avec le total déclaré ({Money(declared)}).";
        }

        LinesTotalText.Text = text;
    }

    private bool TryBuildLines(out IReadOnlyList<SupplierInvoiceLineRequest> requested)
    {
        var built = new List<SupplierInvoiceLineRequest>();
        requested = built;

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Designation)
                && string.IsNullOrWhiteSpace(line.QuantityText)
                && string.IsNullOrWhiteSpace(line.UnitPriceText))
            {
                // Ligne vide laissee par un ajout de trop : on l'ignore plutot que de refuser.
                continue;
            }

            if (string.IsNullOrWhiteSpace(line.Designation))
            {
                context!.SetStatus("Chaque ligne porte une désignation : celle du papier.", true);
                return false;
            }

            if (!line.TryGetQuantity(out var quantity) || quantity <= 0m)
            {
                context!.SetStatus($"La quantité de « {line.Designation} » doit être strictement positive.", true);
                return false;
            }

            if (!line.TryGetUnitPrice(out var unitPrice) || unitPrice < 0m)
            {
                context!.SetStatus($"Le prix unitaire de « {line.Designation} » doit être un montant positif.", true);
                return false;
            }

            if (!line.TryGetVatRate(out var vatRate) || vatRate is < 0m or > 100m)
            {
                context!.SetStatus($"Le taux de TVA de « {line.Designation} » se donne entre 0 et 100.", true);
                return false;
            }

            built.Add(new SupplierInvoiceLineRequest(
                line.SelectedOrderLine?.Id, line.Designation.Trim(), quantity, unitPrice, vatRate));
        }

        if (built.Count == 0)
        {
            context!.SetStatus("Une facture sans ligne ne se rapproche de rien : saisissez au moins une ligne.", true);
            return false;
        }

        return true;
    }

    private bool TrySelected(out SupplierInvoiceResponse invoice)
    {
        if (InvoicesGrid.SelectedItem is SupplierInvoiceResponse selected)
        {
            invoice = selected;
            return true;
        }

        context!.SetStatus("Sélectionnez une facture.", true);
        invoice = null!;

        return false;
    }

    private void ClearForm()
    {
        NumberBox.Clear();
        TotalBox.Clear();
        VatBox.Clear();
        InvoiceDatePicker.SelectedDate = null;
        DueDatePicker.SelectedDate = null;
        OrderBox.SelectedItem = NoOrder;

        lines.Clear();
        AddLine();
        RefreshLinesTotal();
    }

    /// <summary>Vide = zero : une facture sans TVA se saisit sans avoir a taper « 0 ».</summary>
    private static bool TryReadAmount(string? text, out decimal value)
    {
        value = 0m;

        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim();

        return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
            || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Choix de commande. Identifiant nul : la facture n'est rattachee a aucune commande.</summary>
public sealed record OrderOption(Guid? Id, string Label, PurchaseOrderResponse? Order);

/// <summary>Choix de ligne de commande. Identifiant nul : ligne hors commande - port, prestation.</summary>
public sealed record OrderLineOption(Guid? Id, string Label);

/// <summary>
/// Ligne en cours de saisie. Les montants sont conserves SOUS FORME DE TEXTE pour accepter la
/// virgule comme le point pendant la frappe ; la conversion et les controles ont lieu a
/// l'enregistrement, comme dans l'editeur de lignes de facture client.
/// </summary>
public sealed class SupplierInvoiceLineEditorRow : INotifyPropertyChanged
{
    private string designation = string.Empty;

    private string quantityText = "1";

    private string unitPriceText = "0";

    private string vatRateText = "19";

    private OrderLineOption? selectedOrderLine;

    private IReadOnlyList<OrderLineOption> orderLineOptions = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<OrderLineOption> OrderLineOptions
    {
        get => orderLineOptions;
        private set => SetField(ref orderLineOptions, value);
    }

    public OrderLineOption? SelectedOrderLine
    {
        get => selectedOrderLine;
        set => SetField(ref selectedOrderLine, value);
    }

    public string Designation
    {
        get => designation;
        set => SetField(ref designation, value ?? string.Empty);
    }

    public string QuantityText
    {
        get => quantityText;
        set
        {
            if (SetField(ref quantityText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(LineTotalExclVatText));
            }
        }
    }

    public string UnitPriceText
    {
        get => unitPriceText;
        set
        {
            if (SetField(ref unitPriceText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(LineTotalExclVatText));
            }
        }
    }

    public string VatRateText
    {
        get => vatRateText;
        set => SetField(ref vatRateText, value ?? string.Empty);
    }

    /// <summary>
    /// Total HT de la ligne, arrondi comme le domaine. Une saisie hors d'echelle rend zero :
    /// l'apercu reste affichable, et le controle de saisie refuse la ligne a l'enregistrement.
    /// </summary>
    public decimal LineTotalExclVat
    {
        get
        {
            if (!TryGetQuantity(out var quantity) || !TryGetUnitPrice(out var unitPrice))
            {
                return 0m;
            }

            try
            {
                return Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
            }
            catch (OverflowException)
            {
                return 0m;
            }
        }
    }

    public string LineTotalExclVatText => LineTotalExclVat.ToString("N2", CultureInfo.CurrentCulture);

    /// <summary>
    /// Remplace les choix de ligne de commande quand la commande change. LE CHOIX COURANT EST
    /// CONSERVE S'IL EXISTE ENCORE : changer de commande ne doit pas effacer silencieusement un
    /// rattachement qui reste valable.
    /// </summary>
    public void SetOrderLineOptions(IReadOnlyList<OrderLineOption> options)
    {
        var previous = selectedOrderLine?.Id;
        OrderLineOptions = options;

        SelectedOrderLine = options.FirstOrDefault(option => option.Id == previous)
            ?? options.FirstOrDefault(option => option.Id is null);
    }

    public bool TryGetQuantity(out decimal value) => TryParseNumber(quantityText, out value);

    public bool TryGetUnitPrice(out decimal value) => TryParseNumber(unitPriceText, out value);

    public bool TryGetVatRate(out decimal value) => TryParseNumber(vatRateText, out value);

    // Meme tolerance de saisie qu'ailleurs : la virgule et le point sont acceptes, quelle que soit
    // la culture du poste.
    private static bool TryParseNumber(string text, out decimal value)
    {
        var trimmed = text.Trim();

        return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
            || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);

        return true;
    }

    private void OnPropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
