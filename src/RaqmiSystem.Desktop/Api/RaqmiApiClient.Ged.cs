using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Gestion documentaire : appels du groupe /api/v1/documents/library.
///
/// LE SEUL ENDROIT DU CLIENT QUI ENVOIE AUTRE CHOSE QUE DU JSON. <c>SendAsync</c> serialise un
/// objet ; un depot de fichier passe en multipart, donc ce fichier construit sa requete lui-meme
/// et la confie a la meme politique de jeton - sans quoi un depot lance juste avant l'expiration
/// du jeton echouerait la ou tout le reste se rejoue tout seul.
/// </summary>
public sealed partial class RaqmiApiClient
{
    private const string LibraryPath = "/api/v1/documents/library";

    public Task<IReadOnlyList<DocumentSearchHit>> SearchDocumentsAsync(
        string url,
        string? text,
        DocumentCategory? category,
        bool includeWithdrawn,
        bool onlySealed)
    {
        var query = $"?includeWithdrawn={includeWithdrawn.ToString().ToLowerInvariant()}"
            + $"&onlySealed={onlySealed.ToString().ToLowerInvariant()}";

        if (!string.IsNullOrWhiteSpace(text))
        {
            query += "&text=" + Uri.EscapeDataString(text.Trim());
        }

        if (category is not null)
        {
            query += "&category=" + category;
        }

        return LibraryCall<IReadOnlyList<DocumentSearchHit>>(url, query);
    }

    public Task<IReadOnlyList<StoredDocumentResponse>> GetSubjectDocumentsAsync(
        string url, DocumentSubjectType subjectType, Guid subjectId) =>
        LibraryCall<IReadOnlyList<StoredDocumentResponse>>(url, $"/subjects/{subjectType}/{subjectId}");

    public Task<IReadOnlyList<DocumentVersionResponse>> GetDocumentVersionsAsync(string url, Guid documentId) =>
        LibraryCall<IReadOnlyList<DocumentVersionResponse>>(url, $"/{documentId}/versions");

    public Task<StoredDocumentResponse> ReclassifyDocumentAsync(
        string url, Guid documentId, ReclassifyDocumentRequest request) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/classification", request);

    public Task<StoredDocumentResponse> CheckOutDocumentAsync(string url, Guid documentId) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/checkout", new { });

    public Task<StoredDocumentResponse> CheckInDocumentAsync(string url, Guid documentId, bool force) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/checkin", new CheckInDocumentRequest(force));

    public Task<StoredDocumentResponse> SealDocumentAsync(string url, Guid documentId) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/seal", new { });

    public Task<StoredDocumentResponse> WithdrawDocumentAsync(string url, Guid documentId, string reason) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/withdrawal", new WithdrawDocumentRequest(reason));

    public Task<StoredDocumentResponse> RestoreDocumentAsync(string url, Guid documentId) =>
        LibraryCall<StoredDocumentResponse>(url, $"/{documentId}/restoration", new { });

    public Task<TextExtractionResponse> ExtractDocumentTextAsync(string url, Guid documentId, int? version = null) =>
        LibraryCall<TextExtractionResponse>(
            url,
            $"/{documentId}/text-extraction" + (version is null ? string.Empty : $"?version={version}"),
            new { });

    /// <summary>
    /// Telecharge une version. Rend l'empreinte annoncee ET le verdict d'ouverture du serveur :
    /// c'est LUI qui a lu les octets, le client ne verrait que l'extension.
    /// </summary>
    public async Task<DownloadedGedDocument> DownloadDocumentAsync(
        string url,
        Guid documentId,
        int? version = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        using var response = await SendAsync(
            url,
            HttpMethod.Get,
            $"{LibraryPath}/{documentId}/content" + (version is null ? string.Empty : $"?version={version}"),
            null,
            includeAuthorization: true,
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        return new DownloadedGedDocument(
            new DownloadedDocument(
                string.IsNullOrWhiteSpace(fileName) ? $"document-{documentId:N}" : fileName,
                response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
                content,
                Header(response, "X-Document-Sha256")),
            string.Equals(Header(response, "X-Document-Safe-To-Open"), "true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Depose une piece et sa premiere version.</summary>
    public Task<StoredDocumentResponse> UploadDocumentAsync(
        string url,
        string filePath,
        string title,
        DocumentCategory category,
        string? hotelUnitCode,
        string? tags,
        DocumentSubjectType? subjectType,
        Guid? subjectId,
        DateOnly? retentionUntil)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["title"] = title,
            ["category"] = category.ToString()
        };

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            fields["hotelUnitCode"] = hotelUnitCode;
        }

        if (!string.IsNullOrWhiteSpace(tags))
        {
            fields["tags"] = tags;
        }

        if (subjectType is { } type && subjectId is { } id)
        {
            fields["subjectType"] = type.ToString();
            fields["subjectId"] = id.ToString();
        }

        if (retentionUntil is { } until)
        {
            fields["retentionUntil"] = until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return PostFileAsync(url, LibraryPath, filePath, fields);
    }

    /// <summary>Verse une version de plus sur une piece existante.</summary>
    public Task<StoredDocumentResponse> AddDocumentVersionAsync(
        string url, Guid documentId, string filePath, string? note) =>
        PostFileAsync(
            url,
            $"{LibraryPath}/{documentId}/versions",
            filePath,
            string.IsNullOrWhiteSpace(note)
                ? []
                : new Dictionary<string, string>(StringComparer.Ordinal) { ["note"] = note });

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private async Task<T> LibraryCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            LibraryPath + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    /// <summary>
    /// Envoie un fichier en multipart.
    ///
    /// LE CONTENU EST RELU A CHAQUE TENTATIVE, et ce n'est pas du gaspillage : la politique de
    /// jeton peut REJOUER la requete apres un renouvellement, et un <c>HttpContent</c> deja
    /// consomme ne se renvoie pas. Reconstruire est le seul moyen que le rejeu fonctionne.
    /// </summary>
    private async Task<StoredDocumentResponse> PostFileAsync(
        string apiBaseUrl,
        string relativePath,
        string filePath,
        Dictionary<string, string> fields)
    {
        EnsureAuthenticated();

        var bytes = await File.ReadAllBytesAsync(filePath);

        if (bytes.Length > DocumentVersion.MaxSizeBytes)
        {
            throw new InvalidOperationException(
                $"Fichier de {bytes.Length / 1048576.0:N1} Mo : le plafond est de "
                + $"{DocumentVersion.MaxSizeBytes / 1048576} Mo.");
        }

        var fileName = Path.GetFileName(filePath);
        var uri = BuildUri(apiBaseUrl, relativePath);

        var response = await session.SendAuthenticatedAsync(
            BuildUri(apiBaseUrl, TokenRenewalPolicy.RefreshPath),
            () =>
            {
                var content = new MultipartFormDataContent();
                var file = new ByteArrayContent(bytes);

                // Le type ANNONCE, deduit de l'extension. Le serveur lira les octets pour savoir
                // ce que le fichier est reellement - c'est lui qui tranche, pas ce nom.
                file.Headers.ContentType = new MediaTypeHeaderValue(GuessContentType(fileName));
                content.Add(file, "file", fileName);

                foreach (var (key, value) in fields)
                {
                    content.Add(new StringContent(value), key);
                }

                return new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
            },
            CancellationToken.None);

        return await ReadResponseAsync<StoredDocumentResponse>(response, CancellationToken.None);
    }

    /// <summary>
    /// Type devine a partir de l'extension. VOLONTAIREMENT SOMMAIRE : ce n'est qu'une declaration,
    /// le serveur ne s'y fie pas. Une table exhaustive ici donnerait l'illusion d'une verification.
    /// </summary>
    private static string GuessContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".tif" or ".tiff" => "image/tiff",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            ".txt" or ".csv" or ".log" => "text/plain",
            ".rtf" => "application/rtf",
            ".zip" => "application/zip",
            _ => "application/octet-stream"
        };
}

/// <summary>
/// Une piece telechargee : le document et son integrite, plus le verdict d'ouverture du serveur.
///
/// <paramref name="SafeToOpen"/> vient du SERVEUR, jamais de l'extension : le stockage accepte
/// tous les formats, et remettre un executable au shell Windows reviendrait a l'executer.
/// </summary>
public sealed record DownloadedGedDocument(DownloadedDocument Document, bool SafeToOpen);
