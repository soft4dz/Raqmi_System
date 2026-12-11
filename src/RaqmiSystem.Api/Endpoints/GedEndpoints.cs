using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Gestion documentaire (module 27).
///
/// LE SEUL ENDROIT DU PRODUIT OU UN FICHIER ENTRE. Jusqu'ici, tous les octets stockes etaient
/// PRODUITS par le serveur (la facture rendue) ; ici c'est un humain qui depose. Cela change trois
/// choses, et elles sont toutes ici :
///
///   1. TRANSPORT MULTIPART. Le corps n'est pas du JSON, et son plafond est porte a 50 Mo -
///      Kestrel s'arrete a 30 par defaut, et un depot de 40 Mo echouerait sans message lisible.
///   2. LE CUMUL DE DROITS. Joindre une piece a une anomalie exige la cle de la GED ET celle des
///      anomalies. Ca ne s'exprime pas dans RequireAuthorization - le type de l'objet arrive dans
///      le corps de la requete - donc c'est verifie ici, explicitement.
///   3. LE TYPE SERVI EST LE TYPE REEL. Un executable depose sous le nom « contrat.pdf » ne se
///      telecharge pas en application/pdf : l'entete dit ce que le fichier EST.
/// </summary>
internal static class GedEndpoints
{
    /// <summary>Plafond du corps d'une requete de depot. Doit rester egal a <c>DocumentVersion.MaxSizeBytes</c>.</summary>
    public const long MaxUploadBytes = DocumentVersion.MaxSizeBytes;

    public static RouteGroupBuilder MapGedEndpoints(this RouteGroupBuilder api)
    {
        // Groupe distinct de /documents (pieces EMISES) : deux natures de document, deux familles
        // de routes. Les confondre ferait esperer qu'une facture rendue se verse comme une piece.
        var group = api.MapGroup("/documents/library").WithTags("Gestion documentaire");

        group.MapGet("", async (
            string? text,
            DocumentCategory? category,
            DocumentSubjectType? subjectType,
            Guid? subjectId,
            bool? includeWithdrawn,
            bool? onlySealed,
            DateOnly? from,
            DateOnly? to,
            IGedService service,
            CancellationToken ct) =>
            (await service.SearchAsync(
                new DocumentSearchRequest(
                    text, category, subjectType, subjectId,
                    includeWithdrawn ?? false, onlySealed ?? false, from, to),
                ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentRead);

        group.MapGet("/subjects/{subjectType}/{subjectId:guid}", async (
            DocumentSubjectType subjectType,
            Guid subjectId,
            IGedService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            // LIRE LES PIECES D'UN OBJET EXIGE LE DROIT DE LIRE L'OBJET. Sans cela, la photo jointe
            // a une anomalie serait visible de quelqu'un qui n'a pas acces aux anomalies.
            if (Denied(http, subjectType, write: false) is { } refusal)
            {
                return refusal;
            }

            return (await service.GetForSubjectAsync(subjectType, subjectId, ct)).ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DocumentRead);

        group.MapGet("/{id:guid}", async (Guid id, IGedService service, CancellationToken ct) =>
            (await service.GetAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentRead);

        group.MapGet("/{id:guid}/versions", async (Guid id, IGedService service, CancellationToken ct) =>
            (await service.GetVersionsAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentRead);

        group.MapGet("/{id:guid}/content", async (
            Guid id,
            int? version,
            IGedService service,
            CancellationToken ct) =>
        {
            var result = await service.DownloadAsync(id, version, ct);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            var file = result.Value;

            // X-Document-Sha256 : meme entete que la chaine des pieces emises, pour que le client
            // verifie l'integrite de la meme facon des deux cotes.
            // X-Document-Safe-To-Open : le serveur dit si le poste a le droit d'OUVRIR le fichier
            // ou seulement de l'enregistrer. C'est le serveur qui tranche, parce que lui seul a lu
            // les octets - le client ne verrait que l'extension, choisie par celui qui a depose.
            return new DocumentFileResult(file);
        }).RequireAuthorization(PermissionCatalog.DocumentRead);

        group.MapPost("", async (
            HttpRequest request,
            IGedService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var form = await ReadFormAsync(request, ct);

            if (form.Error is { } problem)
            {
                return problem;
            }

            var subjectType = ParseEnum<DocumentSubjectType>(form.Values["subjectType"]);

            if (subjectType is { } linked && Denied(http, linked, write: true) is { } refusal)
            {
                return refusal;
            }

            var payload = new UploadDocumentRequest(
                form.Values["hotelUnitCode"],
                form.Values["title"] ?? form.FileName ?? string.Empty,
                ParseEnum<DocumentCategory>(form.Values["category"]) ?? DocumentCategory.Autre,
                form.FileName!,
                form.ContentType!,
                form.Content!,
                form.Values["tags"],
                subjectType,
                Guid.TryParse(form.Values["subjectId"], out var subjectId) ? subjectId : null,
                DateOnly.TryParse(form.Values["retentionUntil"], CultureInfo.InvariantCulture, out var until)
                    ? until
                    : null,
                form.Values["note"]);

            return (await service.UploadAsync(payload, http.ToOperationContext(), ct)).ToHttpResult();
        })
            .RequireAuthorization(PermissionCatalog.DocumentManage)
            .DisableAntiforgery();

        group.MapPost("/{id:guid}/versions", async (
            Guid id,
            HttpRequest request,
            IGedService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var form = await ReadFormAsync(request, ct);

            if (form.Error is { } problem)
            {
                return problem;
            }

            return (await service.AddVersionAsync(
                id,
                new AddDocumentVersionRequest(form.FileName!, form.ContentType!, form.Content!, form.Values["note"]),
                http.ToOperationContext(),
                ct)).ToHttpResult();
        })
            .RequireAuthorization(PermissionCatalog.DocumentManage)
            .DisableAntiforgery();

        group.MapPost("/{id:guid}/classification", async (
            Guid id, ReclassifyDocumentRequest body, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.ReclassifyAsync(id, body, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentManage);

        group.MapPost("/{id:guid}/checkout", async (
            Guid id, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.CheckOutAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentManage);

        group.MapPost("/{id:guid}/checkin", async (
            Guid id, CheckInDocumentRequest body, IGedService service, HttpContext http, CancellationToken ct) =>
        {
            // REPRENDRE LA PIECE DE QUELQU'UN D'AUTRE est un geste distinct, et il a sa propre cle.
            if (body.Force && !http.User.HasPermission(PermissionCatalog.DocumentForceCheckIn))
            {
                return Results.Problem(
                    "Reprendre une pièce réservée par quelqu'un d'autre demande le droit de libérer une réservation.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return (await service.CheckInAsync(id, body, http.ToOperationContext(), ct)).ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DocumentManage);

        group.MapPost("/{id:guid}/seal", async (
            Guid id, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.SealAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentSeal);

        group.MapPost("/{id:guid}/withdrawal", async (
            Guid id, WithdrawDocumentRequest body, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.WithdrawAsync(id, body, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentManage);

        group.MapPost("/{id:guid}/restoration", async (
            Guid id, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.RestoreAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentManage);

        group.MapPost("/{id:guid}/text-extraction", async (
            Guid id, int? version, IGedService service, HttpContext http, CancellationToken ct) =>
            (await service.ExtractTextAsync(id, version, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.DocumentManage);

        return api;
    }

    /// <summary>
    /// La cle du module cible exigee EN PLUS de celle de la GED.
    ///
    /// Ajouter un sujet, c'est un membre d'enumeration, un branchement dans le resolveur et une
    /// ligne ici. L'oublier ici serait le defaut le plus grave du module : la piece serait
    /// accessible a qui detient la seule cle documentaire.
    /// </summary>
    private static string PermissionFor(DocumentSubjectType type, bool write) => type switch
    {
        DocumentSubjectType.Anomaly => write ? PermissionCatalog.AnomalyManage : PermissionCatalog.AnomalyRead,
        DocumentSubjectType.Complaint => write ? PermissionCatalog.ComplaintManage : PermissionCatalog.ComplaintRead,
        DocumentSubjectType.SupplierContract => write
            ? PermissionCatalog.SupplierContractManage
            : PermissionCatalog.SupplierContractRead,
        DocumentSubjectType.Instruction => write
            ? PermissionCatalog.InstructionManage
            : PermissionCatalog.InstructionRead,
        DocumentSubjectType.RegulatoryText => write
            ? PermissionCatalog.RegulatoryManage
            : PermissionCatalog.RegulatoryRead,
        DocumentSubjectType.Employee => write
            ? PermissionCatalog.HrEmployeeManage
            : PermissionCatalog.HrEmployeeRead,

        // Joindre le scan demande la cle qui SAISIT la facture, pas celle qui l'approuve :
        // rattacher le papier fait partie de la saisie, et l'exiger de l'approbateur obligerait
        // a lui donner un droit d'ecriture dont il n'a pas besoin.
        DocumentSubjectType.SupplierInvoice => write
            ? PermissionCatalog.SupplierInvoiceManage
            : PermissionCatalog.SupplierInvoiceRead,

        // Un sujet ajoute a l'enumeration sans etre cable ici tombe sur une cle que PERSONNE n'a :
        // le geste est refuse jusqu'a ce que quelqu'un decide quelle cle le porte. L'inverse -
        // autoriser par defaut - ouvrirait un acces en oubliant une ligne.
        _ => "document.subject.unmapped"
    };

    private static IResult? Denied(HttpContext http, DocumentSubjectType type, bool write)
    {
        var key = PermissionFor(type, write);

        return http.User.HasPermission(key)
            ? null
            : Results.Problem(
                $"Cette pièce est rattachée à un objet dont l'accès demande la permission « {key} ».",
                statusCode: StatusCodes.Status403Forbidden);
    }

    private static TEnum? ParseEnum<TEnum>(string? value) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) ? parsed : null;

    /// <summary>
    /// Lit le formulaire multipart : un fichier, plus des champs texte.
    ///
    /// Les octets sont lus EN MEMOIRE, jusqu'a 50 Mo. C'est acceptable ici parce qu'ils finissent
    /// de toute facon dans une colonne de la base - le stockage en base a ete choisi avec
    /// l'exploitant - et qu'un flux vers PostgreSQL demanderait un large object, c'est-a-dire un
    /// second mecanisme de stockage a sauvegarder et a surveiller.
    /// </summary>
    private static async Task<FormPayload> ReadFormAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
        {
            return FormPayload.Failed(Results.Problem(
                "Le dépôt attend un formulaire multipart contenant un fichier.",
                statusCode: StatusCodes.Status415UnsupportedMediaType));
        }

        // LE PLAFOND EST LEVE POUR CETTE REQUETE SEULEMENT. Kestrel s'arrete a 30 Mo par defaut ;
        // le relever globalement ouvrirait 50 Mo a toutes les routes JSON du produit, qui n'en ont
        // aucun usage - et c'est de la surface offerte pour rien.
        var sizeLimit = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();

        if (sizeLimit is { IsReadOnly: false })
        {
            sizeLimit.MaxRequestBodySize = MaxUploadBytes;
        }

        var form = await request.ReadFormAsync(ct);
        var file = form.Files.Count > 0 ? form.Files[0] : null;

        if (file is null || file.Length == 0)
        {
            return FormPayload.Failed(Results.Problem(
                "Aucun fichier reçu.", statusCode: StatusCodes.Status400BadRequest));
        }

        if (file.Length > MaxUploadBytes)
        {
            return FormPayload.Failed(Results.Problem(
                $"Fichier de {file.Length / 1048576.0:N1} Mo : le plafond est de {MaxUploadBytes / 1048576} Mo.",
                statusCode: StatusCodes.Status413PayloadTooLarge));
        }

        using var buffer = new MemoryStream((int)file.Length);
        await using (var stream = file.OpenReadStream())
        {
            await stream.CopyToAsync(buffer, ct);
        }

        var values = form.Keys.ToDictionary(key => key, key => form[key].ToString(), StringComparer.OrdinalIgnoreCase);

        return new FormPayload(
            null,
            buffer.ToArray(),
            file.FileName,
            // Le type ANNONCE par le client. Le type reel est lu des octets, cote service.
            string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            new FormValues(values));
    }

    private sealed record FormPayload(
        IResult? Error, byte[]? Content, string? FileName, string? ContentType, FormValues Values)
    {
        public static FormPayload Failed(IResult error) => new(error, null, null, null, new FormValues([]));
    }

    private sealed class FormValues(Dictionary<string, string> values)
    {
        /// <summary>Champ du formulaire, ou null quand il est absent ou vide.</summary>
        public string? this[string key] =>
            values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    }
}

/// <summary>
/// Le fichier, avec ses deux entetes d'integrite.
///
/// Un resultat dedie plutot qu'un <c>Results.File</c> enveloppe : les entetes doivent etre poses
/// AVANT que le corps parte, et un enrobage pose apres coup arriverait trop tard sur une reponse
/// deja commencee.
/// </summary>
internal sealed class DocumentFileResult(DocumentDownload file) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.Headers["X-Document-Sha256"] = file.Sha256;
        httpContext.Response.Headers["X-Document-Safe-To-Open"] = file.SafeToOpen ? "true" : "false";

        return Results.File(file.Content, file.ContentType, file.FileName).ExecuteAsync(httpContext);
    }
}
