using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using RaqmiSystem.Application.Pos;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Pos;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Points de vente (module 11.6). Quatre onglets : le plan de salle, le ticket et sa
/// preparation, la caisse, et la configuration.
///
/// PERIMETRE DIT A L'ECRAN. Ce module encaisse, transfere sur une note de chambre et sort la
/// marchandise du stock. Il NE PRODUIT PAS d'ecriture comptable et n'alimente PAS la saisie du
/// CA journalier : l'interface comptable du produit n'existe pas encore, et le pretendre ici
/// ferait croire a un exploitant que sa recette de bar arrive en comptabilite toute seule.
///
/// Les regles rappelees a l'ecran - session de caisse obligatoire, service a terminer avant
/// d'encaisser, transfert chambre pour le ticket entier - sont le MIROIR des regles du serveur,
/// jamais leur remplacement : le refus fait autorite cote serveur.
/// </summary>
public partial class PosView : UserControl
{
    private sealed record PaymentKindOption(PosPaymentKind Value, string Label);

    private sealed record StationOption(PosStation Value, string Label);

    private static readonly PaymentKindOption[] PaymentKinds =
    [
        new(PosPaymentKind.Cash, "Espèces"),
        new(PosPaymentKind.Card, "Carte"),
        new(PosPaymentKind.RoomTransfer, "Transfert sur note de chambre")
    ];

    private static readonly StationOption[] Stations =
    [
        new(PosStation.Kitchen, "Cuisine"),
        new(PosStation.Bar, "Bar")
    ];

    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    private PosCashSessionResponse? openSession;

    public PosView()
    {
        InitializeComponent();
        PaymentKindBox.ItemsSource = PaymentKinds;
        PaymentKindBox.SelectedIndex = 0;
        StationBox.ItemsSource = Stations;
        StationBox.SelectedIndex = 0;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        openSession = null;
        OutletsBox.ItemsSource = null;
        TablesBox.ItemsSource = null;
        ProductsBox.ItemsSource = null;
        OrdersBox.ItemsSource = null;
        LinesGrid.ItemsSource = null;
        SessionsGrid.ItemsSource = null;
        SessionBanner.Text = string.Empty;
        SessionStateText.Text = string.Empty;
        SettlementHint.Text = string.Empty;
        UnitBox.Clear();
        OutletNameBox.Clear();
        WarehouseBox.Clear();
        ProductNameBox.Clear();
        PriceBox.Clear();
        ArticleCodeBox.Clear();
        NotesBox.Clear();
        PaymentAmountBox.Clear();
        ReservationBox.Clear();
        BankAccountBox.Clear();
        CountedCashBox.Clear();
        ClosingNotesBox.Clear();
    }

    public Task LoadAsync() => Run(async () =>
    {
        var selected = SelectedOutlet?.Id;
        var token = generation;
        var outlets = await context!.ApiClient.GetPosOutletsAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        OutletsBox.ItemsSource = outlets;
        OutletsBox.SelectedItem = outlets.FirstOrDefault(outlet => outlet.Id == selected) ?? outlets.FirstOrDefault();

        await LoadOutletAsync();
    });

    private PosOutletResponse? SelectedOutlet => OutletsBox.SelectedItem as PosOutletResponse;

    private PosOrderResponse? SelectedOrder => OrdersBox.SelectedItem as PosOrderResponse;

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
    /// Confort d'interface uniquement : le serveur refuse de toute facon. Les cinq cles sont
    /// distinctes parce que les gestes le sont - prendre une commande, avancer un bon, encaisser,
    /// tenir le tiroir, configurer la carte.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.PosManage) == true;
        var prepare = context?.HasPermission(PermissionCatalog.PosPrepare) == true;
        var settle = context?.HasPermission(PermissionCatalog.PosSettle) == true;
        var cash = context?.HasPermission(PermissionCatalog.PosCashSession) == true;

        OpenTableButton.IsEnabled = OpenCounterButton.IsEnabled = manage;
        AddButton.IsEnabled = SendButton.IsEnabled = ServeButton.IsEnabled = CancelOrderButton.IsEnabled = manage;
        PrepareButton.IsEnabled = ReadyButton.IsEnabled = prepare;
        SettleButton.IsEnabled = settle;
        OpenSessionButton.IsEnabled = CloseSessionButton.IsEnabled = cash;
        ConfigurationPanel.IsEnabled = context?.HasPermission(PermissionCatalog.PosConfigure) == true;
    }

    private async Task LoadOutletAsync(Guid? selectOrder = null)
    {
        if (SelectedOutlet is not { } outlet)
        {
            return;
        }

        var token = generation;
        var tables = await context!.ApiClient.GetPosTablesAsync(context.ApiBaseUrl, outlet.Id);
        var products = await context.ApiClient.GetPosProductsAsync(context.ApiBaseUrl, outlet.Id);
        var orders = await context.ApiClient.GetPosOrdersAsync(context.ApiBaseUrl, outlet.Id);
        var session = await context.ApiClient.GetPosOpenSessionAsync(context.ApiBaseUrl, outlet.Id);
        var history = await context.ApiClient.GetPosSessionHistoryAsync(context.ApiBaseUrl, outlet.Id);

        if (token != generation || SelectedOutlet?.Id != outlet.Id)
        {
            return;
        }

        TablesBox.ItemsSource = tables;
        ProductsBox.ItemsSource = products;
        ProductsBox.SelectedIndex = products.Count > 0 ? 0 : -1;

        var keep = selectOrder ?? SelectedOrder?.Id;
        OrdersBox.ItemsSource = orders;
        OrdersBox.SelectedItem = orders.FirstOrDefault(order => order.Id == keep) ?? orders.FirstOrDefault();

        openSession = session;
        SessionsGrid.ItemsSource = history;
        UpdateSessionTexts();
    }

    private void UpdateSessionTexts()
    {
        if (openSession is { } session)
        {
            SessionBanner.Text = $"Caisse ouverte — attendu {session.ExpectedCash:N2}";
            SessionStateText.Text =
                $"Caisse ouverte le {session.OpenedAt.LocalDateTime:dd/MM/yyyy HH:mm} par {session.OpenedBy}. "
                + $"Journée {session.BusinessDate:dd/MM/yyyy} — fond {session.OpeningFloat:N2}, "
                + $"espèces {session.CashCollected:N2}, carte {session.CardCollected:N2}, attendu {session.ExpectedCash:N2}.";
        }
        else
        {
            SessionBanner.Text = "Caisse fermée";
            SessionStateText.Text = "Aucune session de caisse ouverte : les encaissements en espèces et par carte sont refusés.";
        }
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void OutletChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!busy)
        {
            await Run(() => LoadOutletAsync());
        }
    }

    private void OrderChanged(object sender, SelectionChangedEventArgs e)
    {
        LinesGrid.ItemsSource = SelectedOrder?.Lines;
        UpdateSettlementHint();
    }

    private void PaymentKindChanged(object sender, SelectionChangedEventArgs e) => UpdateSettlementHint();

    private void UpdateSettlementHint()
    {
        var order = SelectedOrder;
        var kind = (PaymentKindBox.SelectedItem as PaymentKindOption)?.Value ?? PosPaymentKind.Cash;
        var roomTransfer = kind == PosPaymentKind.RoomTransfer;

        ReservationBox.Visibility = ReservationLabel.Visibility = roomTransfer ? Visibility.Visible : Visibility.Collapsed;

        // Le compte encaisseur n'a de sens que pour la carte : la tresorerie l'exige pour elle et
        // le refuse pour les especes, qui entrent dans un tiroir et non sur un compte.
        var card = kind == PosPaymentKind.Card;
        BankAccountBox.Visibility = BankAccountLabel.Visibility = card ? Visibility.Visible : Visibility.Collapsed;

        if (order is null)
        {
            SettlementHint.Text = string.Empty;
            return;
        }

        if (order.Status == PosOrderStatus.Open)
        {
            SettlementHint.Text = "Terminez le service avant d'encaisser : l'addition n'est pas arrêtée.";
            return;
        }

        SettlementHint.Text = roomTransfer
            ? "Le transfert porte le ticket entier et doit être le seul règlement. Rien n'entre en caisse : la consommation est encaissée au départ du client."
            : $"Reste à encaisser : {order.Balance:N2}. Un règlement partiel est accepté : le ticket se solde quand le reste tombe à zéro.";
    }

    private async void OpenTableClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet || TablesBox.SelectedItem is not PosTableResponse table)
        {
            context!.SetStatus("Sélectionnez une table du plan de salle.", true);
            return;
        }

        if (table.OpenOrderId is { } existing)
        {
            await LoadOutletAsync(existing);
            return;
        }

        var order = await context!.ApiClient.OpenPosOrderAsync(context.ApiBaseUrl, outlet.Id, new OpenPosOrderRequest(table.Number));
        await LoadOutletAsync(order.Id);
    });

    private async void OpenCounterClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet)
        {
            return;
        }

        var order = await context!.ApiClient.OpenPosOrderAsync(context.ApiBaseUrl, outlet.Id, new OpenPosOrderRequest(0));
        await LoadOutletAsync(order.Id);
    });

    private async void AddClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOrder is not { } order || ProductsBox.SelectedItem is not PosProductResponse product)
        {
            return;
        }

        if (!int.TryParse(QuantityBox.Text, out var quantity))
        {
            context!.SetStatus("Saisissez une quantité entière.", true);
            return;
        }

        await context!.ApiClient.AddPosLineAsync(
            context.ApiBaseUrl,
            order.Id,
            new AddPosLineRequest(product.Id, quantity, NotesBox.Text, order.Version));

        NotesBox.Clear();
        await LoadOutletAsync(order.Id);
    });

    private async void SendClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOrder is not { } order)
        {
            return;
        }

        await context!.ApiClient.SendPosLinesAsync(context.ApiBaseUrl, order.Id, new ServePosOrderRequest(order.Version));
        await LoadOutletAsync(order.Id);
    });

    private async void PrepareClick(object sender, RoutedEventArgs e) => await AdvanceLineAsync(PosLineStatus.InPreparation);

    private async void ReadyClick(object sender, RoutedEventArgs e) => await AdvanceLineAsync(PosLineStatus.Ready);

    private Task AdvanceLineAsync(PosLineStatus status) => Run(async () =>
    {
        if (SelectedOrder is not { } order)
        {
            return;
        }

        if (LinesGrid.SelectedItem is not PosLineResponse line)
        {
            context!.SetStatus("Sélectionnez une ligne.", true);
            return;
        }

        await context!.ApiClient.AdvancePosLineAsync(
            context.ApiBaseUrl,
            order.Id,
            line.Id,
            new PosLineTransitionRequest(order.Version, status));

        await LoadOutletAsync(order.Id);
    });

    private async void ServeClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOrder is not { } order)
        {
            return;
        }

        await context!.ApiClient.ServePosOrderAsync(context.ApiBaseUrl, order.Id, new ServePosOrderRequest(order.Version));
        await LoadOutletAsync(order.Id);
    });

    private async void CancelOrderClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOrder is not { } order)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(NotesBox.Text))
        {
            context!.SetStatus("Saisissez le motif de l'annulation dans le champ Note.", true);
            return;
        }

        await context!.ApiClient.CancelPosOrderAsync(
            context.ApiBaseUrl,
            order.Id,
            new CancelPosOrderRequest(order.Version, NotesBox.Text));

        NotesBox.Clear();
        await LoadOutletAsync();
    });

    private async void SettleClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOrder is not { } order || PaymentKindBox.SelectedItem is not PaymentKindOption kind)
        {
            return;
        }

        var amountText = string.IsNullOrWhiteSpace(PaymentAmountBox.Text)
            ? order.Balance.ToString(CultureInfo.CurrentCulture)
            : PaymentAmountBox.Text;

        if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount))
        {
            context!.SetStatus("Montant invalide.", true);
            return;
        }

        Guid? reservationId = null;

        if (kind.Value == PosPaymentKind.RoomTransfer)
        {
            if (!Guid.TryParse(ReservationBox.Text, out var parsed))
            {
                context!.SetStatus("Saisissez l'identifiant du dossier de réservation.", true);
                return;
            }

            reservationId = parsed;
        }

        var bankAccount = kind.Value == PosPaymentKind.Card && !string.IsNullOrWhiteSpace(BankAccountBox.Text)
            ? BankAccountBox.Text.Trim()
            : null;

        await context!.ApiClient.SettlePosOrderAsync(
            context.ApiBaseUrl,
            order.Id,
            new SettlePosOrderRequest(order.Version, kind.Value, amount, reservationId, BankAccountCode: bankAccount));

        PaymentAmountBox.Clear();
        ReservationBox.Clear();
        await LoadOutletAsync(order.Id);
    });

    private async void OpenSessionClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet)
        {
            return;
        }

        if (!decimal.TryParse(OpeningFloatBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var openingFloat))
        {
            context!.SetStatus("Fond de caisse invalide.", true);
            return;
        }

        await context!.ApiClient.OpenPosCashSessionAsync(context.ApiBaseUrl, outlet.Id, new OpenPosCashSessionRequest(openingFloat));
        await LoadOutletAsync();
    });

    private async void CloseSessionClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet)
        {
            return;
        }

        if (!decimal.TryParse(CountedCashBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var counted))
        {
            context!.SetStatus("Saisissez les espèces comptées dans le tiroir.", true);
            return;
        }

        var closed = await context!.ApiClient.ClosePosCashSessionAsync(
            context.ApiBaseUrl,
            outlet.Id,
            new ClosePosCashSessionRequest(counted, ClosingNotesBox.Text));

        CountedCashBox.Clear();
        ClosingNotesBox.Clear();

        context.SetStatus(
            $"Caisse clôturée. Attendu {closed.ExpectedCash:N2}, compté {closed.CountedCash:N2}, écart {closed.Variance:N2}.",
            closed.Variance != 0m);

        await LoadOutletAsync();
    });

    private async void CreateOutletClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!int.TryParse(TableCountBox.Text, out var tableCount))
        {
            context!.SetStatus("Nombre de tables invalide.", true);
            return;
        }

        var created = await context!.ApiClient.CreatePosOutletAsync(
            context.ApiBaseUrl,
            new CreatePosOutletRequest(UnitBox.Text, OutletNameBox.Text, tableCount, WarehouseBox.Text));

        var token = generation;
        var outlets = await context.ApiClient.GetPosOutletsAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        OutletsBox.ItemsSource = outlets;
        OutletsBox.SelectedItem = outlets.FirstOrDefault(outlet => outlet.Id == created.Id);
        await LoadOutletAsync();
    });

    private async void SaveTableClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet)
        {
            context!.SetStatus("Sélectionnez un point de vente.", true);
            return;
        }

        if (!int.TryParse(TableNumberBox.Text, out var number)
            || !int.TryParse(TableSeatsBox.Text, out var seats)
            || !int.TryParse(TableRowBox.Text, out var row)
            || !int.TryParse(TableColumnBox.Text, out var column))
        {
            context!.SetStatus("Numéro, couverts, rangée et colonne doivent être des entiers.", true);
            return;
        }

        await context!.ApiClient.SavePosTableAsync(
            context.ApiBaseUrl,
            outlet.Id,
            new UpsertPosTableRequest(number, TableLabelBox.Text, seats, row, column));

        await LoadOutletAsync();
    });

    private async void CreateProductClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedOutlet is not { } outlet)
        {
            context!.SetStatus("Sélectionnez un point de vente.", true);
            return;
        }

        if (!decimal.TryParse(PriceBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var price))
        {
            context!.SetStatus("Prix invalide.", true);
            return;
        }

        var vatRate = decimal.Parse(
            ((ComboBoxItem)VatBox.SelectedItem).Content.ToString()!,
            CultureInfo.InvariantCulture);

        var station = (StationBox.SelectedItem as StationOption)?.Value ?? PosStation.Kitchen;

        await context!.ApiClient.CreatePosProductAsync(
            context.ApiBaseUrl,
            outlet.Id,
            new CreatePosProductRequest(ProductNameBox.Text, price, station, vatRate, ArticleCodeBox.Text));

        ProductNameBox.Clear();
        PriceBox.Clear();
        ArticleCodeBox.Clear();
        await LoadOutletAsync();
    });
}

/// <summary>
/// Libelles francais des enumerations du module.
///
/// POURQUOI ILS EXISTENT. L'API serialise les enumerations par leur NOM - « Kitchen », « Draft »,
/// « Settled » - et une grille qui affiche la valeur brute donne un ecran mi-francais mi-anglais
/// a un serveur en salle. La traduction vit ici, cote affichage, et JAMAIS dans le domaine : la
/// valeur envoyee au serveur reste celle du domaine, comme pour les autres modules
/// (voir InventoryLabels).
/// </summary>
internal static class PosLabels
{
    public static string Station(PosStation station) => station switch
    {
        PosStation.Kitchen => "Cuisine",
        PosStation.Bar => "Bar",
        _ => station.ToString()
    };

    public static string LineStatus(PosLineStatus status) => status switch
    {
        PosLineStatus.Draft => "Brouillon",
        PosLineStatus.Sent => "Envoyée",
        PosLineStatus.InPreparation => "En préparation",
        PosLineStatus.Ready => "Prête",
        _ => status.ToString()
    };

    public static string OrderStatus(PosOrderStatus status) => status switch
    {
        PosOrderStatus.Open => "Ouvert",
        PosOrderStatus.Served => "Servi",
        PosOrderStatus.Settled => "Réglé",
        PosOrderStatus.Cancelled => "Annulé",
        _ => status.ToString()
    };

    public static string SessionStatus(PosCashSessionStatus status) => status switch
    {
        PosCashSessionStatus.Open => "Ouverte",
        PosCashSessionStatus.Closed => "Clôturée",
        _ => status.ToString()
    };
}

public sealed class PosStationLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PosStation station ? PosLabels.Station(station) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PosLineStatusLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PosLineStatus status ? PosLabels.LineStatus(status) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PosOrderStatusLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PosOrderStatus status ? PosLabels.OrderStatus(status) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PosCashSessionStatusLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PosCashSessionStatus status ? PosLabels.SessionStatus(status) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
