using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Application.Settings;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Alimentation comptable, jouee en HTTP de bout en bout.
///
/// CE QUE CES TESTS FIXENT EST LE CHAINON QUI MANQUAIT AU PRODUIT. Jusqu'ici aucun module n'ecrivait
/// en comptabilite : un exploitant qui facturait devait ressaisir l'ecriture a la main. Le premier
/// test suit une journee de facturation jusqu'a l'ecriture, et verifie qu'elle EQUILIBRE - un
/// brouillon desequilibre ne se comptabilise jamais et pourrit le journal des ventes.
///
/// LE DEUXIEME EST LE PLUS IMPORTANT DES TROIS : rejouer une centralisation ne doit pas compter le
/// chiffre d'affaires deux fois. C'est l'erreur qui ne se voit pas le jour meme.
///
/// LE TROISIEME FIXE LE REFUS. Un taux de TVA sans compte configure arrete tout et NOMME le compte
/// manquant : poster le chiffre d'affaires en oubliant sa TVA produirait une ecriture fausse ET
/// equilibree, la pire des deux.
/// </summary>
public sealed class AccountingFeedTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Alimentation-Comptable-2026!";

    // Comptes semes par /accounting/scf/seed, plus ceux que les tests ajoutent eux-memes.
    private const string CustomerAccount = "411000";
    private const string RevenueAccount = "706000";
    private const string Vat19Account = "445719";
    private const string Vat9Account = "445709";

    [Fact]
    public async Task Une_journee_de_factures_devient_une_ecriture_brouillon_equilibree()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "VEA");
        var date = new DateOnly(2026, 3, 10);

        // Deux factures, trois taux : 19 %, 9 % et exonere.
        await IssuedInvoiceAsync(client, unit, "CLI-A", date,
            [new InvoiceLineRequest("Restauration", 2m, 1_000m, 19m),
             new InvoiceLineRequest("Hébergement", 1m, 5_000m, 9m)]);

        await IssuedInvoiceAsync(client, unit, "CLI-B", date,
            [new InvoiceLineRequest("Prestation exonérée", 1m, 2_000m, 0m)]);

        await SaveSchemeAsync(client, unit);

        var preview = await Read<SalesCentralisationPreview>(
            await client.GetAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}/preview"));

        Assert.Empty(preview.Blocking);
        Assert.Equal(2, preview.InvoiceCount);
        Assert.Equal(9_000m, preview.TotalExclVat);

        // DEUX lignes de tiers - une par facture, pour pouvoir lettrer plus tard - puis une ligne
        // de produit par taux et une ligne de TVA par taux non nul.
        Assert.Equal(2, preview.Lines.Count(line => line.AccountCode == CustomerAccount));
        Assert.Equal(3, preview.Lines.Count(line => line.AccountCode == RevenueAccount));
        Assert.Single(preview.Lines, line => line.AccountCode == Vat19Account);
        Assert.Single(preview.Lines, line => line.AccountCode == Vat9Account);
        Assert.DoesNotContain(preview.Lines, line => line.AccountCode == "?");

        // L'APERCU EQUILIBRE, donc l'ecriture equilibrera : c'est le meme calcul.
        Assert.Equal(preview.Lines.Sum(line => line.Debit), preview.Lines.Sum(line => line.Credit));

        var run = await Read<SalesCentralisationResponse>(
            await client.PostAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}", content: null));

        Assert.Equal(2, run.InvoiceCount);
        Assert.Equal(preview.TotalInclVat, run.TotalInclVat);

        // L'ecriture existe VRAIMENT en comptabilite, et elle est en BROUILLON : rien n'entre au
        // livre sans qu'un humain la comptabilise.
        var entry = await Read<JournalEntryResponse>(
            await client.GetAsync($"/api/v1/accounting/entries/{run.JournalEntryId}"));

        Assert.Equal(EntryStatus.Draft, entry.Status);
        Assert.Equal(entry.TotalDebit, entry.TotalCredit);
        Assert.Equal(preview.TotalInclVat, entry.TotalDebit);
        Assert.Contains(unit, entry.Label);
    }

    [Fact]
    public async Task Rejouer_une_centralisation_ne_compte_pas_le_chiffre_d_affaires_deux_fois()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "VEB");
        var date = new DateOnly(2026, 4, 15);

        await IssuedInvoiceAsync(client, unit, "CLI-C", date,
            [new InvoiceLineRequest("Restauration", 1m, 3_000m, 19m)]);

        await SaveSchemeAsync(client, unit);

        var first = await Read<SalesCentralisationResponse>(
            await client.PostAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}", content: null));

        // LE MEME APPEL, A NOUVEAU. Meme centralisation, meme ecriture : rien de neuf.
        var again = await Read<SalesCentralisationResponse>(
            await client.PostAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}", content: null));

        Assert.Equal(first.Id, again.Id);
        Assert.Equal(first.JournalEntryId, again.JournalEntryId);

        var runs = await Read<SalesCentralisationResponse[]>(await client.GetAsync(
            $"/api/v1/accounting/feed/sales?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}"));

        Assert.Single(runs, row => row.HotelUnitCode == unit);

        // Et l'apercu le dit desormais : la journee est deja portee, le bouton doit s'eteindre.
        var preview = await Read<SalesCentralisationPreview>(
            await client.GetAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}/preview"));

        Assert.Equal(first.JournalEntryId, preview.AlreadyCentralisedEntryId);
        Assert.Contains(preview.Blocking, message => message.Contains("deja centralisee", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Un_taux_sans_compte_configure_arrete_tout_et_nomme_le_compte_manquant()
    {
        using var client = await ClientAsync();
        var unit = await SetupAsync(client, "VEC");
        var date = new DateOnly(2026, 5, 20);

        await IssuedInvoiceAsync(client, unit, "CLI-D", date,
            [new InvoiceLineRequest("Restauration", 1m, 1_000m, 19m)]);

        // Schema volontairement incomplet : le compte de TVA a 19 % manque.
        await Succeeds(await client.PutAsJsonAsync(
            "/api/v1/accounting/feed/schemes",
            new SaveSalesPostingSchemeRequest(
                "VE", CustomerAccount, unit, RevenueAccountVat19: RevenueAccount),
            RaqmiApiFactory.JsonOptions));

        var preview = await Read<SalesCentralisationPreview>(
            await client.GetAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}/preview"));

        // L'APERCU MONTRE QUAND MEME l'ecriture : c'est comme ca qu'on repare un schema.
        Assert.NotEmpty(preview.Lines);
        Assert.Contains(preview.Blocking, message => message.Contains("TVA collectee du taux 19", StringComparison.OrdinalIgnoreCase));

        var refused = await client.PostAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}", content: null);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("TVA", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Rien n'a ete ecrit : le refus est total, pas un demi-poste.
        var runs = await Read<SalesCentralisationResponse[]>(await client.GetAsync(
            $"/api/v1/accounting/feed/sales?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}"));

        Assert.DoesNotContain(runs, row => row.HotelUnitCode == unit);

        // Le schema complete, la meme journee passe.
        await SaveSchemeAsync(client, unit);

        var run = await Read<SalesCentralisationResponse>(
            await client.PostAsync($"/api/v1/accounting/feed/sales/{unit}/{date:yyyy-MM-dd}", content: null));

        Assert.Equal(1, run.InvoiceCount);
    }

    // ------------------------------------------------------------------ Outils

    /// <summary>
    /// Le decor minimal d'une ecriture : un exercice avec ses periodes, le plan de comptes SCF,
    /// les deux comptes de TVA que le seed ne porte pas, un journal des ventes et une unite.
    /// </summary>
    private async Task<string> SetupAsync(HttpClient client, string prefix)
    {
        var unit = await factory.CreateHotelUnitAsync(prefix + Guid.NewGuid().ToString("N")[..8], "Unité ventes");

        // Idempotent d'un test a l'autre : la classe partage sa base, l'exercice 2026 et le plan
        // n'ont a etre crees qu'une fois. Les conflits sont donc ignores, pas les autres refus.
        await Tolerate(client.PostAsJsonAsync(
            "/api/v1/accounting/fiscal-years",
            new CreateFiscalYearRequest("FY26", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
            RaqmiApiFactory.JsonOptions));

        await Tolerate(client.PostAsync("/api/v1/accounting/scf/seed", content: null));

        await Tolerate(client.PostAsJsonAsync(
            "/api/v1/accounting/accounts",
            new CreateChartAccountRequest(Vat19Account, "TVA collectée 19 %", AccountKind.Liability),
            RaqmiApiFactory.JsonOptions));

        await Tolerate(client.PostAsJsonAsync(
            "/api/v1/accounting/accounts",
            new CreateChartAccountRequest(Vat9Account, "TVA collectée 9 %", AccountKind.Liability),
            RaqmiApiFactory.JsonOptions));

        await Tolerate(client.PostAsJsonAsync(
            "/api/v1/accounting/journals",
            new CreateAccountingJournalRequest("VE", "Journal des ventes"),
            RaqmiApiFactory.JsonOptions));

        // L'identite legale de l'etablissement, sans laquelle AUCUNE facture ne s'emet : le
        // module de facturation refuse de figer « Etablissement non configure » dans un document
        // legal ET de bruler un rang de numerotation pour rien. C'est une regle du produit, pas
        // une contrainte de test.
        await Tolerate(client.PutAsJsonAsync(
            "/api/v1/settings",
            new UpdateApplicationSettingsRequest(
                CompanyName: "Hôtel Raqmi",
                DefaultVatRate: 19m,
                AuditRetentionDays: 365,
                CompanyNif: "000000000000000",
                CompanyRc: "00/00-0000000B00",
                CompanyAi: "00000000000",
                CompanyNis: "000000000000000",
                CompanyAddress: "1 rue du Port",
                CompanyCity: "Alger"),
            RaqmiApiFactory.JsonOptions));

        return unit;
    }

    private static Task SaveSchemeAsync(HttpClient client, string unit) =>
        Succeeds(client.PutAsJsonAsync(
            "/api/v1/accounting/feed/schemes",
            new SaveSalesPostingSchemeRequest(
                "VE",
                CustomerAccount,
                unit,
                RevenueAccountVat0: RevenueAccount,
                RevenueAccountVat9: RevenueAccount,
                RevenueAccountVat19: RevenueAccount,
                VatAccountVat9: Vat9Account,
                VatAccountVat19: Vat19Account),
            RaqmiApiFactory.JsonOptions));

    private static async Task IssuedInvoiceAsync(
        HttpClient client,
        string unit,
        string customerCode,
        DateOnly date,
        InvoiceLineRequest[] lines)
    {
        var code = customerCode + Guid.NewGuid().ToString("N")[..6];

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/billing/customers",
            new CreateCustomerRequest(code, "Client " + code, CustomerType.Company),
            RaqmiApiFactory.JsonOptions));

        var draft = await Read<InvoiceResponse>(await client.PostAsJsonAsync(
            "/api/v1/billing/invoices",
            new CreateInvoiceRequest(code, unit, date, lines),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsync($"/api/v1/billing/invoices/{draft.Id}/issue", content: null));
    }

    private async Task<HttpClient> ClientAsync()
    {
        var name = "compta" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    /// <summary>Un decor deja pose par un test voisin n'est pas un echec : seul un CONFLIT est tolere.</summary>
    private static async Task Tolerate(Task<HttpResponseMessage> pending)
    {
        var response = await pending;

        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }

        Assert.Fail($"Préparation du décor refusée ({(int)response.StatusCode}) : {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task Succeeds(Task<HttpResponseMessage> pending) => await Succeeds(await pending);

    /// <summary>Le corps du refus est joint a l'echec : un 400 nu ne dit pas ce qui a ete refuse.</summary>
    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
