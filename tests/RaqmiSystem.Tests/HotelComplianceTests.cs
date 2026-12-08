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

        var line = Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);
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

        Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);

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
            Fiche(stay.Id, "Benali", "Karim", new DateOnly(1985, 4, 12), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-100", isPrimary: true),
            RaqmiApiFactory.JsonOptions));

        Assert.False(first.IsCancelled);
        Assert.Equal(0, first.AmendmentCount);

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            Fiche(stay.Id, "Benali", "Sarah", new DateOnly(1988, 9, 3), "Française",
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
            Fiche(stay.Id, "Inconnu", "Personne", new DateOnly(1990, 1, 1), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-300"),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, third.StatusCode);

        // Une fiche se RECTIFIE, et la rectification se compte.
        var amended = await Read<PoliceRecordResponse>(await client.PutAsJsonAsync(
            $"/api/v1/compliance/records/{first.Id}",
            new AmendPoliceRecordRequest(
                "Benali", "Karim", new DateOnly(1985, 4, 12), "Algérienne",
                IdentityDocumentKind.CarteIdentite, "ID-100-CORRIGE",
                BirthPlace: "Tizi Ouzou", Residence: "12 rue Didouche Mourad, Alger",
                ComingFrom: "Alger", GoingTo: "Oran"),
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

    [Fact]
    public async Task Une_fiche_sans_provenance_ni_destination_est_refusee()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var stay = await CheckedInStayAsync(client, unit, adults: 1, children: 0, nights: 1);

        // L'ANCIENNE SAISIE MINIMALE ne suffit plus : la fiche de police exige le lieu de
        // naissance, l'adresse habituelle, la provenance et la destination.
        var incomplete = await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            new CreatePoliceRecordRequest(
                stay.Id, "Benali", "Karim", new DateOnly(1985, 4, 12), "Marocaine",
                IdentityDocumentKind.CarteIdentite, "ID-100", IsPrimary: true),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);

        // Une piece ne se delivre pas avant la naissance de son titulaire.
        var issuedBeforeBirth = await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            Fiche(stay.Id, "Benali", "Karim", new DateOnly(1985, 4, 12), "Marocaine",
                IdentityDocumentKind.CarteIdentite, "ID-100", isPrimary: true) with
            {
                DocumentIssuedOn = new DateOnly(1980, 1, 1)
            },
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, issuedBeforeBirth.StatusCode);

        var complete = await Read<PoliceRecordResponse>(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            Fiche(stay.Id, "Benali", "Karim", new DateOnly(1985, 4, 12), "Marocaine",
                IdentityDocumentKind.CarteIdentite, "ID-100", isPrimary: true),
            RaqmiApiFactory.JsonOptions));

        Assert.True(complete.IsComplete);
        Assert.Equal("Oran", complete.GoingTo);
        Assert.Equal("Ingénieur", complete.Profession);
        Assert.Equal(new DateOnly(2019, 6, 1), complete.DocumentIssuedOn);
    }

    [Fact]
    public async Task Le_bareme_legal_applique_la_reduction_familiale_et_les_exonerations()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // Le bareme legal se lit avant de s'appliquer.
        var scale = await Read<LegalTouristTaxScaleResponse>(
            await client.GetAsync("/api/v1/compliance/tourist-tax/legal-scale"));

        Assert.Contains("266", scale.LegalReference);

        // 3 etoiles : 300 DA par personne et par nuit, reduction de 10 % par enfant.
        var tariff = await Read<TouristTaxTariffResponse>(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs/legal",
            new CreateLegalTouristTaxTariffRequest(unit, HotelClassification.TroisEtoiles),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(300m, tariff.AmountPerPersonPerNight);
        Assert.True(tariff.TaxesChildren);
        Assert.Equal(10, tariff.ChildReductionPercent);
        Assert.Equal(HotelClassification.TroisEtoiles, tariff.Classification);
        Assert.Equal(AlgerianTouristTaxScale.InForceSince, tariff.EffectiveFrom);

        // Un etablissement non classe n'a pas de tarif legal.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/v1/compliance/tourist-tax/tariffs/legal",
                new CreateLegalTouristTaxTariffRequest(await UnitAsync(), HotelClassification.NonClasse),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Deux adultes, deux enfants, deux nuits ; un adulte declare exonere sur sa fiche.
        var stay = await CheckedInStayAsync(client, unit, adults: 2, children: 2, nights: 2);

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            Fiche(stay.Id, "Haddad", "Amine", new DateOnly(1979, 2, 8), "Malienne",
                IdentityDocumentKind.CarteIdentite, "ID-777", isPrimary: true,
                exemption: "Mission officielle — ordre de mission n° 12/2026"),
            RaqmiApiFactory.JsonOptions));

        var assessment = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{stay.Id}", content: null));

        // 4 personnes redevables - 1 exoneree = 3 ; 3 x 2 nuits x 300 = 1 800 brut ;
        // reduction familiale 2 enfants x 10 % = 20 % ; 1 440 a percevoir.
        Assert.Equal(3, assessment.TaxablePersons);
        Assert.Equal(1, assessment.ExemptPersons);
        Assert.Equal(20, assessment.ReductionPercent);
        Assert.Equal(1_800m, assessment.GrossAmount);
        Assert.Equal(1_440m, assessment.Amount);
        Assert.False(assessment.IsAutomatic);

        var folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{stay.Id}/folio"));

        var line = Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);
        Assert.Equal(1_440m, line.Amount);
        Assert.Contains("réduction familiale 20 %", line.Label);
    }

    [Fact]
    public async Task La_taxe_se_pose_d_office_au_depart_et_une_seule_fois()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs/legal",
            new CreateLegalTouristTaxTariffRequest(unit, HotelClassification.QuatreEtoiles),
            RaqmiApiFactory.JsonOptions));

        // PREMIER CAS : personne n'a liquide la taxe, le depart la pose.
        var forgotten = await CheckedInStayAsync(client, unit, adults: 2, children: 1, nights: 1);

        await Succeeds(await client.PostAsync(
            $"/api/v1/lodging/reservations/{forgotten.Id}/prepare-check-out", content: null));

        var folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{forgotten.Id}/folio"));

        // 4 etoiles : 500 DA, enfants taxes, aucune reduction familiale. 3 x 1 x 500.
        var line = Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);
        Assert.Equal(1_500m, line.Amount);

        // Preparer le depart une seconde fois ne repose rien, et le geste manuel rend la meme
        // liquidation.
        await Succeeds(await client.PostAsync(
            $"/api/v1/lodging/reservations/{forgotten.Id}/prepare-check-out", content: null));

        var manual = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{forgotten.Id}", content: null));

        Assert.True(manual.IsAutomatic);

        folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{forgotten.Id}/folio"));

        Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);

        // SECOND CAS : la reception a deja liquide ; le depart n'ajoute rien. Une autre unite :
        // l'outil de sejour cree la grille par defaut de l'unite, qui n'en admet qu'une.
        var otherUnit = await UnitAsync();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs/legal",
            new CreateLegalTouristTaxTariffRequest(otherUnit, HotelClassification.QuatreEtoiles),
            RaqmiApiFactory.JsonOptions));

        var assessed = await CheckedInStayAsync(client, otherUnit, adults: 1, children: 0, nights: 1);

        var first = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{assessed.Id}", content: null));

        await Succeeds(await client.PostAsync(
            $"/api/v1/lodging/reservations/{assessed.Id}/prepare-check-out", content: null));

        folio = await Read<FolioResponse>(
            await client.GetAsync($"/api/v1/lodging/reservations/{assessed.Id}/folio"));

        var single = Assert.Single(folio.Charges, charge => charge.Kind == ChargeKind.Tax);
        Assert.Equal(first.Amount, single.Amount);

        var assessments = await Read<TouristTaxAssessmentResponse[]>(await client.GetAsync(
            $"/api/v1/compliance/tourist-tax/assessments?from={Today.AddDays(-1):yyyy-MM-dd}&to={Today.AddDays(5):yyyy-MM-dd}"));

        Assert.Single(assessments, row => row.ReservationId == assessed.Id);
        Assert.Contains(assessments, row => row.ReservationId == forgotten.Id && row.IsAutomatic);
    }

    [Fact]
    public async Task La_fiche_et_le_registre_s_impriment_sous_cle_propre()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();
        var stay = await CheckedInStayAsync(client, unit, adults: 1, children: 0, nights: 2);

        var record = await Read<PoliceRecordResponse>(await client.PostAsJsonAsync(
            "/api/v1/compliance/records",
            Fiche(stay.Id, "Mansouri", "Lina", new DateOnly(1992, 11, 30), "Tunisienne",
                IdentityDocumentKind.Passeport, "TN-4242", isPrimary: true),
            RaqmiApiFactory.JsonOptions));

        var form = await client.GetAsync($"/api/v1/compliance/records/{record.Id}/form");
        await Succeeds(form);
        Assert.Equal("application/pdf", form.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await form.Content.ReadAsByteArrayAsync())[..4]));

        var pdf = await client.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}/export?format=pdf");
        await Succeeds(pdf);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        var csv = await client.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}/export?format=csv");
        await Succeeds(csv);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Mansouri", text);
        Assert.Contains("Se rendant à", text);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}/export?format=xlsx")).StatusCode);

        // LA RECEPTION SANS LA CLE D'EXPORT ne fait pas sortir d'identites du poste.
        var name = "reception" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.Reception);
        using var reception = await factory.CreateAuthenticatedClientAsync(name, Password);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await reception.GetAsync($"/api/v1/compliance/records/{record.Id}/form")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await reception.GetAsync($"/api/v1/compliance/register/{unit}/{Today:yyyy-MM-dd}/export?format=csv")).StatusCode);
    }

    [Fact]
    public async Task La_declaration_recapitule_la_taxe_collectee_par_mois_de_depart()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        await Succeeds(await client.PostAsJsonAsync(
            "/api/v1/compliance/tourist-tax/tariffs/legal",
            new CreateLegalTouristTaxTariffRequest(unit, HotelClassification.DeuxEtoiles),
            RaqmiApiFactory.JsonOptions));

        // 2 etoiles : 200 DA, 10 % par enfant. 2 adultes + 1 enfant, 3 nuits : 1 800 brut, 1 620.
        var stay = await CheckedInStayAsync(client, unit, adults: 2, children: 1, nights: 3);

        var assessment = await Read<TouristTaxAssessmentResponse>(await client.PostAsync(
            $"/api/v1/compliance/tourist-tax/reservations/{stay.Id}", content: null));

        Assert.Equal(1_620m, assessment.Amount);

        var from = Today.AddDays(-1);
        var to = Today.AddDays(40);

        var declaration = await Read<TouristTaxDeclarationResponse>(await client.GetAsync(
            $"/api/v1/compliance/tourist-tax/declaration?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&hotelUnitCode={unit}"));

        var row = Assert.Single(declaration.Rows);
        var departure = assessment.DepartureDate;

        Assert.Equal(unit, row.HotelUnitCode);
        Assert.Equal(departure.Year, row.Year);
        Assert.Equal(departure.Month, row.Month);
        Assert.Equal(1, row.Stays);
        Assert.Equal(9, row.PersonNights);
        Assert.Equal(1_800m, row.GrossAmount);
        Assert.Equal(180m, row.ReductionAmount);
        Assert.Equal(1_620m, row.Amount);
        Assert.Equal(new DateOnly(departure.Year, departure.Month, 20).AddMonths(1), row.PaymentDueOn);
        Assert.Equal(1_620m, declaration.Amount);

        var export = await client.GetAsync(
            $"/api/v1/compliance/tourist-tax/declaration/export?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&hotelUnitCode={unit}");
        await Succeeds(export);
        Assert.Equal("text/csv", export.Content.Headers.ContentType?.MediaType);
        Assert.Contains("1620", (await export.Content.ReadAsStringAsync()).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty));

        // Une periode a l'envers ou de plus d'un an est refusee.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync(
                $"/api/v1/compliance/tourist-tax/declaration?from={to:yyyy-MM-dd}&to={from:yyyy-MM-dd}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync(
                $"/api/v1/compliance/tourist-tax/declaration?from={from.AddYears(-2):yyyy-MM-dd}&to={to:yyyy-MM-dd}")).StatusCode);
    }

    // ------------------------------------------------------------------ Outils

    /// <summary>Une fiche COMPLETE : tous les champs que la fiche de police exige.</summary>
    private static CreatePoliceRecordRequest Fiche(
        Guid reservationId,
        string lastName,
        string firstName,
        DateOnly birthDate,
        string nationality,
        IdentityDocumentKind kind,
        string number,
        bool isPrimary = false,
        string? exemption = null) =>
        new(
            reservationId, lastName, firstName, birthDate, nationality, kind, number,
            BirthPlace: "Tizi Ouzou",
            Residence: "12 rue Didouche Mourad, Alger",
            ComingFrom: "Alger",
            IsPrimary: isPrimary,
            GoingTo: "Oran",
            Profession: "Ingénieur",
            DocumentIssuedOn: new DateOnly(2019, 6, 1),
            DocumentIssuedPlace: "Daïra de Sidi M'Hamed",
            TaxExemptionReason: exemption);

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
