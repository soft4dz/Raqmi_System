using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Closing;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

/// <summary>
/// Sessions de caisse (P1-13) de bout en bout, par HTTP : une unite qui a une caisse active
/// refuse les especes hors session, rattache a la session ouverte tout ce que son caissier
/// encaisse, et ne se clot qu'avec un comptage ; une session close est figee, elle se valide par
/// un responsable qui n'est pas le caissier, et la journee ne se cloture pas tant qu'une caisse
/// reste ouverte.
/// </summary>
public sealed class CashSessionEndpointTests : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Correct-Horse-Battery-42!";

    private readonly RaqmiApiFactory _factory;

    public CashSessionEndpointTests(RaqmiApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Une_unite_sans_caisse_encaisse_comme_avant()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSNOREG", "Unite sans caisse");
        using var cashier = await CreateUserClientAsync("cs.noreg.cashier", RoleCatalog.Cashier);

        var response = await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 40m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Les_especes_sont_refusees_sans_session_et_rattachees_avec_elle()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSCTRL", "Unite sous caisse");
        using var manager = await CreateUserClientAsync("cs.ctrl.manager", RoleCatalog.UnitManager);
        using var cashier = await CreateUserClientAsync("cs.ctrl.cashier", RoleCatalog.Cashier);

        var register = await CreateRegisterAsync(manager, unit, "RECEP", 5m);

        var refused = await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 40m);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("session de caisse", await refused.Content.ReadAsStringAsync());

        // Un virement saisi hors session n'entre dans aucun tiroir : il reste accepte.
        var transfer = await PostReceiptAsync(cashier, unit, PaymentMethod.BankTransfer, 900m, "VIR-1", await CreateBankAccountAsync(cashier, "CSCTRL-BQ"));
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);

        var session = await OpenAsync(cashier, register.Id, 100m);
        Assert.Equal(CashSessionStatus.Open, session.Session.Status);
        Assert.Equal("cs.ctrl.cashier", session.Session.CashierUserName);

        var cash = await ConfirmAsync(cashier, await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 40m));
        var card = await ConfirmAsync(cashier, await PostReceiptAsync(cashier, unit, PaymentMethod.Card, 60m, "CB-1", "CSCTRL-BQ"));

        var current = await cashier.GetFromJsonAsync<CashSessionDetailResponse>(
            "/api/v1/treasury/cash-sessions/current",
            RaqmiApiFactory.JsonOptions);

        Assert.NotNull(current);
        Assert.Equal(session.Session.Id, current!.Session.Id);
        Assert.Equal(2, current.Receipts.Count);
        Assert.Contains(current.Receipts, receipt => receipt.Id == cash.Id);
        Assert.Contains(current.Receipts, receipt => receipt.Id == card.Id);

        var cashLine = Assert.Single(current.Lines, line => line.Method == PaymentMethod.Cash);
        Assert.Equal(40m, cashLine.Collected);
        Assert.Equal(140m, cashLine.Expected);
    }

    [Fact]
    public async Task Une_caisse_et_un_caissier_n_ont_qu_une_session_ouverte()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSONE", "Unite une session");
        using var manager = await CreateUserClientAsync("cs.one.manager", RoleCatalog.UnitManager);
        using var first = await CreateUserClientAsync("cs.one.first", RoleCatalog.Cashier);
        using var second = await CreateUserClientAsync("cs.one.second", RoleCatalog.Cashier);

        var registerA = await CreateRegisterAsync(manager, unit, "A", 5m);
        var registerB = await CreateRegisterAsync(manager, unit, "B", 5m);

        await OpenAsync(first, registerA.Id, 50m);

        var sameRegister = await first.PostAsJsonAsync(
            "/api/v1/treasury/cash-sessions",
            new OpenCashSessionRequest(registerA.Id, 0m),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, sameRegister.StatusCode);

        var otherRegisterSameCashier = await first.PostAsJsonAsync(
            "/api/v1/treasury/cash-sessions",
            new OpenCashSessionRequest(registerB.Id, 0m),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, otherRegisterSameCashier.StatusCode);

        var otherCashierSameRegister = await second.PostAsJsonAsync(
            "/api/v1/treasury/cash-sessions",
            new OpenCashSessionRequest(registerA.Id, 0m),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, otherCashierSameRegister.StatusCode);

        var negativeFloat = await second.PostAsJsonAsync(
            "/api/v1/treasury/cash-sessions",
            new OpenCashSessionRequest(registerB.Id, -10m),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, negativeFloat.StatusCode);

        await OpenAsync(second, registerB.Id, 0m);
    }

    [Fact]
    public async Task La_cloture_exige_le_comptage_et_une_justification_au_dela_du_seuil()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSCLOSE", "Unite cloture");
        using var manager = await CreateUserClientAsync("cs.close.manager", RoleCatalog.UnitManager);
        using var cashier = await CreateUserClientAsync("cs.close.cashier", RoleCatalog.Cashier);

        var register = await CreateRegisterAsync(manager, unit, "CLOSE", 5m);
        var session = await OpenAsync(cashier, register.Id, 100m);

        await ConfirmAsync(cashier, await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 200m));
        var draft = await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 15m);
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);

        var closeUrl = $"/api/v1/treasury/cash-sessions/{session.Session.Id}/close";

        // Un brouillon en cours bloque la cloture : il n'est ni encaisse ni abandonne.
        var withDraft = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 300m)]),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, withDraft.StatusCode);

        var draftReceipt = await draft.Content.ReadFromJsonAsync<CashReceiptResponse>(RaqmiApiFactory.JsonOptions);
        var cancelDraft = await cashier.PostAsJsonAsync(
            $"/api/v1/treasury/receipts/{draftReceipt!.Id}/cancel",
            new CancelCashReceiptRequest("Saisie en double."),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, cancelDraft.StatusCode);

        var withoutCount = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([]),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCount.StatusCode);

        var duplicated = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 300m), new CashCountRequest(PaymentMethod.Cash, 1m)]),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, duplicated.StatusCode);

        var unjustified = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 280m)]),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, unjustified.StatusCode);

        var closed = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 280m)], "Billet de 20 manquant."),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);

        var detail = await closed.Content.ReadFromJsonAsync<CashSessionDetailResponse>(RaqmiApiFactory.JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(CashSessionStatus.Closed, detail!.Session.Status);
        Assert.Equal(-20m, detail.Session.TotalVariance);
        Assert.Equal("Billet de 20 manquant.", detail.Session.Justification);

        var line = Assert.Single(detail.Lines);
        Assert.Equal(PaymentMethod.Cash, line.Method);
        Assert.Equal(300m, line.Expected);
        Assert.Equal(280m, line.Counted);
        Assert.Equal(-20m, line.Variance);

        var again = await cashier.PostAsJsonAsync(
            closeUrl,
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 300m)]),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // Plus de session : les especes sont de nouveau refusees.
        var afterClose = await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 10m);
        Assert.Equal(HttpStatusCode.BadRequest, afterClose.StatusCode);
    }

    [Fact]
    public async Task Une_session_close_est_figee_et_se_valide_par_un_autre_responsable()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSVALID", "Unite validation");
        using var manager = await CreateUserClientAsync("cs.valid.manager", RoleCatalog.UnitManager);
        using var otherManager = await CreateUserClientAsync("cs.valid.manager2", RoleCatalog.UnitManager);
        using var cashier = await CreateUserClientAsync("cs.valid.cashier", RoleCatalog.Cashier);

        var register = await CreateRegisterAsync(manager, unit, "VALID", 5m);

        // Le responsable tient lui-meme la caisse : il ne pourra pas valider sa propre session.
        var managerSession = await OpenAsync(manager, register.Id, 0m);
        await CloseAsync(manager, managerSession.Session.Id, 0m);

        var selfValidation = await manager.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{managerSession.Session.Id}/validate",
            new ValidateCashSessionRequest(),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, selfValidation.StatusCode);

        var session = await OpenAsync(cashier, register.Id, 50m);
        var receipt = await ConfirmAsync(cashier, await PostReceiptAsync(cashier, unit, PaymentMethod.Cash, 70m));

        var validateOpen = await otherManager.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{session.Session.Id}/validate",
            new ValidateCashSessionRequest(),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, validateOpen.StatusCode);

        await CloseAsync(cashier, session.Session.Id, 120m);

        // L'encaissement d'une session close ne s'annule plus : il est fige avec elle.
        var cancel = await cashier.PostAsJsonAsync(
            $"/api/v1/treasury/receipts/{receipt.Id}/cancel",
            new CancelCashReceiptRequest("Tentative apres cloture."),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);

        var byCashier = await cashier.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{session.Session.Id}/validate",
            new ValidateCashSessionRequest(),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);

        var validated = await otherManager.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{session.Session.Id}/validate",
            new ValidateCashSessionRequest("Comptage contrôlé."),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, validated.StatusCode);

        var detail = await validated.Content.ReadFromJsonAsync<CashSessionDetailResponse>(RaqmiApiFactory.JsonOptions);
        Assert.Equal(CashSessionStatus.Validated, detail!.Session.Status);
        Assert.Equal("cs.valid.manager2", detail.Session.ValidatedBy);

        var twice = await otherManager.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{session.Session.Id}/validate",
            new ValidateCashSessionRequest(),
            RaqmiApiFactory.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
    }

    [Fact]
    public async Task Un_caissier_ne_cloture_pas_la_session_d_un_autre()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSOTHER", "Unite autre caissier");
        using var manager = await CreateUserClientAsync("cs.other.manager", RoleCatalog.UnitManager);
        using var owner = await CreateUserClientAsync("cs.other.owner", RoleCatalog.Cashier);
        using var intruder = await CreateUserClientAsync("cs.other.intruder", RoleCatalog.Cashier);

        var register = await CreateRegisterAsync(manager, unit, "OTHER", 5m);
        var session = await OpenAsync(owner, register.Id, 10m);

        var response = await intruder.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{session.Session.Id}/close",
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, 10m)]),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Un_caissier_ne_cree_pas_de_caisse()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSPERM", "Unite permissions");
        using var cashier = await CreateUserClientAsync("cs.perm.cashier", RoleCatalog.Cashier);

        var response = await cashier.PostAsJsonAsync(
            "/api/v1/treasury/cash-registers",
            new CreateCashRegisterRequest(unit, "PERM", "Caisse", 5m),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task La_journee_ne_se_cloture_pas_tant_qu_une_caisse_est_ouverte()
    {
        var unit = await _factory.CreateHotelUnitAsync("CSDAY", "Unite journee");
        using var manager = await CreateUserClientAsync("cs.day.manager", RoleCatalog.UnitManager);
        using var cashier = await CreateUserClientAsync("cs.day.cashier", RoleCatalog.Cashier);
        using var admin = await CreateUserClientAsync("cs.day.admin", RoleCatalog.SystemAdministrator);

        var register = await CreateRegisterAsync(manager, unit, "DAY", 5m);
        var session = await OpenAsync(cashier, register.Id, 10m);

        var response = await admin.PostAsJsonAsync(
            "/api/v1/closing/daily/close",
            new CloseBusinessDayRequest(session.Session.BusinessDate, unit),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("session(s) de caisse", await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> CreateUserClientAsync(string userName, string role)
    {
        await _factory.CreateUserAsync(userName, $"{userName}@example.com", userName, Password, role);
        return await _factory.CreateAuthenticatedClientAsync(userName, Password);
    }

    private static async Task<CashRegisterResponse> CreateRegisterAsync(HttpClient client, string unit, string code, decimal threshold)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/treasury/cash-registers",
            new CreateCashRegisterRequest(unit, code, $"Caisse {code}", threshold),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CashRegisterResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task<string> CreateBankAccountAsync(HttpClient client, string code)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/treasury/bank-accounts",
            new CreateBankAccountRequest(code, $"Compte {code}", "BIAT", "TN5904018104003612345678"),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return code;
    }

    private static async Task<CashSessionDetailResponse> OpenAsync(HttpClient client, Guid registerId, decimal openingFloat)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/treasury/cash-sessions",
            new OpenCashSessionRequest(registerId, openingFloat),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CashSessionDetailResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task CloseAsync(HttpClient client, Guid sessionId, decimal countedCash)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/v1/treasury/cash-sessions/{sessionId}/close",
            new CloseCashSessionRequest([new CashCountRequest(PaymentMethod.Cash, countedCash)]),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> PostReceiptAsync(
        HttpClient client,
        string unit,
        PaymentMethod method,
        decimal amount,
        string? reference = null,
        string? bankAccountCode = null) =>
        client.PostAsJsonAsync(
            "/api/v1/treasury/receipts",
            new CreateCashReceiptRequest(BusinessClock.DateOf(DateTimeOffset.UtcNow), unit, method, amount, Reference: reference, BankAccountCode: bankAccountCode),
            RaqmiApiFactory.JsonOptions);

    private static async Task<CashReceiptResponse> ConfirmAsync(HttpClient client, HttpResponseMessage created)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var receipt = await created.Content.ReadFromJsonAsync<CashReceiptResponse>(RaqmiApiFactory.JsonOptions);

        var confirm = await client.PostAsync($"/api/v1/treasury/receipts/{receipt!.Id}/confirm", content: null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        return (await confirm.Content.ReadFromJsonAsync<CashReceiptResponse>(RaqmiApiFactory.JsonOptions))!;
    }
}
