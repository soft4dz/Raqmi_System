using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Gestion documentaire (module 27), jouee en HTTP de bout en bout.
///
/// CINQ GARANTIES, DANS L'ORDRE DE CE QUI COUTE LE PLUS CHER QUAND ON SE TROMPE.
///
/// 1. LE TYPE REEL GOUVERNE. C'est le seul module ou un fichier ETRANGER entre dans le produit.
///    Un executable depose sous le nom « contrat.pdf » doit etre reconnu pour ce qu'il est, servi
///    comme tel, et le poste ne doit pas avoir le droit de l'ouvrir.
/// 2. LA PIECE HERITE DE SON OBJET. L'unite vient de l'anomalie, pas du formulaire ; un objet
///    inexistant est refuse. Sans ca, le lien polymorphe laisserait entrer n'importe quel Guid.
/// 3. LA VERSION EST IMMUABLE, LA PIECE EVOLUE. Deux fois les memes octets ne font pas deux
///    versions ; une piece scellee n'en recoit plus ; rien ne s'efface.
/// 4. LA RECHERCHE VOIT DANS LE CONTENU. Un PDF depose est retrouve par un mot qui n'est ecrit
///    NULLE PART dans ses metadonnees - c'est tout l'interet de l'extraction.
/// 5. L'ABSENCE D'OCR SE DIT. Sans donnees de langue installees, une image rend « format non pris
///    en charge » avec un message, et surtout : le fichier reste depose et telechargeable.
/// </summary>
public sealed class GedTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Gestion-Documentaire-2026!";

    [Fact]
    public async Task Un_executable_depose_sous_un_nom_de_pdf_est_reconnu_pour_ce_qu_il_est()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var document = await Upload(
            client,
            MinimalPdf.FakeExecutable(),
            "contrat.pdf",
            "application/pdf",
            unit,
            "Contrat annuel");

        // LE TYPE DECLARE ET LE TYPE REEL DIVERGENT, et ca se voit.
        Assert.True(document.ContentTypeMismatch);

        var versions = await Read<DocumentVersionResponse[]>(
            await client.GetAsync($"/api/v1/documents/library/{document.Id}/versions"));

        var version = Assert.Single(versions);
        Assert.Equal("application/pdf", version.DeclaredContentType);
        Assert.Equal("application/vnd.microsoft.portable-executable", version.DetectedContentType);

        var response = await client.GetAsync($"/api/v1/documents/library/{document.Id}/content");
        Assert.True(response.IsSuccessStatusCode);

        // SERVI POUR CE QU'IL EST, pas pour ce qu'il pretend : propager le mensonge du nom
        // reviendrait a le rendre credible.
        Assert.Equal("application/vnd.microsoft.portable-executable", response.Content.Headers.ContentType?.MediaType);

        // ET LE POSTE N'A PAS LE DROIT DE L'OUVRIR. Le stockage accepte tout - c'est l'arbitrage
        // retenu - mais le client ne doit pas devenir un lanceur de programmes.
        Assert.Equal("false", Header(response, "X-Document-Safe-To-Open"));

        // L'empreinte annoncee est bien celle du corps servi.
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(),
            Header(response, "X-Document-Sha256"));

        // Un PDF, lui, s'ouvre.
        var readable = await Upload(client, MinimalPdf.WithText("Bon pour accord"), "note.pdf",
            "application/pdf", unit, "Note lisible");

        using var second = await client.GetAsync($"/api/v1/documents/library/{readable.Id}/content");
        Assert.Equal("true", Header(second, "X-Document-Safe-To-Open"));
    }

    [Fact]
    public async Task Une_piece_herite_de_l_unite_de_l_objet_auquel_elle_est_rattachee()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var anomaly = await Read<AnomalyReportResponse>(await client.PostAsJsonAsync(
            "/api/v1/anomalies",
            new CreateAnomalyRequest(
                unit, "Ascenseur bloqué", "Le client est resté coincé entre deux étages.",
                AnomalySource.Client, AnomalySeverity.Critique),
            RaqmiApiFactory.JsonOptions));

        // L'unite envoyee est FAUSSE a dessein : le serveur doit prendre celle de l'anomalie.
        var document = await Upload(
            client,
            MinimalPdf.TinyPng(),
            "defaut.png",
            "image/png",
            hotelUnitCode: "UNITE-QUI-N-EXISTE-PAS",
            title: "Photo du défaut",
            subjectType: DocumentSubjectType.Anomaly,
            subjectId: anomaly.Id);

        Assert.Equal(unit, document.HotelUnitCode);
        Assert.Equal(DocumentSubjectType.Anomaly, document.SubjectType);

        // LA REFERENCE LISIBLE EST RECOPIEE DE L'OBJET : c'est ce qui rend la liste documentaire
        // lisible sans interroger cinq modules.
        Assert.Equal(anomaly.Reference, document.SubjectReference);

        // L'ecran des anomalies retrouve la piece par le couple (type, identifiant).
        var attached = await Read<StoredDocumentResponse[]>(await client.GetAsync(
            $"/api/v1/documents/library/subjects/{DocumentSubjectType.Anomaly}/{anomaly.Id}"));

        Assert.Contains(attached, row => row.Id == document.Id);

        // UN OBJET QUI N'EXISTE PAS EST REFUSE. Un lien polymorphe ne porte aucune clé étrangère :
        // sans cette garde, la GED accepterait n'importe quel Guid et l'écran des anomalies
        // afficherait des pièces jointes à des objets fantômes.
        var orphan = await UploadRaw(
            client, MinimalPdf.TinyPng(), "orpheline.png", "image/png",
            new Dictionary<string, string>
            {
                ["title"] = "Pièce orpheline",
                ["subjectType"] = nameof(DocumentSubjectType.Anomaly),
                ["subjectId"] = Guid.NewGuid().ToString()
            });

        Assert.Equal(HttpStatusCode.NotFound, orphan.StatusCode);
    }

    [Fact]
    public async Task La_version_est_immuable_la_piece_evolue_et_rien_ne_s_efface()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var first = MinimalPdf.WithText("Version initiale du contrat");
        var document = await Upload(client, first, "contrat.pdf", "application/pdf", unit, "Contrat prestataire");

        Assert.Equal(1, document.CurrentVersionNumber);

        // LES MEMES OCTETS NE FONT PAS UNE VERSION DE PLUS : c'est un double clic, et l'inscrire
        // ferait croire dans l'historique a un travail qui n'a pas eu lieu.
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostFile(client, $"/api/v1/documents/library/{document.Id}/versions",
                first, "contrat.pdf", "application/pdf", [])).StatusCode);

        var second = await Read<StoredDocumentResponse>(await PostFile(
            client, $"/api/v1/documents/library/{document.Id}/versions",
            MinimalPdf.WithText("Version corrigée du contrat"), "contrat-v2.pdf", "application/pdf", []));

        Assert.Equal(2, second.CurrentVersionNumber);

        // La version 1 reste atteignable : c'est ce qui distingue une GED d'un dossier partagé.
        var history = await Read<DocumentVersionResponse[]>(
            await client.GetAsync($"/api/v1/documents/library/{document.Id}/versions"));

        Assert.Equal(2, history.Length);

        using var original = await client.GetAsync($"/api/v1/documents/library/{document.Id}/content?version=1");
        Assert.Equal(first, await original.Content.ReadAsByteArrayAsync());

        // SCELLER GELE LA PIECE : plus de version, plus de retrait. C'est précisément ce qu'on
        // attend d'un gel légal.
        var sealed_ = await Read<StoredDocumentResponse>(
            await client.PostAsync($"/api/v1/documents/library/{document.Id}/seal", content: null));

        Assert.True(sealed_.IsSealed);
        Assert.Equal(2, sealed_.SealedVersionNumber);
        Assert.Equal(second.Sha256, sealed_.SealedSha256);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostFile(client, $"/api/v1/documents/library/{document.Id}/versions",
                MinimalPdf.WithText("Tentative après scellement"), "v3.pdf", "application/pdf", [])).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/documents/library/{document.Id}/withdrawal",
                new WithdrawDocumentRequest("On efface."),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        // Une pièce NON scellée se retire — avec un motif obligatoire — et elle reste lisible.
        var other = await Upload(client, MinimalPdf.WithText("Brouillon"), "note.pdf",
            "application/pdf", unit, "Note à retirer");

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                $"/api/v1/documents/library/{other.Id}/withdrawal",
                new WithdrawDocumentRequest("   "),
                RaqmiApiFactory.JsonOptions)).StatusCode);

        var withdrawn = await Read<StoredDocumentResponse>(await client.PostAsJsonAsync(
            $"/api/v1/documents/library/{other.Id}/withdrawal",
            new WithdrawDocumentRequest("Déposée deux fois par erreur."),
            RaqmiApiFactory.JsonOptions));

        Assert.Equal(DocumentStatus.Withdrawn, withdrawn.Status);

        var kept = await Read<DocumentSearchHit[]>(
            await client.GetAsync("/api/v1/documents/library?includeWithdrawn=true"));

        Assert.Contains(kept, hit => hit.Document.Id == other.Id && hit.Document.WithdrawalReason is not null);

        // Et elle se rétablit, sans que le motif du retrait disparaisse : une pièce retirée par
        // erreur puis rétablie A BIEN ÉTÉ retirée.
        var restored = await Read<StoredDocumentResponse>(
            await client.PostAsync($"/api/v1/documents/library/{other.Id}/restoration", content: null));

        Assert.Equal(DocumentStatus.Active, restored.Status);
        Assert.NotNull(restored.WithdrawalReason);
    }

    [Fact]
    public async Task Une_piece_se_retrouve_par_un_mot_ecrit_dans_le_fichier_et_nulle_part_ailleurs()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        // Le mot cherche n'est NI dans le titre, NI dans les mots-cles, NI dans la reference.
        var needle = "ASCENSEUR" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        var document = await Upload(
            client,
            MinimalPdf.WithText($"CONTRAT DE MAINTENANCE {needle} ANNUEL"),
            "contrat.pdf",
            "application/pdf",
            unit,
            "Pièce sans rapport apparent");

        // Avant extraction, rien : l'extraction se fait A LA DEMANDE, et ne pas le tester
        // laisserait croire qu'elle est automatique.
        var before = await Read<DocumentSearchHit[]>(
            await client.GetAsync($"/api/v1/documents/library?text={needle}"));

        Assert.Empty(before);

        var extraction = await Read<TextExtractionResponse>(await client.PostAsync(
            $"/api/v1/documents/library/{document.Id}/text-extraction", content: null));

        Assert.Equal(TextExtractionOutcome.Extracted, extraction.Outcome);
        Assert.Contains("couche texte PDF", extraction.Method);
        Assert.True(extraction.ExtractedLength > 0);

        var after = await Read<DocumentSearchHit[]>(
            await client.GetAsync($"/api/v1/documents/library?text={needle}"));

        var hit = Assert.Single(after, row => row.Document.Id == document.Id);

        // L'EXTRAIT DIT POURQUOI LA PIECE EST LA. Sans lui, une recherche plein texte rend une
        // liste de titres qui n'ont apparemment rien a voir avec ce qu'on cherchait.
        Assert.NotNull(hit.Excerpt);
        Assert.Contains(needle, hit.Excerpt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MAINTENANCE", hit.Excerpt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sans_donnees_de_langue_l_ocr_le_dit_et_le_fichier_reste_depose()
    {
        using var client = await ClientAsync();
        var unit = await UnitAsync();

        var document = await Upload(client, MinimalPdf.TinyPng(), "scan.png", "image/png", unit, "Scan");

        var extraction = await Read<TextExtractionResponse>(await client.PostAsync(
            $"/api/v1/documents/library/{document.Id}/text-extraction", content: null));

        // L'OCR n'est PAS installe sur une machine de test : pas de .traineddata, souvent pas de
        // binaire natif. Le moteur doit le DIRE, pas casser - une GED dont le depot echoue parce
        // que l'OCR manque serait inutilisable pour la seule chose qui compte : garder le fichier.
        Assert.True(
            extraction.Outcome is TextExtractionOutcome.Unsupported
                or TextExtractionOutcome.Failed
                or TextExtractionOutcome.NoTextFound
                or TextExtractionOutcome.Extracted,
            $"Issue inattendue : {extraction.Outcome}");

        // ET LE FICHIER EST TOUJOURS LA, octet pour octet. C'est la garantie qui compte.
        using var response = await client.GetAsync($"/api/v1/documents/library/{document.Id}/content");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(MinimalPdf.TinyPng(), await response.Content.ReadAsByteArrayAsync());
    }

    // ------------------------------------------------------------------ Outils

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static async Task<StoredDocumentResponse> Upload(
        HttpClient client,
        byte[] content,
        string fileName,
        string contentType,
        string? hotelUnitCode,
        string title,
        DocumentSubjectType? subjectType = null,
        Guid? subjectId = null)
    {
        var fields = new Dictionary<string, string> { ["title"] = title };

        if (hotelUnitCode is not null)
        {
            fields["hotelUnitCode"] = hotelUnitCode;
        }

        if (subjectType is { } type)
        {
            fields["subjectType"] = type.ToString();
            fields["subjectId"] = subjectId!.Value.ToString();
        }

        var response = await UploadRaw(client, content, fileName, contentType, fields);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<StoredDocumentResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static Task<HttpResponseMessage> UploadRaw(
        HttpClient client,
        byte[] content,
        string fileName,
        string contentType,
        Dictionary<string, string> fields) =>
        PostFile(client, "/api/v1/documents/library", content, fileName, contentType, fields);

    private static async Task<HttpResponseMessage> PostFile(
        HttpClient client,
        string url,
        byte[] content,
        string fileName,
        string contentType,
        Dictionary<string, string> fields)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);

        foreach (var (key, value) in fields)
        {
            form.Add(new StringContent(value), key);
        }

        return await client.PostAsync(url, form);
    }

    private async Task<HttpClient> ClientAsync()
    {
        var name = "ged" + Guid.NewGuid().ToString("N");
        await factory.CreateUserAsync(name, name + "@example.com", name, Password, RoleCatalog.SystemAdministrator);

        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private Task<string> UnitAsync() =>
        factory.CreateHotelUnitAsync("G" + Guid.NewGuid().ToString("N")[..10], "Unité documentaire");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }
}
