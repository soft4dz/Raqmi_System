using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Tests;

/// <summary>
/// Contrats fournisseurs, joues en HTTP de bout en bout.
///
/// LE PREAVIS DE DENONCIATION EST CE QUE CES TESTS FIXENT. Un contrat a reconduction tacite qu'on
/// oublie de denoncer repart pour un an : c'est la fuite d'argent la plus banale d'un
/// etablissement, et le seul signal que ce module produit. La date limite et les jours restants
/// sont CALCULES a la lecture - une colonne « a denoncer » serait fausse le lendemain.
///
/// Le second point est que TERMINER n'est pas RESILIER : un contrat arrive a echeance n'est pas un
/// contrat rompu, et un fournisseur ne se juge pas pareil dans les deux cas.
/// </summary>
public sealed class SupplierContractTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Contrats-Fournisseurs-2026!";

    [Fact]
    public async Task Le_preavis_ne_court_que_sur_un_contrat_en_cours_a_reconduction_tacite()
    {
        using var client = await ClientAsync();
        var supplier = await SupplierAsync(client, "BLANCH");

        // Terme dans 20 jours, preavis de 60 : la date limite est DEJA passee.
        var tacit = await CreateAsync(
            client, supplier.Id, "C-TACITE",
            start: Today.AddDays(-300), end: Today.AddDays(20),
            renewal: ContractRenewal.Tacite, noticeDays: 60);

        // Un BROUILLON n'alerte sur rien : rien n'est encore engage.
        Assert.False(tacit.IsNoticeDue);

        var active = await Read<SupplierContractResponse>(
            await client.PostAsJsonAsync($"/api/v1/supplier-contracts/{tacit.Id}/activation", new { }));

        Assert.Equal(SupplierContractStatus.EnCours, active.Status);
        Assert.True(active.IsNoticeDue);
        Assert.Equal(Today.AddDays(20).AddDays(-60), active.NoticeDeadline);
        Assert.True(active.DaysToNotice < 0);

        // SANS reconduction tacite, il n'y a rien a denoncer : laisser courir le terme suffit.
        var plain = await CreateAsync(
            client, supplier.Id, "C-SIMPLE",
            start: Today.AddDays(-300), end: Today.AddDays(20),
            renewal: ContractRenewal.Aucune, noticeDays: 60);

        await Succeeds(await client.PostAsJsonAsync($"/api/v1/supplier-contracts/{plain.Id}/activation", new { }));

        var contracts = await Read<SupplierContractResponse[]>(await client.GetAsync("/api/v1/supplier-contracts"));
        var simple = contracts.Single(current => current.Reference == "C-SIMPLE");

        Assert.Null(simple.NoticeDeadline);
        Assert.False(simple.IsNoticeDue);
    }

    [Fact]
    public async Task Terminer_et_resilier_sont_deux_issues_distinctes()
    {
        using var client = await ClientAsync();
        var supplier = await SupplierAsync(client, "MAINT");

        var ended = await ActiveAsync(client, supplier.Id, "C-FIN");
        var terminated = await ActiveAsync(client, supplier.Id, "C-RUPT");

        // Le motif est obligatoire dans les deux cas : c'est ce qu'on relira avant de retravailler
        // un jour avec ce fournisseur.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/supplier-contracts/{ended.Id}/end",
                new CloseSupplierContractRequest(Today, "  "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var closed = await Read<SupplierContractResponse>(await client.PostAsJsonAsync(
            $"/api/v1/supplier-contracts/{ended.Id}/end",
            new CloseSupplierContractRequest(Today, "Arrivé à échéance, non reconduit."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(SupplierContractStatus.Termine, closed.Status);

        var broken = await Read<SupplierContractResponse>(await client.PostAsJsonAsync(
            $"/api/v1/supplier-contracts/{terminated.Id}/termination",
            new CloseSupplierContractRequest(Today, "Prestations non conformes à répétition."),
            RaqmiApiFactory.JsonOptions));

        // DEUX statuts differents : « termine » et « resilie » ne se lisent pas pareil.
        Assert.Equal(SupplierContractStatus.Resilie, broken.Status);
        Assert.Equal(Today, broken.TerminatedOn);

        // Les deux sortent de la liste courante sans etre effaces.
        var current = await Read<SupplierContractResponse[]>(await client.GetAsync("/api/v1/supplier-contracts"));
        Assert.DoesNotContain(current, one => one.Id == ended.Id || one.Id == terminated.Id);

        var all = await Read<SupplierContractResponse[]>(
            await client.GetAsync("/api/v1/supplier-contracts?includeClosed=true"));
        Assert.Contains(all, one => one.Id == ended.Id);
        Assert.Contains(all, one => one.Id == terminated.Id);

        // Et un contrat clos ne se referme pas une seconde fois.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/supplier-contracts/{ended.Id}/end",
                new CloseSupplierContractRequest(Today, "Encore."),
                RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task Un_preavis_plus_long_que_le_contrat_est_refuse_a_la_saisie()
    {
        using var client = await ClientAsync();
        var supplier = await SupplierAsync(client, "TELEC");

        // Contrat d'un mois avec 60 jours de preavis : il serait deja echu a la signature, et
        // afficherait une alerte le jour meme. C'est une saisie fautive, pas un cas limite.
        var impossible = await client.PostAsJsonAsync(
            "/api/v1/supplier-contracts",
            new CreateSupplierContractRequest(
                supplier.Id, "C-ABSURDE", "Contrat trop court",
                Today, Today.AddDays(30), ContractRenewal.Tacite, 60),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, impossible.StatusCode);

        // Une fin anterieure au debut aussi.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/v1/supplier-contracts",
                new CreateSupplierContractRequest(
                    supplier.Id, "C-INVERSE", "Dates inversées",
                    Today, Today.AddDays(-5), ContractRenewal.Aucune, 0),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Un fournisseur inconnu ne porte aucun contrat.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync(
                "/api/v1/supplier-contracts",
                new CreateSupplierContractRequest(
                    Guid.NewGuid(), "C-FANTOME", "Fournisseur inexistant",
                    Today, Today.AddYears(1), ContractRenewal.Aucune, 0),
                RaqmiApiFactory.JsonOptions)).StatusCode);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<SupplierResponse> SupplierAsync(HttpClient client, string code) =>
        Read<SupplierResponse>(client.PostAsJsonAsync(
            "/api/v1/purchasing/suppliers",
            new CreateSupplierRequest(code + Guid.NewGuid().ToString("N")[..6], "Fournisseur " + code, SupplierType.Company),
            RaqmiApiFactory.JsonOptions));

    private static Task<SupplierContractResponse> CreateAsync(
        HttpClient client,
        Guid supplierId,
        string reference,
        DateOnly start,
        DateOnly end,
        ContractRenewal renewal,
        int noticeDays) =>
        Read<SupplierContractResponse>(client.PostAsJsonAsync(
            "/api/v1/supplier-contracts",
            new CreateSupplierContractRequest(
                supplierId, reference, "Objet du contrat " + reference, start, end, renewal, noticeDays),
            RaqmiApiFactory.JsonOptions));

    private static async Task<SupplierContractResponse> ActiveAsync(HttpClient client, Guid supplierId, string reference)
    {
        var contract = await CreateAsync(
            client, supplierId, reference, Today.AddDays(-30), Today.AddYears(1), ContractRenewal.Aucune, 0);

        return await Read<SupplierContractResponse>(
            await client.PostAsJsonAsync($"/api/v1/supplier-contracts/{contract.Id}/activation", new { }));
    }

    private async Task<HttpClient> ClientAsync()
    {
        var name = "contrat" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private static async Task<T> Read<T>(Task<HttpResponseMessage> pending) => await Read<T>(await pending);

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    /// <summary>Le corps du refus est joint a l'echec : un 400 nu ne dit pas ce qui a ete refuse.</summary>
    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
