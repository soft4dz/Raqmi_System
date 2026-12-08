using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.DataProtection;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Protection des donnees, jouee en HTTP de bout en bout.
///
/// LE TEST CENTRAL EST CELUI DE LA BASE LEGALE. Une fiche de police est traitee au titre d'une
/// OBLIGATION LEGALE : y attacher un consentement laisserait croire au client qu'un retrait
/// ferait cesser un traitement que la loi impose. Le module le dit et refuse de l'enregistrer -
/// c'est le seul endroit du produit ou une erreur de ce genre serait recopiee des milliers de
/// fois.
///
/// LES DEUX AUTRES REGLES SONT DES REGLES DE PREUVE. La duree de conservation est obligatoire -
/// c'est la question posee en controle - et un retrait DATE au lieu d'effacer : supprimer la
/// ligne rendrait l'etablissement incapable de prouver qu'il avait le droit de traiter la donnee
/// AVANT le retrait, exactement la periode sur laquelle on lui demandera des comptes.
/// </summary>
public sealed class DataProtectionTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Protection-Donnees-2026!";

    [Fact]
    public async Task Un_traitement_fonde_sur_la_loi_n_accepte_aucun_consentement()
    {
        using var client = await ClientAsync();

        var police = await ActivityAsync(client, "POLICE", ProcessingLegalBasis.LegalObligation);
        var newsletter = await ActivityAsync(client, "NEWS", ProcessingLegalBasis.Consent);

        Assert.False(police.RequiresConsent);
        Assert.True(newsletter.RequiresConsent);

        var refused = await client.PostAsJsonAsync(
            "/api/v1/data-protection/consents",
            new CreateConsentRequest("POLICE", "CLI-1", "Client Un", "Réception", Today),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        // LE REFUS EXPLIQUE : il nomme la base legale reelle et dit qu'un retrait ne ferait pas
        // cesser le traitement. Un « interdit » nu laisserait l'operateur chercher l'erreur.
        var message = await refused.Content.ReadAsStringAsync();
        Assert.Contains("obligation", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consentement", message, StringComparison.OrdinalIgnoreCase);

        // Le meme geste sur un traitement REELLEMENT fonde sur le consentement passe.
        var consent = await Read<ConsentRecordResponse>(await client.PostAsJsonAsync(
            "/api/v1/data-protection/consents",
            new CreateConsentRequest("NEWS", "CLI-1", "Client Un", "Formulaire d'inscription", Today),
            RaqmiApiFactory.JsonOptions));

        Assert.True(consent.IsActive);
        Assert.Equal("NEWS", consent.ActivityCode);
    }

    [Fact]
    public async Task La_duree_de_conservation_est_obligatoire_et_bornee()
    {
        using var client = await ClientAsync();

        // Zero mois n'est pas « pas de limite », c'est l'absence de decision : refuse.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateActivity(client, "RET0", 0)).StatusCode);

        // Et une duree absurde l'est aussi : 600 mois, c'est cinquante ans.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateActivity(client, "RET9", 900)).StatusCode);

        var activity = await Read<ProcessingActivityResponse>(await CreateActivity(client, "RET1", 36));
        Assert.Equal(36, activity.RetentionMonths);
    }

    [Fact]
    public async Task Un_retrait_date_le_consentement_sans_effacer_la_ligne()
    {
        using var client = await ClientAsync();
        await ActivityAsync(client, "PHOTO", ProcessingLegalBasis.Consent);

        var consent = await Read<ConsentRecordResponse>(await client.PostAsJsonAsync(
            "/api/v1/data-protection/consents",
            new CreateConsentRequest("PHOTO", "CLI-7", "Client Sept", "Fiche d'arrivée", Today.AddDays(-30)),
            RaqmiApiFactory.JsonOptions));

        // Deux consentements EN COURS pour la meme personne et le meme traitement n'ont pas de
        // sens : le second serait un doublon, pas un renouvellement.
        var duplicate = await client.PostAsJsonAsync(
            "/api/v1/data-protection/consents",
            new CreateConsentRequest("PHOTO", "CLI-7", "Client Sept", "Fiche d'arrivée", Today),
            RaqmiApiFactory.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        // Un retrait ANTERIEUR au recueil serait une date impossible.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/data-protection/consents/{consent.Id}/withdraw",
                new WithdrawConsentRequest(Today.AddDays(-60), "Erreur de saisie."),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var withdrawn = await Read<ConsentRecordResponse>(await client.PostAsJsonAsync(
            $"/api/v1/data-protection/consents/{consent.Id}/withdraw",
            new WithdrawConsentRequest(Today, "Demande du client par courriel."),
            RaqmiApiFactory.JsonOptions));

        Assert.False(withdrawn.IsActive);
        Assert.Equal(Today, withdrawn.WithdrawnOn);

        // LA LIGNE EXISTE TOUJOURS : elle prouve le droit exerce entre le recueil et le retrait.
        var all = await Read<ConsentRecordResponse[]>(
            await client.GetAsync("/api/v1/data-protection/consents?activityCode=PHOTO"));

        Assert.Contains(all, current => current.Id == consent.Id && current.WithdrawnOn == Today);

        // Elle sort en revanche des consentements EN VIGUEUR.
        var active = await Read<ConsentRecordResponse[]>(
            await client.GetAsync("/api/v1/data-protection/consents?activityCode=PHOTO&onlyActive=true"));

        Assert.DoesNotContain(active, current => current.Id == consent.Id);

        // Le retrait ne se rejoue pas : sa date ferait autorite et serait reecrite.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/data-protection/consents/{consent.Id}/withdraw",
                new WithdrawConsentRequest(Today, "Encore."),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Le traitement compte ses consentements retires a part de ceux en vigueur.
        var activities = await Read<ProcessingActivityResponse[]>(
            await client.GetAsync("/api/v1/data-protection/activities"));
        var photo = activities.Single(current => current.Code == "PHOTO");

        Assert.Equal(0, photo.ActiveConsents);
        Assert.Equal(1, photo.WithdrawnConsents);

        // Un traitement clos n'accueille plus de consentement, mais reste lisible : sa fiche est
        // la preuve de ce qui a ete fait tant qu'il etait exerce.
        await Succeeds(await client.PostAsJsonAsync(
            $"/api/v1/data-protection/activities/{photo.Id}/deactivate", new { }));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/v1/data-protection/consents",
                new CreateConsentRequest("PHOTO", "CLI-8", "Client Huit", "Fiche d'arrivée", Today),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var archived = await Read<ProcessingActivityResponse[]>(
            await client.GetAsync("/api/v1/data-protection/activities?includeInactive=true"));

        Assert.Contains(archived, current => current.Code == "PHOTO" && !current.IsActive);
    }

    // ------------------------------------------------------------------ Outils

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.Date);

    private static Task<ProcessingActivityResponse> ActivityAsync(
        HttpClient client,
        string code,
        ProcessingLegalBasis basis) =>
        Read<ProcessingActivityResponse>(client.PostAsJsonAsync(
            "/api/v1/data-protection/activities",
            new CreateProcessingActivityRequest(
                code,
                "Traitement " + code,
                "Finalité du traitement " + code,
                basis,
                "Identité, coordonnées",
                24,
                "Directeur d'exploitation"),
            RaqmiApiFactory.JsonOptions));

    private static Task<HttpResponseMessage> CreateActivity(HttpClient client, string code, int retentionMonths) =>
        client.PostAsJsonAsync(
            "/api/v1/data-protection/activities",
            new CreateProcessingActivityRequest(
                code,
                "Traitement " + code,
                "Finalité du traitement " + code,
                ProcessingLegalBasis.Contract,
                "Identité, coordonnées",
                retentionMonths,
                "Directeur d'exploitation"),
            RaqmiApiFactory.JsonOptions);

    private async Task<HttpClient> ClientAsync()
    {
        var name = "privacy" + Guid.NewGuid().ToString("N");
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
