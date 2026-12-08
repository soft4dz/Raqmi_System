using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Inventory;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

/// <summary>
/// Factures fournisseurs et rapprochement a trois voies, joues en HTTP de bout en bout.
///
/// SIX GARANTIES, DANS L'ORDRE DE CE QUE COUTE L'ERREUR.
///
/// 1. ON NE SAISIT PAS DEUX FOIS LA MEME FACTURE. C'est la faute la plus chere du module et celle
///    qui ne se voit pas le jour meme. Corollaire teste aussi : une facture ANNULEE libere son
///    numero, sinon une faute de frappe interdirait a jamais de saisir la vraie.
/// 2. LE RAPPROCHEMENT CUMULE LES FACTURES. Deux factures qui tiennent chacune dans le recu
///    peuvent ensemble le depasser - c'est la facon la plus discrete de payer deux fois la meme
///    marchandise, et rien d'autre que ce cumul ne l'attrape.
/// 3. UN ECART EXIGE UN MOTIF ECRIT, et le motif est fige. Le module ne bloque pas le paiement :
///    il interdit qu'on le fasse sans que personne ne l'ait dit.
/// 4. LE RAPPROCHEMENT EST CALCULE, JAMAIS STOCKE. Une reception saisie en retard efface l'ecart
///    d'elle-meme ; un ecart fige en base resterait faux jusqu'a ce qu'on y repasse.
/// 5. SAISIR N'EST PAS APPROUVER. Deux cles, et seul un vrai 403 le prouve.
/// 6. UNE LIGNE HORS COMMANDE N'EST PAS UN ECART. Un frais de port n'est pas de la
///    sur-facturation ; le compter comme tel noierait les vrais ecarts.
/// </summary>
public sealed class SupplierInvoiceTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Factures-Fournisseurs-2026!";

    private const string Coffee = "CAF-01";
    private const string Sugar = "SUC-09";

    private readonly Dictionary<string, string> _warehouses = [];

    private WebApplicationFactory<Program>? _stockFactory;

    [Fact]
    public async Task Une_facture_ne_se_saisit_pas_deux_fois_et_l_annulation_libere_le_numero()
    {
        var (client, unit, supplier) = await SetUpAsync();

        var request = new RecordSupplierInvoiceRequest(
            unit, supplier, "FA-2026-0042",
            new DateOnly(2026, 3, 2), new DateOnly(2026, 4, 1),
            10_000m, 1_900m,
            [new SupplierInvoiceLineRequest(null, "Café en grains", 10m, 1_000m, 19m)]);

        var first = await Read<SupplierInvoiceResponse>(await client.PostAsJsonAsync(
            "/api/v1/supplier-invoices", request, RaqmiApiFactory.JsonOptions));

        Assert.Equal(SupplierInvoiceStatus.Saisie, first.Status);
        Assert.StartsWith("FRN-", first.Reference, StringComparison.Ordinal);
        Assert.Equal(11_900m, first.DeclaredTotalInclVat);

        // LA MEME FACTURE, RESAISIE : refusee, et le message nomme la reference deja au registre
        // pour qu'on retrouve la piece plutot que de la chercher.
        var duplicate = await client.PostAsJsonAsync(
            "/api/v1/supplier-invoices", request, RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains(first.Reference, await duplicate.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // ANNULER LIBERE LE NUMERO : une faute de frappe ne doit pas interdire a jamais de saisir
        // la vraie facture du fournisseur.
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{first.Id}/cancellation",
            new CloseSupplierInvoiceRequest("Saisie sur le mauvais fournisseur."),
            RaqmiApiFactory.JsonOptions));

        var again = await Read<SupplierInvoiceResponse>(await client.PostAsJsonAsync(
            "/api/v1/supplier-invoices", request, RaqmiApiFactory.JsonOptions));

        Assert.NotEqual(first.Id, again.Id);
        Assert.Equal(SupplierInvoiceStatus.Saisie, again.Status);
    }

    [Fact]
    public async Task Le_rapprochement_cumule_les_factures_sur_une_meme_ligne_de_commande()
    {
        var (client, unit, supplier) = await SetUpAsync();
        var order = await ApprovedOrderAsync(client, supplier, quantity: 100m, unitPrice: 250m);

        // Recu 60 sur 100 : c'est le plafond de ce qui peut etre facture sans ecart.
        await ReceiveAsync(client, order.Id, order.LineId, 60m);

        var firstInvoice = await RecordAsync(
            client, unit, supplier, "FA-CUM-1", order.Id,
            [new SupplierInvoiceLineRequest(order.LineId, "Café en grains", 40m, 250m, 19m)],
            declaredExclVat: 10_000m, declaredVat: 1_900m);

        var firstMatch = await MatchAsync(client, firstInvoice.Id);
        var firstLine = Assert.Single(firstMatch.Lines, line => line.LineNumber == 1);

        // 40 facture, 60 recu : il RESTE a facturer. Ce n'est pas un ecart en notre defaveur, mais
        // le rapprochement le dit quand meme - sinon on croirait la commande soldee.
        Assert.Equal(MatchLineStatus.EcartQuantite, firstLine.Status);
        Assert.Equal(-20m, firstLine.QuantityVariance);
        Assert.Equal(0m, firstLine.PreviouslyInvoicedQuantity);

        // LA SECONDE FACTURE TIENT, SEULE, DANS LE RECU : 30 <= 60. Sans cumul, elle passerait
        // pour conforme - et on aurait paye 70 unites pour 60 recues.
        var secondInvoice = await RecordAsync(
            client, unit, supplier, "FA-CUM-2", order.Id,
            [new SupplierInvoiceLineRequest(order.LineId, "Café en grains", 30m, 250m, 19m)],
            declaredExclVat: 7_500m, declaredVat: 1_425m);

        var secondMatch = await MatchAsync(client, secondInvoice.Id);
        var secondLine = Assert.Single(secondMatch.Lines, line => line.LineNumber == 1);

        Assert.True(secondMatch.HasVariance);
        Assert.Equal(MatchLineStatus.EcartQuantite, secondLine.Status);

        // 40 deja facturees + 30 = 70 contre 60 recues : DIX DE TROP, et c'est le cumul qui le dit,
        // pas la facture prise isolement.
        Assert.Equal(40m, secondLine.PreviouslyInvoicedQuantity);
        Assert.Equal(10m, secondLine.QuantityVariance);
        Assert.Equal(60m, secondLine.ReceivedQuantity);
        Assert.Equal(100m, secondLine.OrderedQuantity);
        Assert.Contains(secondMatch.Findings, finding =>
            finding.Contains("déjà facturé", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_ecart_exige_un_motif_ecrit_et_la_facture_approuvee_se_fige()
    {
        var (client, unit, supplier) = await SetUpAsync();
        var order = await ApprovedOrderAsync(client, supplier, quantity: 20m, unitPrice: 300m);
        await ReceiveAsync(client, order.Id, order.LineId, 20m);

        // Le fournisseur facture 330 au lieu des 300 commandes : hausse non annoncee.
        var invoice = await RecordAsync(
            client, unit, supplier, "FA-PRIX-1", order.Id,
            [new SupplierInvoiceLineRequest(order.LineId, "Café en grains", 20m, 330m, 19m)],
            declaredExclVat: 6_600m, declaredVat: 1_254m);

        var match = await MatchAsync(client, invoice.Id);
        var line = Assert.Single(match.Lines, row => row.LineNumber == 1);

        Assert.True(match.HasVariance);
        Assert.Equal(MatchLineStatus.EcartPrix, line.Status);
        Assert.Equal(30m, line.PriceVariance);
        Assert.Equal(600m, line.AmountVariance);
        Assert.Equal(600m, match.TotalAmountVariance);

        // APPROUVER SANS RIEN ECRIRE EST REFUSE. Le module ne bloque pas le paiement d'une facture
        // superieure a la commande - il interdit qu'on le fasse en silence.
        var silent = await client.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, silent.StatusCode);

        const string Reason = "Hausse de 10 % convenue au téléphone avec le commercial le 28/02.";

        var approved = await Read<SupplierInvoiceResponse>(await client.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(Reason),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(SupplierInvoiceStatus.Approuvee, approved.Status);
        Assert.True(approved.ApprovedWithVariance);
        Assert.Equal(Reason, approved.VarianceJustification);

        // APPROUVEE, DONC FIGEE : elle engage l'etablissement et ne se corrige plus.
        var amend = await client.PutAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}",
            new AmendSupplierInvoiceRequest(
                new DateOnly(2026, 3, 2), new DateOnly(2026, 4, 1), 100m, 19m,
                [new SupplierInvoiceLineRequest(order.LineId, "Café", 1m, 100m, 19m)]),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, amend.StatusCode);
    }

    [Fact]
    public async Task Une_reception_saisie_en_retard_efface_l_ecart_d_elle_meme()
    {
        var (client, unit, supplier) = await SetUpAsync();
        var order = await ApprovedOrderAsync(client, supplier, quantity: 50m, unitPrice: 120m);

        // Le reste du bon de livraison est encore au quai : seules 20 unites sont entrees.
        await ReceiveAsync(client, order.Id, order.LineId, 20m);

        var invoice = await RecordAsync(
            client, unit, supplier, "FA-RETARD-1", order.Id,
            [new SupplierInvoiceLineRequest(order.LineId, "Café en grains", 50m, 120m, 19m)],
            declaredExclVat: 6_000m, declaredVat: 1_140m);

        var before = await MatchAsync(client, invoice.Id);
        Assert.True(before.HasVariance);
        Assert.Equal(30m, Assert.Single(before.Lines, row => row.LineNumber == 1).QuantityVariance);

        // LE MAGASINIER SAISIT ENFIN LE RESTE. Rien n'a ete relance, aucune tache de fond n'existe :
        // le rapprochement est recalcule a la lecture.
        await ReceiveAsync(client, order.Id, order.LineId, 30m);

        var after = await MatchAsync(client, invoice.Id);
        var line = Assert.Single(after.Lines, row => row.LineNumber == 1);

        Assert.False(after.HasVariance);
        Assert.Equal(MatchLineStatus.Conforme, line.Status);
        Assert.Equal(0m, line.QuantityVariance);
        Assert.Empty(after.Findings);

        // ET L'APPROBATION PASSE SANS MOTIF, parce que la garde porte sur ce qui est vrai au moment
        // ou l'on engage, pas sur ce qui l'etait a la saisie.
        var approved = await Read<SupplierInvoiceResponse>(await client.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(SupplierInvoiceStatus.Approuvee, approved.Status);
        Assert.False(approved.ApprovedWithVariance);
        Assert.Null(approved.VarianceJustification);
    }

    [Fact]
    public async Task Saisir_une_facture_ne_donne_pas_le_droit_de_l_approuver()
    {
        var (admin, unit, supplier) = await SetUpAsync();

        var clerkName = "facture.saisie" + Guid.NewGuid().ToString("N")[..8];
        await CreateRestrictedUserAsync(
            clerkName, PermissionCatalog.SupplierInvoiceRead, PermissionCatalog.SupplierInvoiceManage);

        using var clerk = await LoginAsync(clerkName);

        var invoice = await Read<SupplierInvoiceResponse>(await clerk.PostAsJsonAsync(
            "/api/v1/supplier-invoices",
            new RecordSupplierInvoiceRequest(
                unit, supplier, "FA-DROITS-" + Guid.NewGuid().ToString("N")[..6],
                new DateOnly(2026, 3, 2), new DateOnly(2026, 4, 1), 500m, 95m,
                [new SupplierInvoiceLineRequest(null, "Frais de port", 1m, 500m, 19m)]),
            RaqmiApiFactory.JsonOptions));

        // IL A SAISI, IL N'APPROUVE PAS. Sans cette separation, la meme personne enregistrerait la
        // facture, constaterait l'ecart et ecrirait elle-meme le motif qui le justifie.
        var forbidden = await clerk.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        await Succeeds(await admin.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(),
            RaqmiApiFactory.JsonOptions));
    }

    [Fact]
    public async Task Une_ligne_hors_commande_est_signalee_sans_etre_comptee_comme_un_ecart()
    {
        var (client, unit, supplier) = await SetUpAsync();
        var order = await ApprovedOrderAsync(client, supplier, quantity: 10m, unitPrice: 400m);
        await ReceiveAsync(client, order.Id, order.LineId, 10m);

        // Le total declare tient compte du port ; la commande, non. C'est le cas courant.
        var invoice = await RecordAsync(
            client, unit, supplier, "FA-PORT-1", order.Id,
            [
                new SupplierInvoiceLineRequest(order.LineId, "Café en grains", 10m, 400m, 19m),
                new SupplierInvoiceLineRequest(null, "Frais de livraison", 1m, 350m, 19m)
            ],
            declaredExclVat: 4_350m, declaredVat: 826.50m);

        var match = await MatchAsync(client, invoice.Id);

        var ordered = Assert.Single(match.Lines, line => line.LineNumber == 1);
        var carriage = Assert.Single(match.Lines, line => line.LineNumber == 2);

        Assert.Equal(MatchLineStatus.Conforme, ordered.Status);
        Assert.Equal(MatchLineStatus.HorsCommande, carriage.Status);

        // UN FRAIS DE PORT N'EST PAS DE LA SUR-FACTURATION : aucun ecart, aucun motif exige.
        Assert.False(match.HasVariance);
        Assert.Empty(match.Findings);
        Assert.Equal(0m, match.TotalAmountVariance);

        // ET LE TOTAL DU PAPIER CONCORDE AVEC LA SOMME DES LIGNES : c'est la quatrieme
        // verification, celle qui attrape la ligne oubliee a la saisie.
        Assert.Equal(4_350m, match.LinesTotalExclVat);
        Assert.Equal(0m, match.HeaderVariance);

        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/supplier-invoices/{invoice.Id}/approval",
            new ApproveSupplierInvoiceRequest(),
            RaqmiApiFactory.JsonOptions));
    }

    [Fact]
    public async Task Un_total_declare_qui_ne_tombe_pas_juste_est_signale_sans_etre_corrige()
    {
        var (client, unit, supplier) = await SetUpAsync();

        // 3 x 1 000 = 3 000, mais le papier annonce 3 400 : une ligne manque, ou le total est faux.
        var invoice = await RecordAsync(
            client, unit, supplier, "FA-ENTETE-1", purchaseOrderId: null,
            [new SupplierInvoiceLineRequest(null, "Prestation de nettoyage", 3m, 1_000m, 19m)],
            declaredExclVat: 3_400m, declaredVat: 646m);

        var match = await MatchAsync(client, invoice.Id);

        // LES TOTAUX DU PAPIER SONT RECOPIES TELS QUELS, MEME FAUX : les recalculer effacerait
        // l'ecart qu'on cherche.
        Assert.Equal(3_400m, match.DeclaredTotalExclVat);
        Assert.Equal(3_000m, match.LinesTotalExclVat);
        Assert.Equal(400m, match.HeaderVariance);
        Assert.True(match.HasVariance);
    }

    // ------------------------------------------------------------------ Outils

    private sealed record OrderHandle(Guid Id, Guid LineId);

    /// <summary>
    /// Une unite, un depot rattache a cette unite, un fournisseur, et un client administrateur.
    /// LE DEPOT COMPTE : une commande n'a pas d'unite, elle a un magasin - et c'est par le magasin
    /// que le module retrouve l'hotel qui paie.
    /// </summary>
    private async Task<(HttpClient Client, string Unit, string Supplier)> SetUpAsync()
    {
        var name = "facture" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        var client = await LoginAsync(name);
        var unit = await factory.CreateHotelUnitAsync("F" + Guid.NewGuid().ToString("N")[..10], "Unité factures");
        var warehouse = "DEP" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/inventory/warehouses",
            new CreateWarehouseRequest(warehouse, "Économat factures", unit),
            RaqmiApiFactory.JsonOptions));

        var supplier = "FRN" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/purchasing/suppliers",
            new CreateSupplierRequest(supplier, "Torréfaction de la Casbah", SupplierType.Company),
            RaqmiApiFactory.JsonOptions));

        _warehouses[supplier] = warehouse;

        return (client, unit, supplier);
    }

    private async Task<OrderHandle> ApprovedOrderAsync(
        HttpClient client, string supplier, decimal quantity, decimal unitPrice)
    {
        var draft = await Read<PurchaseOrderResponse>(await client.PostAsJsonAsync(
            "/api/v1/purchasing/orders",
            new CreatePurchaseOrderRequest(
                supplier, _warehouses[supplier], BusinessClock.Today(),
                [new PurchaseOrderLineRequest(Coffee, "Café en grains", quantity, unitPrice)]),
            RaqmiApiFactory.JsonOptions));

        var approved = await Read<PurchaseOrderResponse>(
            await client.PostAsync($"/api/v1/purchasing/orders/{draft.Id}/approve", content: null));

        return new OrderHandle(approved.Id, approved.Lines.Single().Id);
    }

    private static async Task ReceiveAsync(HttpClient client, Guid orderId, Guid lineId, decimal quantity) =>
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/purchasing/orders/{orderId}/receive",
            new ReceivePurchaseOrderRequest([new ReceivePurchaseOrderLineRequest(lineId, quantity)]),
            RaqmiApiFactory.JsonOptions));

    private static async Task<SupplierInvoiceResponse> RecordAsync(
        HttpClient client,
        string unit,
        string supplier,
        string number,
        Guid? purchaseOrderId,
        IReadOnlyList<SupplierInvoiceLineRequest> lines,
        decimal declaredExclVat,
        decimal declaredVat) =>
        await Read<SupplierInvoiceResponse>(await client.PostAsJsonAsync(
            "/api/v1/supplier-invoices",
            new RecordSupplierInvoiceRequest(
                unit, supplier, number,
                new DateOnly(2026, 3, 2), new DateOnly(2026, 4, 1),
                declaredExclVat, declaredVat, lines, purchaseOrderId),
            RaqmiApiFactory.JsonOptions));

    private static async Task<ThreeWayMatch> MatchAsync(HttpClient client, Guid invoiceId) =>
        await Read<ThreeWayMatch>(await client.GetAsync($"/api/v1/supplier-invoices/{invoiceId}/match"));

    private async Task CreateRestrictedUserAsync(string userName, params string[] permissionKeys)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        var permissions = await db.Permissions
            .Where(permission => permissionKeys.Contains(permission.Key))
            .ToArrayAsync();

        // Sans cette garde, une cle absente de la base ferait echouer le test plus loin par un 403
        // dont on ne saurait pas s'il prouve la separation ou l'oubli du semis.
        Assert.True(
            permissions.Length == permissionKeys.Length,
            "Clés absentes du catalogue semé : " +
            string.Join(", ", permissionKeys.Except(permissions.Select(permission => permission.Key))));

        var role = new Role($"test.facture.{Guid.NewGuid():N}", "Rôle test factures", "Saisie sans approbation.");

        foreach (var permission in permissions)
        {
            role.GrantPermission(permission, DateTimeOffset.UtcNow);
        }

        db.Roles.Add(role);

        var user = new User(
            userName, userName + "@example.com", userName, hasher.Hash(Password), mustChangePassword: false);

        user.AssignRole(role, DateTimeOffset.UtcNow);
        db.Users.Add(user);

        await db.SaveChangesAsync();
    }

    private async Task<HttpClient> LoginAsync(string userName)
    {
        var client = StockFactory.CreateClient();

        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new LoginRequest(userName, Password), RaqmiApiFactory.JsonOptions);

        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<LoginResponse>(RaqmiApiFactory.JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.AccessToken);

        return client;
    }

    /// <summary>
    /// Le module Achats CONSOMME le port du stock pour generer l'entree en magasin ; ces tests
    /// portent sur le rapprochement, pas sur la valorisation du stock. On epingle donc le port avec
    /// les memes doublures que les tests d'achats, sur la meme base SQLite partagee.
    /// </summary>
    private WebApplicationFactory<Program> StockFactory => _stockFactory ??= factory.WithWebHostBuilder(
        builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IStockOperationService>();
            services.RemoveAll<IStockCostProvider>();

            services.AddSingleton<IStockOperationService>(new PurchasingStockOperationStub());
            services.AddSingleton<IStockCostProvider>(new PurchasingStockCostStub(Coffee, Sugar));
        }));

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
