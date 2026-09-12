using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Compliance;
using RaqmiSystem.Application.Lodging;
using RaqmiSystem.Application.Tariffs;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Lodging;

namespace RaqmiSystem.Tests;

/// <summary>
/// Conformite hoteliere, jouee en HTTP de bout en bout.
///
/// C'EST LE PREMIER MODULE DE CES LOTS QUI ECRIT DANS UN AUTRE, et le premier test suit la taxe
/// jusqu'a la NOTE DU CLIENT : elle ne vaut rien tant qu'elle n'y est pas. Le second fixe la garde
/// qui compte vraiment - la taxe ne se pose pas deux fois. Faire payer deux fois un client est la
/// faute la moins pardonnable du module, et c'est celle qui ne se voit pas le jour meme.
///
/// LE TROISIEME FIXE LE REGISTRE : on ne declare pas plus de voyageurs que le sejour n'en loge, et
/// une fiche ne s'efface pas - elle se rectifie ou s'annule avec un motif.
/// </summary>
public sealed class HotelComplianceTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Conformite-Hoteliere-2026!";

    [Fact]
    public async Task La_taxe_de_sejour_arrive_sur_la_note_du_client()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // 300 par personne et par nuit, enfants taxes. Deux adultes, un enfant, deux nuits.
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs",
            new CreateTouristTaxTariffRequest("Barème communal", 300m, true, Today.AddYears(-1), unit),
            RaqmiApiFactory.JsonOptions));

        var stay = await CheckedInStayAsync(client, unit, adults: 2, children: 1, nights: 2);

        var assessment = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{stay.Id}", content: null));

        // 3 personnes taxables x 2 nuits x 300 = 1 800.
        Assert.Equal(3, assessment.TaxablePersons);
        Assert.Equal(2, assessment.Nights);
        Assert.Equal(1_800m, assessment.Amount);

        // ELLE EST SUR LA NOTE, en nature Tax - la seule qui ne se remise pas.
        var folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{stay.Id}/folio"));

        var line = Assert.Single(folio.Charges.Where(charge => charge.Kind == ChargeKind.Tax));
        Assert.Equal(1_800m, line.Amount);
        Assert.Contains("Taxe de séjour", line.Label);
    }

    [Fact]
    public async Task La_taxe_ne_se_pose_jamais_deux_fois_sur_la_meme_note()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs",
            new CreateTouristTaxTariffRequest("Barème communal", 200m, false, Today.AddYears(-1), unit),
            RaqmiApiFactory.JsonOptions));

        var stay = await CheckedInStayAsync(client, unit, adults: 2, children: 2, nights: 3);

        var first = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{stay.Id}", content: null));

        // Les enfants NE SONT PAS taxes par ce bareme : 2 adultes seulement.
        Assert.Equal(2, first.TaxablePersons);
        Assert.Equal(1_200m, first.Amount);

        // LE MEME APPEL, A NOUVEAU. Meme liquidation, et surtout : une seule ligne sur la note.
        var again = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{stay.Id}", content: null));

        Assert.Equal(first.Id, again.Id);

        var folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{stay.Id}/folio"));

        Assert.Single(folio.Charges.Where(charge => charge.Kind == ChargeKind.Tax));

        // Un bareme qui chevauche la periode d'un autre rendrait le montant dependant de l'ordre
        // de lecture : refuse.
        var overlapping = await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs",
            new CreateTouristTaxTariffRequest("Barème concurrent", 500m, true, Today, unit),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
    }

    [Fact]
    public async Task Le_registre_ne_porte_pas_plus_de_voyageurs_que_le_sejour_n_en_loge()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var stay = await CheckedInStayAsync(client, unit, adults: 2, children: 0, nights: 1);

        var first = await Read<PoliceRecordResponse>(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            new CreatePoliceRecordRequest(
                stay.Id, "Benali", "Karim", new DateOnly(1985, 4, 12), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-100", IsPrimary: true),
            RaqmiApiFactory.JsonOptions));

        Assert.False(first.IsCancelled);
        Assert.Equal(0, first.AmendmentCount);

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            new CreatePoliceRecordRequest(
                stay.Id, "Benali", "Sarah", new DateOnly(1988, 9, 3), "Française",
                IdentityDocumentKind.Passeport, "PA-200"),
            RaqmiApiFactory.JsonOptions));

        var status = await Read<ReservationRegisterStatus[]>(
            await client.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}"));

        var line = Assert.Single(status, row => row.ReservationId == stay.Id);
        Assert.Equal(2, line.ExpectedRecords);
        Assert.Equal(2, line.HeldRecords);
        Assert.True(line.IsComplete);

        // LE SEJOUR LOGE DEUX PERSONNES : une troisieme fiche affirmerait que quelqu'un a dormi
        // la sans y etre.
        var third = await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            new CreatePoliceRecordRequest(
                stay.Id, "Inconnu", "Personne", new DateOnly(1990, 1, 1), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-300"),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, third.StatusCode);

        // Une fiche se RECTIFIE, et la rectification se compte.
        var amended = await Read<PoliceRecordResponse>(await client.PutAsJsonAsync(
            $"/api/v1/compliance/records/{first.Id}",
            new AmendPoliceRecordRequest(
                "Benali", "Karim", new DateOnly(1985, 4, 12), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-100-CORRIGE"),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal("ID-100-CORRIGE", amended.DocumentNumber);
        Assert.Equal(1, amended.AmendmentCount);
        Assert.NotNull(amended.AmendedAt);

        // Elle ne s'efface pas : elle s'annule avec un motif, et reste lisible.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/compliance/records/{first.Id}/cancellation",
                new CancelPoliceRecordRequest("  "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var cancelled = await Read<PoliceRecordResponse>(await client.PostAsJsonAsync(
            $"/api/v1/compliance/records/{first.Id}/cancellation",
            new CancelPoliceRecordRequest("Saisie en double, le client est parti avant l'arrivée."),
            RaqmiApiFactory.JsonOptions));

        Assert.True(cancelled.IsCancelled);

        var kept = await Read<PoliceRecordResponse[]>(
            await client.GetAsync($"/api/v1/compliance/reservations/{stay.Id}/records"));

        Assert.Contains(kept, record => record.Id == first.Id && record.IsCancelled);

        // Une fiche annulee ne remplit plus l'obligation : le registre redevient incomplet, et la
        // place se libere pour une nouvelle saisie.
        var after = await Read<ReservationRegisterStatus[]>(
            await client.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}?onlyIncomplete=true"));

        Assert.Contains(after, row => row.ReservationId == stay.Id && row.HeldRecords == 1);

        // Et la frequentation ne compte QUE les fiches vivantes.
        var frequency = await Read<NationalityFrequencyRow[]>(await client.GetAsync(
            $"/api/v1/compliance/frequency/nationalities?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"));

        Assert.DoesNotContain(frequency, row => row.Nationality == "Algérienne");
        Assert.Contains(frequency, row => row.Nationality == "Française");
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    /// <summary>Un sejour REELLEMENT arrive : c'est la seule situation ou le module travaille.</summary>
    private static async Task<ReservationResponse> CheckedInStayAsync(
        HttpClient client,
        string unit,
        int adults,
        int children,
        int nights)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/lodging/room-types",
            new CreateRoomTypeRequest(unit, "STD" + suffix, "Standard", 4),
            RaqmiApiFactory.JsonOptions));

        var room = await Read<RoomResponse>(await client.PostAsJsonAsync(
            "/api/v1/lodging/rooms",
            new CreateRoomRequest(unit, "R" + suffix, "STD" + suffix),
            RaqmiApiFactory.JsonOptions));

        // Un hotel qui n'a pas de grille tarifaire par defaut ne peut rien vendre : le PMS refuse
        // de resoudre le prix de la nuit. Ce n'est pas une contrainte de test, c'est une regle du
        // produit - et la taxe de sejour se pose SUR une note qui doit d'abord exister.
        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/tariffs/plans",
            new CreateRatePlanRequest("PLAN" + suffix, "Grille " + suffix, unit, true),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/tariffs/plans/PLAN{suffix}/periods",
            new CreateRatePeriodRequest("STD" + suffix, Today.AddYears(-1), Today.AddYears(1), 5_000m),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/billing/customers",
            new CreateCustomerRequest("CLI" + suffix, "Client " + suffix, CustomerType.Individual),
            RaqmiApiFactory.JsonOptions));

        var reservation = await Read<ReservationResponse>(await client.PostAsJsonAsync(
            "/api/v1/lodging/reservations",
            new CreateReservationRequest(
                unit, room.Id, "CLI" + suffix, Today, Today.AddDays(nights),
                GuestCount: adults + children, Adults: adults, Children: children),
            RaqmiApiFactory.JsonOptions));

        await Succeeds(await client.PostAsync(
            $"/api/v1/lodging/reservations/{reservation.Id}/check-in", content: null));

        return reservation;
    }

    private async Task<HttpClient> ClientAsync()
    {
        var name = "conformite" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("C" + Guid.NewGuid().ToString("N")[..10], "Unité conformité");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    /// <summary>Le corps du refus est joint a l'echec : un 400 nu ne dit pas ce qui a ete refuse.</summary>
    private static async Task Succeeds(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
}
