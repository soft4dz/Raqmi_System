using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.HumanResources;
using RaqmiSystem.Application.TimeClock;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.TimeClock;

namespace RaqmiSystem.Tests;

/// <summary>
/// Pointeuses et badgeuses, jouees en HTTP de bout en bout.
///
/// L'IDEMPOTENCE EST LA RAISON D'ETRE DU MODULE, ET C'EST CE QUE FIXE LE PREMIER TEST. Un fichier
/// de badgeuse se reimporte sans cesse - reseau coupe, operateur qui recommence, boitier qui
/// renvoie la journee entiere. Si le second import doublait les passages, il doublerait les
/// heures du mois, et la paie avec.
///
/// LE SECOND TEST FIXE CE QU'ON NE JETTE PAS. Badge inconnu, collaborateur suspendu : la ligne
/// est conservee AVEC son motif. La supprimer effacerait une presence reelle parce que le
/// referentiel RH avait du retard - et c'est precisement le cas que le rapprochement rejoue
/// repare.
/// </summary>
public sealed class TimeClockTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Pointeuses-Badges-2026!";

    [Fact]
    public async Task Reimporter_le_meme_fichier_n_ajoute_aucun_passage()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var position = await ReferenceDataAsync(client, "IMP");
        await EmployeeAsync(client, unit, position, "E001", "B-1001");

        var device = await DeviceAsync(client, unit, "PORTE1");
        var lines = new[]
        {
            new ClockingLine("B-1001", Stamp(8, 2), ClockingDirection.In),
            new ClockingLine("B-1001", Stamp(17, 5), ClockingDirection.Out)
        };

        var first = await Read<ClockingImportResponse>(await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(device.Code, "journee.csv", lines),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(2, first.TotalRows);
        Assert.Equal(2, first.MatchedRows);
        Assert.Equal(0, first.DuplicateRows);

        // LE MEME FICHIER, A NOUVEAU. Aucun passage de plus : le triplet (badgeuse, badge,
        // instant) identifie un passage et un seul.
        var again = await Read<ClockingImportResponse>(await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(device.Code, "journee.csv", lines),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(2, again.TotalRows);
        Assert.Equal(0, again.MatchedRows);
        Assert.Equal(2, again.DuplicateRows);

        // LA BADGEUSE EST DANS LE FILTRE, ET C'EST NECESSAIRE : les tests de cette classe
        // partagent une base, un administrateur voit toutes les unites, et une journee compte
        // aussi les passages des autres scenarios. Sans ce filtre, l'assertion mesurerait le
        // voisinage plutot que l'idempotence.
        var records = await Read<ClockingRecordResponse[]>(await client.GetAsync(
            $"/api/v1/timeclock/records?businessDate={Today:yyyy-MM-dd}&deviceCode={device.Code}"));

        Assert.Equal(2, records.Length);

        // Un doublon REPETE DANS LE MEME FICHIER est ecarte aussi : certains boitiers renvoient
        // deux fois la meme ligne dans un seul export.
        var repeated = await Read<ClockingImportResponse>(await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(
                device.Code,
                "double.csv",
                [
                    new ClockingLine("B-1001", Stamp(12, 0), ClockingDirection.Out),
                    new ClockingLine("B-1001", Stamp(12, 0), ClockingDirection.Out)
                ]),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(1, repeated.MatchedRows);
        Assert.Equal(1, repeated.DuplicateRows);
    }

    [Fact]
    public async Task Un_pointage_non_rattache_est_conserve_avec_son_motif_puis_rattrape()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var position = await ReferenceDataAsync(client, "REJ");

        var suspended = await EmployeeAsync(client, unit, position, "E010", "B-2002");
        await Succeeds(await client.PostAsync($"/api/v1/hr/employees/{suspended.Id}/suspend", content: null));

        var device = await DeviceAsync(client, unit, "PORTE2");

        var import = await Read<ClockingImportResponse>(await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(
                device.Code,
                "matin.csv",
                [
                    // Badge jamais declare en RH.
                    new ClockingLine("B-9999", Stamp(7, 55), ClockingDirection.In),
                    // Badge connu mais collaborateur suspendu.
                    new ClockingLine("B-2002", Stamp(8, 3), ClockingDirection.In)
                ]),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(2, import.RejectedRows);
        Assert.Equal(0, import.MatchedRows);

        // LES DEUX LIGNES EXISTENT, chacune avec SON motif : ce sont deux problemes differents et
        // ils ne se corrigent pas au meme endroit.
        var rejected = await Read<ClockingRecordResponse[]>(await client.GetAsync(
            $"/api/v1/timeclock/records?businessDate={Today:yyyy-MM-dd}&deviceCode={device.Code}&onlyRejected=true"));

        Assert.Equal(2, rejected.Length);
        Assert.Equal(ClockingRejection.UnknownBadge, rejected.Single(r => r.BadgeNumber == "B-9999").Rejection);
        Assert.Equal(ClockingRejection.InactiveEmployee, rejected.Single(r => r.BadgeNumber == "B-2002").Rejection);
        Assert.All(rejected, record => Assert.False(record.IsMatched));

        // Le badge manquant est cree en RH, puis le rapprochement est rejoue : c'est exactement
        // le geste de l'exploitant, et la presence reelle du 7 h 55 est recuperee.
        await EmployeeAsync(client, unit, position, "E011", "B-9999");

        var matched = await Read<int>(await client.PostAsJsonAsync(
            $"/api/v1/timeclock/records/{Today:yyyy-MM-dd}/reconcile", new { }));

        Assert.Equal(1, matched);

        var after = await Read<ClockingRecordResponse[]>(await client.GetAsync(
            $"/api/v1/timeclock/records?businessDate={Today:yyyy-MM-dd}&deviceCode={device.Code}"));

        var recovered = after.Single(record => record.BadgeNumber == "B-9999");
        Assert.True(recovered.IsMatched);
        Assert.Equal("E011", recovered.EmployeeNumber);
        Assert.Equal(ClockingRejection.None, recovered.Rejection);

        // Le collaborateur suspendu, lui, reste rejete : le rapprochement ne contourne pas le
        // referentiel RH, il le relit.
        Assert.False(after.Single(record => record.BadgeNumber == "B-2002").IsMatched);
    }

    [Fact]
    public async Task Une_badgeuse_inconnue_ou_un_lot_vide_sont_refuses()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var device = await DeviceAsync(client, unit, "PORTE3");

        // La badgeuse doit exister : accepter un code inconnu creerait des pointages orphelins
        // qu'aucun ecran ne montrerait.
        var unknown = await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest("FANTOME", "x.csv", [new ClockingLine("B-1", Stamp(9, 0), ClockingDirection.In)]),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var empty = await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(device.Code, "vide.csv", []),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        // Une badgeuse jamais alimentee est MUETTE : elle est peut-etre debranchee, et l'ecran
        // doit pouvoir le dire sans que personne ait a comparer des dates a la main.
        var devices = await Read<TimeClockDeviceResponse[]>(await client.GetAsync("/api/v1/timeclock/devices"));
        var idle = devices.Single(current => current.Code == device.Code);

        Assert.True(idle.IsSilent);
        Assert.Null(idle.LastImportAt);
    }

    [Fact]
    public async Task Un_passage_apres_minuit_a_Alger_compte_pour_la_journee_d_Alger()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var device = await DeviceAsync(client, unit, "NUIT1");

        // 23 h 30 UTC le 10 mars = 0 h 30 a Alger le 11 mars (UTC+1, sans heure d'ete). Prise en
        // UTC, la journee retombait sur le 10 : le releve du 11 perdait l'arrivee de l'equipe de nuit.
        var stampedAt = new DateTimeOffset(2026, 3, 10, 23, 30, 0, TimeSpan.Zero);

        await Read<ClockingImportResponse>(await client.PostAsJsonAsync(
            "/api/v1/timeclock/imports",
            new ImportClockingsRequest(device.Code, "nuit.csv", [new ClockingLine("B-7777", stampedAt, ClockingDirection.In)]),
            RaqmiApiFactory.JsonOptions));

        var algiersDay = await Read<ClockingRecordResponse[]>(await client.GetAsync(
            $"/api/v1/timeclock/records?businessDate=2026-03-11&deviceCode={device.Code}"));
        var utcDay = await Read<ClockingRecordResponse[]>(await client.GetAsync(
            $"/api/v1/timeclock/records?businessDate=2026-03-10&deviceCode={device.Code}"));

        var record = Assert.Single(algiersDay);
        Assert.Equal(new DateOnly(2026, 3, 11), record.BusinessDate);
        Assert.Equal(stampedAt, record.StampedAt);
        Assert.Empty(utcDay);
    }

    [Fact]
    public void Une_journee_sans_rapport_avec_l_instant_est_refusee()
    {
        // Le domaine ne connait pas le fuseau, mais il refuse une journee a plus d'un jour de la
        // date UTC : c'est forcement une date d'une autre provenance.
        var stampedAt = new DateTimeOffset(2026, 3, 10, 23, 30, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ClockingRecord(
            Guid.NewGuid(), "NUIT1", "U1", "B-7777", stampedAt, new DateOnly(2026, 3, 13), ClockingDirection.In));
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    /// <summary>Un instant du jour en UTC : la journee metier des pointages est celle de l'instant.</summary>
    private static DateTimeOffset Stamp(int hour, int minute) =>
        new(DateTime.SpecifyKind(Today.ToDateTime(new TimeOnly(hour, minute)), DateTimeKind.Utc));

    private static Task<TimeClockDeviceResponse> DeviceAsync(HttpClient client, string unit, string code) =>
        Read<TimeClockDeviceResponse>(client.PostAsJsonAsync(
            "/api/v1/timeclock/devices",
            new CreateTimeClockDeviceRequest(unit, code, "Badgeuse " + code, "Entrée du personnel"),
            RaqmiApiFactory.JsonOptions));

    /// <summary>
    /// Departement et poste : le referentiel minimal sans lequel aucun collaborateur n'existe.
    ///
    /// LES CODES SONT PROPRES A CHAQUE SCENARIO. Departements et postes sont un referentiel de
    /// GROUPE, pas d'unite : deux tests de cette classe qui reutiliseraient « RECEPTION » se
    /// marcheraient dessus sur la base partagee par la classe. Rend le code du poste cree.
    /// </summary>
    private static async Task<string> ReferenceDataAsync(HttpClient client, string suffix)
    {
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/hr/departments",
            new CreateDepartmentRequest("DEP" + suffix, "Réception " + suffix),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/hr/positions",
            new CreatePositionRequest("POS" + suffix, "Réceptionniste " + suffix, "DEP" + suffix, 20_000m),
            RaqmiApiFactory.JsonOptions));

        return "POS" + suffix;
    }

    private static Task<EmployeeResponse> EmployeeAsync(
        HttpClient client,
        string unit,
        string position,
        string number,
        string badge) =>
        Read<EmployeeResponse>(client.PostAsJsonAsync(
            "/api/v1/hr/employees",
            new CreateEmployeeRequest(
                number,
                "Prénom" + number,
                "Nom" + number,
                unit,
                position,
                new DateOnly(2026, 1, 1),
                Email: null,
                Phone: null,
                NationalIdentityNumber: null,
                SocialSecurityNumber: null,
                BankAccountNumber: null,
                BadgeId: badge,
                DependentChildren: 0),
            RaqmiApiFactory.JsonOptions));

    private async Task<HttpClient> ClientAsync()
    {
        var name = "pointeuse" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("T" + Guid.NewGuid().ToString("N")[..10], "Unité pointage");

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
