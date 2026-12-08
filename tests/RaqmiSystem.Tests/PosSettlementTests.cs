using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Mvc.Testing;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Catalog;
using RaqmiSystem.Application.Inventory;
using RaqmiSystem.Application.Lodging;
using RaqmiSystem.Application.Pos;
using RaqmiSystem.Application.Tariffs;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Inventory;
using RaqmiSystem.Domain.Pos;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

/// <summary>
/// LE DERNIER METRE DU POINT DE VENTE, joue en HTTP de bout en bout : la session de caisse, le
/// reglement partage, la cloture Z, la sortie de stock et le transfert sur une note de chambre.
///
/// Ce que ces tests fixent n'est pas le module POS pour lui-meme : c'est le fait qu'un ticket
/// encaisse produise REELLEMENT ses effets dans les trois autres modules - un encaissement
/// confirme en tresorerie, un mouvement de sortie en stock, une ligne sur le folio - et qu'aucun
/// de ces effets ne survive au refus d'un autre. Un POS qui encaisse sans laisser de trace
/// ailleurs est exactement le POS qu'il ne faut pas livrer.
/// </summary>
public sealed class PosSettlementTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Pos-Settlement-2026!";

    // ------------------------------------------------------------------ Caisse

    [Fact]
    public async Task Un_encaissement_hors_session_de_caisse_est_refuse_puis_accepte_apres_ouverture()
    {
        using var client = await ClientAsync();
        var outlet = await CreateOutletAsync(client, await UnitAsync(), "Bar", 4);
        var product = await CreateProductAsync(client, outlet.Id, "Café", 200m, 19m);
        var ticket = await ServedTicketAsync(client, outlet.Id, product.Id, 1, table: 1);

        // Sans session, l'argent n'a nulle part ou etre compte : le module refuse.
        var refused = await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 200m),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("session de caisse", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var session = await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session",
            new OpenPosCashSessionRequest(5_000m)));

        Assert.Equal(5_000m, session.ExpectedCash);

        // Une seconde session sur le meme point de vente est refusee par la base.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"/api/v1/pos/outlets/{outlet.Id}/cash-session", new OpenPosCashSessionRequest(1_000m))).StatusCode);

        var settled = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 200m),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(PosOrderStatus.Settled, settled.Status);
        Assert.Equal(0m, settled.Balance);
        Assert.NotNull(settled.Payments.Single().CashReceiptId);

        // L'encaissement existe VRAIMENT en tresorerie, et il est confirme : un encaissement
        // laisse en brouillon serait de l'argent que la synthese ne compterait pas.
        var receipts = await Read<CashReceiptResponse[]>(await client.GetAsync("/api/v1/treasury/receipts"));
        var receipt = receipts.Single(current => current.Id == settled.Payments.Single().CashReceiptId);

        Assert.Equal(200m, receipt.Amount);
        Assert.Equal(PaymentMethod.Cash, receipt.Method);
        Assert.Equal(ReceiptStatus.Confirmed, receipt.Status);
        Assert.Equal(settled.TicketNumber, receipt.Reference);
    }

    [Fact]
    public async Task Le_reglement_partage_solde_le_ticket_et_alimente_la_session()
    {
        using var client = await ClientAsync();
        var outlet = await CreateOutletAsync(client, await UnitAsync(), "Restaurant", 4);
        var product = await CreateProductAsync(client, outlet.Id, "Menu", 1_000m, 19m);
        var ticket = await ServedTicketAsync(client, outlet.Id, product.Id, 2, table: 1);

        await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session",
            new OpenPosCashSessionRequest(1_000m)));

        // La carte atterrit sur un compte bancaire : c'est une regle de TRESORERIE, et le point de
        // vente n'a pas le droit de passer outre. Sans compte, le reglement par carte est refuse.
        var bank = "BQ" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/treasury/bank-accounts",
            new CreateBankAccountRequest(bank, "Compte POS", "Banque", "0000" + bank),
            RaqmiApiFactory.JsonOptions));

        // Un reglement qui depasse le solde est refuse plutot qu'arrondi.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/pos/orders/{ticket.Id}/settle",
                new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 2_500m),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var partial = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 1_200m),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(PosOrderStatus.Served, partial.Status);
        Assert.Equal(800m, partial.Balance);

        // Carte sans compte encaisseur : refus de la tresorerie, rendu tel quel a l'ecran.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/pos/orders/{ticket.Id}/settle",
                new SettlePosOrderRequest(partial.Version, PosPaymentKind.Card, 800m),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var settled = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(partial.Version, PosPaymentKind.Card, 800m, BankAccountCode: bank),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(PosOrderStatus.Settled, settled.Status);
        Assert.Equal(2, settled.Payments.Count);

        var session = await Read<PosCashSessionResponse>(await client.GetAsync($"/api/v1/pos/outlets/{outlet.Id}/cash-session"));

        // Les especes vont au tiroir, la carte au bordereau du terminal : l'attendu ne compte que
        // les especes, sinon le comptage du tiroir serait faux de tout le montant des cartes.
        Assert.Equal(1_200m, session.CashCollected);
        Assert.Equal(800m, session.CardCollected);
        Assert.Equal(2_200m, session.ExpectedCash);
    }

    [Fact]
    public async Task La_cloture_Z_refuse_un_service_inacheve_puis_fige_l_ecart()
    {
        using var client = await ClientAsync();
        var outlet = await CreateOutletAsync(client, await UnitAsync(), "Piscine", 4);
        var product = await CreateProductAsync(client, outlet.Id, "Jus", 300m, 9m);
        var ticket = await ServedTicketAsync(client, outlet.Id, product.Id, 1, table: 1);

        await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session",
            new OpenPosCashSessionRequest(2_000m)));

        // Un ticket servi et non regle contient de l'argent que le caissier n'a pas encore pris :
        // cloturer maintenant produirait un attendu faux et un ecart imputable a personne.
        var refused = await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session/close",
            new ClosePosCashSessionRequest(2_000m));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 300m),
            RaqmiApiFactory.JsonOptions));

        // Le tiroir contient 50 de moins que l'attendu : l'ecart est conserve tel quel.
        var closed = await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session/close",
            new ClosePosCashSessionRequest(2_250m, "Écart constaté en fin de service.")));

        Assert.Equal(PosCashSessionStatus.Closed, closed.Status);
        Assert.Equal(2_300m, closed.ExpectedCash);
        Assert.Equal(2_250m, closed.CountedCash);
        Assert.Equal(-50m, closed.Variance);

        // La caisse est fermee : la route rend 200 et un corps JSON « null », PAS un corps vide.
        //
        // La nuance a coute un plantage a la premiere ouverture de l'ecran : Results.Ok(null)
        // n'ecrit AUCUN corps, et le client lourd tombait sur une chaine vide en attendant du
        // JSON. Assertion sur le corps EXACT, et non sur « vide ou null » : c'est la difference
        // que le defaut exploitait.
        var afterClose = await client.GetAsync($"/api/v1/pos/outlets/{outlet.Id}/cash-session");
        Assert.Equal(HttpStatusCode.OK, afterClose.StatusCode);
        Assert.Equal("null", (await afterClose.Content.ReadAsStringAsync()).Trim());
        Assert.Null(await afterClose.Content.ReadFromJsonAsync<PosCashSessionResponse>(RaqmiApiFactory.JsonOptions));
    }

    // ------------------------------------------------------------------ Stock

    [Fact]
    public async Task Le_ticket_solde_sort_les_articles_suivis_du_stock()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var warehouse = "MAG" + suffix;
        var stockItem = "BOI" + suffix;
        var article = "ART" + suffix;

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/inventory/warehouses",
            new CreateWarehouseRequest(warehouse, "Cave du bar", unit),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/inventory/items",
            new CreateStockItemRequest(stockItem, "Soda 33cl", "piece", StockItemCategory.Boisson, 0m),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/inventory/movements",
            new CreateStockMovementRequest(warehouse, stockItem, new DateOnly(2030, 1, 1), StockMovementKind.PurchaseEntry, 10m, 80m, "BL-POS", null, null, null, null),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/catalog/articles",
            new CreateArticleRequest(article, "Soda 33cl", "piece", 19m, 200m, "Boissons", TracksStock: true, StockItemCode: stockItem),
            RaqmiApiFactory.JsonOptions));

        // Point de vente SANS magasin : le reglement doit refuser plutot que de vendre en silence
        // une marchandise que l'inventaire continuerait de compter.
        var outletWithoutWarehouse = await CreateOutletAsync(client, unit, "Bar sans magasin", 2);
        var linkedProduct = await CreateProductAsync(client, outletWithoutWarehouse.Id, "Soda", 250m, 19m, article);
        var blocked = await ServedTicketAsync(client, outletWithoutWarehouse.Id, linkedProduct.Id, 1, table: 1);

        await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outletWithoutWarehouse.Id}/cash-session",
            new OpenPosCashSessionRequest(0m)));

        var refused = await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{blocked.Id}/settle",
            new SettlePosOrderRequest(blocked.Version, PosPaymentKind.Cash, 250m),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("magasin", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // ... et rien n'a ete encaisse : le refus de la sortie annule tout le reglement.
        var untouched = await Read<PosOrderResponse[]>(await client.GetAsync($"/api/v1/pos/outlets/{outletWithoutWarehouse.Id}/orders"));
        Assert.Empty(untouched.Single(current => current.Id == blocked.Id).Payments);

        // Avec magasin : la sortie part vraiment.
        var outlet = await CreateOutletAsync(client, unit, "Bar avec magasin", 2, warehouse);
        var product = await CreateProductAsync(client, outlet.Id, "Soda", 250m, 19m, article);
        var ticket = await ServedTicketAsync(client, outlet.Id, product.Id, 3, table: 1);

        await Read<PosCashSessionResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/cash-session",
            new OpenPosCashSessionRequest(0m)));

        var settled = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.Cash, 750m),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(PosOrderStatus.Settled, settled.Status);

        var stock = await Read<WarehouseStockResponse>(await client.GetAsync($"/api/v1/inventory/warehouses/{warehouse}/stock"));
        Assert.Equal(7m, stock.Rows.Single(row => row.ItemCode == stockItem).Quantity);
    }

    // ------------------------------------------------------------------ Transfert chambre

    [Fact]
    public async Task Un_transfert_chambre_pose_une_ligne_par_taux_sur_la_note_et_n_entre_pas_en_caisse()
    {
        using var pmsFactory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ITariffResolutionService>();
            services.AddSingleton<ITariffResolutionService>(new StubTariffResolutionService(10_000m, "STD"));
        }));

        using var client = await ClientAsync(pmsFactory);
        var unit = await UnitAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var reservationId = await CheckedInReservationAsync(client, unit, suffix);

        var outlet = await CreateOutletAsync(client, unit, "Room service " + suffix, 2);
        var food = await CreateProductAsync(client, outlet.Id, "Plat", 1_000m, 19m);
        var water = await CreateProductAsync(client, outlet.Id, "Eau", 100m, 9m);

        var ticket = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outlet.Id}/orders",
            new OpenPosOrderRequest(0)));

        ticket = await AddReadyLineAsync(client, ticket, food.Id, 1);
        ticket = await AddReadyLineAsync(client, ticket, water.Id, 2);
        ticket = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/serve",
            new ServePosOrderRequest(ticket.Version)));

        Assert.Equal(1_200m, ticket.Total);

        // Un transfert PARTIEL est refuse : il faudrait sinon decider quel taux de TVA part en
        // chambre et lequel reste en caisse, ce que personne ne peut deviner.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/pos/orders/{ticket.Id}/settle",
                new SettlePosOrderRequest(ticket.Version, PosPaymentKind.RoomTransfer, 600m, reservationId),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var settled = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{ticket.Id}/settle",
            new SettlePosOrderRequest(ticket.Version, PosPaymentKind.RoomTransfer, 1_200m, reservationId),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(PosOrderStatus.Settled, settled.Status);
        Assert.Null(settled.Payments.Single().CashReceiptId);
        Assert.Equal(reservationId, settled.Payments.Single().ReservationId);

        // UNE LIGNE PAR TAUX sur la note : la ligne de folio ne porte qu'un taux, un ticket qui
        // melange 9 et 19 en produit donc deux, et leur somme fait le ticket.
        var folio = await Read<FolioResponse>(await client.GetAsync($"/api/v1/lodging/reservations/{reservationId}/folio"));
        var transferred = folio.Charges.Where(charge => charge.Label.Contains(settled.TicketNumber, StringComparison.Ordinal)).ToArray();

        Assert.Equal(2, transferred.Length);
        Assert.Equal(1_200m, transferred.Sum(charge => charge.Amount));
        Assert.Contains(transferred, charge => charge.VatRate == 19m && charge.Amount == 1_000m);
        Assert.Contains(transferred, charge => charge.VatRate == 9m && charge.Amount == 200m);

        // Rien n'est entre en caisse : aucune session n'a ete ouverte et le ticket est pourtant solde.
        var session = await client.GetAsync($"/api/v1/pos/outlets/{outlet.Id}/cash-session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
    }

    // ------------------------------------------------------------------ Outils

    private async Task<HttpClient> ClientAsync(WebApplicationFactory<Program>? host = null)
    {
        var name = "pos" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        if (host is null)
        {
            return await factory.CreateAuthenticatedClientAsync(name, Password);
        }

        var client = host.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { userNameOrEmail = name, password = Password });
        var token = await login.Content.ReadFromJsonAsync<AuthenticationResultForTest>(RaqmiApiFactory.JsonOptions);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token!.AccessToken);

        return client;
    }

    private sealed record AuthenticationResultForTest(string AccessToken);

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("P" + Guid.NewGuid().ToString("N")[..10], "Unité POS");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    /// <summary>Le corps du refus est joint a l'echec : un 400 nu ne dit pas ce qui a ete refuse.</summary>
    private static async Task Succeeds(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<PosOutletResponse> CreateOutletAsync(
        HttpClient client,
        string unit,
        string name,
        int tables,
        string? warehouse = null) =>
        await Read<PosOutletResponse>(await client.PostAsJsonAsync(
            "/api/v1/pos/outlets",
            new CreatePosOutletRequest(unit, name, tables, warehouse),
            RaqmiApiFactory.JsonOptions));

    private static async Task<PosProductResponse> CreateProductAsync(
        HttpClient client,
        Guid outletId,
        string name,
        decimal price,
        decimal vatRate,
        string? articleCode = null) =>
        await Read<PosProductResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outletId}/products",
            new CreatePosProductRequest(name, price, PosStation.Bar, vatRate, articleCode),
            RaqmiApiFactory.JsonOptions));

    /// <summary>Ouvre un ticket, y pose une ligne, la mene jusqu'a Prete, puis termine le service.</summary>
    private static async Task<PosOrderResponse> ServedTicketAsync(
        HttpClient client,
        Guid outletId,
        Guid productId,
        int quantity,
        int table)
    {
        var order = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/outlets/{outletId}/orders",
            new OpenPosOrderRequest(table)));

        order = await AddReadyLineAsync(client, order, productId, quantity);

        return await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{order.Id}/serve",
            new ServePosOrderRequest(order.Version)));
    }

    private static async Task<PosOrderResponse> AddReadyLineAsync(
        HttpClient client,
        PosOrderResponse order,
        Guid productId,
        int quantity)
    {
        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{order.Id}/lines",
            new AddPosLineRequest(productId, quantity, null, order.Version)));

        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
            $"/api/v1/pos/orders/{order.Id}/send",
            new ServePosOrderRequest(order.Version)));

        foreach (var line in order.Lines.Where(current => current.Status == PosLineStatus.Sent).ToArray())
        {
            order = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
                $"/api/v1/pos/orders/{order.Id}/lines/{line.Id}/status",
                new PosLineTransitionRequest(order.Version, PosLineStatus.InPreparation),
                RaqmiApiFactory.JsonOptions));

            order = await Read<PosOrderResponse>(await client.PostAsJsonAsync(
                $"/api/v1/pos/orders/{order.Id}/lines/{line.Id}/status",
                new PosLineTransitionRequest(order.Version, PosLineStatus.Ready),
                RaqmiApiFactory.JsonOptions));
        }

        return order;
    }

    private static async Task<Guid> CheckedInReservationAsync(HttpClient client, string unit, string suffix)
    {
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/lodging/room-types",
            new CreateRoomTypeRequest(unit, "STD" + suffix, "Standard", 2),
            RaqmiApiFactory.JsonOptions));

        var room = await Read<RoomResponse>(await client.PostAsJsonAsync(
            "/api/v1/lodging/rooms",
            new CreateRoomRequest(unit, "R" + suffix, "STD" + suffix),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/billing/customers",
            new CreateCustomerRequest("CLI" + suffix, "Client POS", CustomerType.Individual),
            RaqmiApiFactory.JsonOptions));

        var arrival = BusinessClock.Today();

        var reservation = await Read<ReservationResponse>(await client.PostAsJsonAsync(
            "/api/v1/lodging/reservations",
            new CreateReservationRequest(unit, room.Id, "CLI" + suffix, arrival, arrival.AddDays(2), 1),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsync(
            $"/api/v1/lodging/reservations/{reservation.Id}/check-in",
            content: null));

        return reservation.Id;
    }
}
