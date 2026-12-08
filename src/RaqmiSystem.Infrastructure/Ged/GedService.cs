using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Ged;

/// <summary>
/// Gestion documentaire (module 27).
///
/// TROIS REGLES GOUVERNENT CE SERVICE.
///
/// 1. LES OCTETS NE SORTENT QUE POUR ETRE SERVIS. Aucune requete de liste, de recherche ou
///    d'historique ne materialise <see cref="DocumentContent"/> : seul
///    <see cref="DownloadAsync"/> le charge. Avec un plafond a 50 Mo par fichier, une seule
///    requete distraite suffirait a tirer des centaines de megaoctets pour afficher des dates.
///
/// 2. L'UNITE VIENT DE L'OBJET RATTACHE, JAMAIS DU FORMULAIRE. Une piece jointe a une anomalie
///    d'ALGER ne peut pas se ranger dans ORAN. Quand il n'y a pas d'objet, l'unite est celle que
///    l'operateur donne - et le perimetre de son jeton la borne.
///
/// 3. RIEN NE S'EFFACE. Retirer marque et date, la piece et ses versions restent. C'est la regle
///    de tout le produit, et elle vaut doublement ici : effacer une piece, c'est effacer la preuve
///    qu'elle a existe.
/// </summary>
public sealed class GedService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IDocumentSubjectResolver subjects,
    IEnumerable<IDocumentTextExtractor> extractors,
    IAuditLogWriter audit) : IGedService
{
    private const string Entity = "document";

    /// <summary>Ce qu'on rend autour du terme trouve, de part et d'autre.</summary>
    private const int ExcerptRadius = 90;

    /// <summary>
    /// Les pieces visibles. Une piece de PORTEE GROUPE (unite nulle) est visible de tous : c'est
    /// la convention deja tenue par les contrats fournisseurs et les instructions de direction.
    /// </summary>
    private IQueryable<StoredDocument> Documents() => currentScope.Scope.IsGlobal
        ? db.Set<StoredDocument>()
        : db.Set<StoredDocument>().Where(document =>
            document.HotelUnitCode == null
            || currentScope.Scope.AllowedUnitCodes.Contains(document.HotelUnitCode));

    public async Task<ApplicationResult<IReadOnlyList<DocumentSearchHit>>> SearchAsync(
        DocumentSearchRequest request,
        CancellationToken ct)
    {
        var query = Documents().AsNoTracking();

        if (!request.IncludeWithdrawn)
        {
            query = query.Where(document => document.Status == DocumentStatus.Active);
        }

        if (request.OnlySealed)
        {
            query = query.Where(document => document.IsSealed);
        }

        if (request.Category is { } category)
        {
            query = query.Where(document => document.Category == category);
        }

        if (request.SubjectType is { } subjectType)
        {
            query = query.Where(document => document.SubjectType == subjectType);
        }

        if (request.SubjectId is { } subjectId)
        {
            query = query.Where(document => document.SubjectId == subjectId);
        }

        if (request.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(document => document.DepositedAt >= start);
        }

        if (request.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(document => document.DepositedAt < end);
        }

        var needle = request.Text?.Trim();
        var byContent = new HashSet<Guid>();

        if (!string.IsNullOrEmpty(needle))
        {
            var pattern = "%" + Escape(needle) + "%";

            // LA RECHERCHE PLEIN TEXTE PASSE PAR UNE SOUS-REQUETE SUR LES IDENTIFIANTS, jamais par
            // une jointure qui ramenerait les lignes de contenu : la colonne voisine du texte
            // extrait porte les octets du fichier.
            var matchedVersions = await db.Set<DocumentContent>().AsNoTracking()
                .Where(content => content.ExtractedText != null
                    && EF.Functions.Like(content.ExtractedText, pattern, "\\"))
                .Select(content => content.DocumentVersionId)
                .ToListAsync(ct);

            if (matchedVersions.Count > 0)
            {
                byContent = (await db.Set<DocumentVersion>().AsNoTracking()
                        .Where(version => matchedVersions.Contains(version.Id))
                        .Select(version => version.DocumentId)
                        .Distinct()
                        .ToListAsync(ct))
                    .ToHashSet();
            }

            query = query.Where(document =>
                EF.Functions.Like(document.Title, pattern, "\\")
                || EF.Functions.Like(document.Reference, pattern, "\\")
                || (document.Tags != null && EF.Functions.Like(document.Tags, pattern, "\\"))
                || (document.SubjectReference != null && EF.Functions.Like(document.SubjectReference, pattern, "\\"))
                || byContent.Contains(document.Id));
        }

        var documents = await query
            .OrderByDescending(document => document.DepositedAt)
            .Take(300)
            .ToListAsync(ct);

        var versions = await CurrentVersionsAsync(documents, ct);
        var states = await ExtractionStateAsync(
            versions.Values.Select(version => version.Id).ToList(), ct);
        var hits = new List<DocumentSearchHit>(documents.Count);

        foreach (var document in documents)
        {
            versions.TryGetValue(document.Id, out var version);

            string? excerpt = null;

            // L'EXTRAIT N'EST CHARGE QUE POUR LES PIECES TROUVEES PAR LEUR CONTENU. Sans lui, une
            // recherche plein texte rend une liste de titres dont on ne sait pas pourquoi ils sont
            // la ; le charger pour toutes lirait le texte de pieces trouvees par leur titre.
            if (needle is not null && version is not null && byContent.Contains(document.Id))
            {
                var text = await db.Set<DocumentContent>().AsNoTracking()
                    .Where(content => content.DocumentVersionId == version.Id)
                    .Select(content => content.ExtractedText)
                    .SingleOrDefaultAsync(ct);

                excerpt = Excerpt(text, needle);
            }

            hits.Add(new DocumentSearchHit(
                Map(document, version, version is null ? null : states.GetValueOrDefault(version.Id)),
                excerpt));
        }

        return ApplicationResult<IReadOnlyList<DocumentSearchHit>>.Success(hits);
    }

    public async Task<ApplicationResult<IReadOnlyList<StoredDocumentResponse>>> GetForSubjectAsync(
        DocumentSubjectType subjectType,
        Guid subjectId,
        CancellationToken ct)
    {
        var documents = await Documents().AsNoTracking()
            .Where(document => document.SubjectType == subjectType && document.SubjectId == subjectId)
            .OrderByDescending(document => document.DepositedAt)
            .Take(200)
            .ToListAsync(ct);

        var versions = await CurrentVersionsAsync(documents, ct);
        var states = await ExtractionStateAsync(
            versions.Values.Select(version => version.Id).ToList(), ct);

        return ApplicationResult<IReadOnlyList<StoredDocumentResponse>>.Success(
            documents.Select(document =>
            {
                var version = Current(versions, document);

                return Map(document, version, version is null ? null : states.GetValueOrDefault(version.Id));
            }).ToList());
    }

    public async Task<ApplicationResult<StoredDocumentResponse>> GetAsync(Guid documentId, CancellationToken ct)
    {
        var document = await Documents().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == documentId, ct);

        if (document is null)
        {
            return ApplicationResult<StoredDocumentResponse>.NotFound("Pièce inaccessible.");
        }

        return ApplicationResult<StoredDocumentResponse>.Success(await MapWithStateAsync(document, ct));
    }

    public async Task<ApplicationResult<IReadOnlyList<DocumentVersionResponse>>> GetVersionsAsync(
        Guid documentId,
        CancellationToken ct)
    {
        if (!await Documents().AnyAsync(document => document.Id == documentId, ct))
        {
            return ApplicationResult<IReadOnlyList<DocumentVersionResponse>>.NotFound("Pièce inaccessible.");
        }

        var versions = await db.Set<DocumentVersion>().AsNoTracking()
            .Where(version => version.DocumentId == documentId)
            .OrderByDescending(version => version.VersionNumber)
            .ToListAsync(ct);

        var extraction = await ExtractionStateAsync(versions.Select(version => version.Id).ToList(), ct);

        return ApplicationResult<IReadOnlyList<DocumentVersionResponse>>.Success(
            versions.Select(version => Map(version, extraction.GetValueOrDefault(version.Id))).ToList());
    }

    public async Task<ApplicationResult<StoredDocumentResponse>> UploadAsync(
        UploadDocumentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (request.Content is not { Length: > 0 })
        {
            return ApplicationResult<StoredDocumentResponse>.Validation("Aucun fichier reçu.");
        }

        string? unit;
        string? subjectReference = null;

        if (request.SubjectType is { } subjectType && request.SubjectId is { } subjectId)
        {
            var subject = await subjects.ResolveAsync(subjectType, subjectId, ct);

            if (subject is null)
            {
                return ApplicationResult<StoredDocumentResponse>.NotFound(
                    "L'objet auquel cette pièce doit être rattachée est introuvable ou hors de votre périmètre.");
            }

            // L'UNITE VIENT DE L'OBJET, et celle du formulaire est ignoree - pas refusee : la
            // refuser obligerait l'ecran a la deviner avant de l'envoyer, alors que le serveur la
            // connait.
            unit = subject.HotelUnitCode;
            subjectReference = subject.Reference;
        }
        else
        {
            unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

            if (!string.IsNullOrEmpty(unit))
            {
                if (!currentScope.Scope.Allows(unit)
                    || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
                {
                    return ApplicationResult<StoredDocumentResponse>.NotFound("Unité inaccessible.");
                }
            }
            else
            {
                unit = null;

                // Une piece de portee groupe deposee par quelqu'un qui ne voit qu'une unite serait
                // visible de tout le groupe : c'est une decision de direction, pas de comptoir.
                if (!currentScope.Scope.IsGlobal)
                {
                    return ApplicationResult<StoredDocumentResponse>.Validation(
                        "Indiquez l'unité : seul un périmètre groupe peut déposer une pièce visible de tous.");
                }
            }
        }

        var detected = FileSignatures.Detect(request.Content);
        var sha = Fingerprint(request.Content);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var reference = await NextReferenceAsync(ct);
            var now = DateTimeOffset.UtcNow;

            StoredDocument document;
            DocumentVersion version;

            try
            {
                document = new StoredDocument(
                    unit,
                    reference,
                    request.Title,
                    request.Category,
                    request.Tags,
                    request.SubjectType,
                    request.SubjectId,
                    subjectReference,
                    request.RetentionUntil,
                    now,
                    actor.UserName);

                version = document.AddVersion(
                    request.FileName,
                    request.ContentType,
                    detected,
                    request.Content.LongLength,
                    sha,
                    request.Note,
                    now,
                    actor.UserName);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                return ApplicationResult<StoredDocumentResponse>.Validation(exception.Message);
            }

            document.MarkCreated(actor.UserName, now);
            db.Add(document);
            db.Add(version);
            db.Add(new DocumentContent(version.Id, request.Content));

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "document.deposited", Entity,
                    document.Id.ToString(), actor.IpAddress, document.Reference),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<StoredDocumentResponse>.Success(Map(document, version));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<StoredDocumentResponse>.Conflict(
                "Un autre poste vient de déposer une pièce au même instant : rien n'a été enregistré. Réessayez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<StoredDocumentResponse>.Conflict(
                "Un autre poste a écrit au même instant : rien n'a été enregistré. Réessayez.");
        }
    }

    public async Task<ApplicationResult<StoredDocumentResponse>> AddVersionAsync(
        Guid documentId,
        AddDocumentVersionRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (request.Content is not { Length: > 0 })
        {
            return ApplicationResult<StoredDocumentResponse>.Validation("Aucun fichier reçu.");
        }

        var document = await Documents().SingleOrDefaultAsync(current => current.Id == documentId, ct);

        if (document is null)
        {
            return ApplicationResult<StoredDocumentResponse>.NotFound("Pièce inaccessible.");
        }

        var sha = Fingerprint(request.Content);

        // MEMES OCTETS QUE LA VERSION COURANTE : on refuse. Une version identique a la precedente
        // n'est pas une correction, c'est un double clic - et elle ferait croire, dans
        // l'historique, a un travail qui n'a pas eu lieu.
        var currentVersion = await CurrentVersionAsync(document, ct);

        if (currentVersion is not null && string.Equals(currentVersion.Sha256, sha, StringComparison.Ordinal))
        {
            return ApplicationResult<StoredDocumentResponse>.Conflict(
                $"Ce fichier est identique à la version {currentVersion.VersionNumber} : rien n'a été versé.");
        }

        var detected = FileSignatures.Detect(request.Content);
        var now = DateTimeOffset.UtcNow;
        DocumentVersion version;

        try
        {
            version = document.AddVersion(
                request.FileName,
                request.ContentType,
                detected,
                request.Content.LongLength,
                sha,
                request.Note,
                now,
                actor.UserName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<StoredDocumentResponse>.Validation(exception.Message);
        }

        document.MarkUpdated(actor.UserName, now);
        db.Add(version);
        db.Add(new DocumentContent(version.Id, request.Content));

        await SaveAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "document.version_added", Entity,
                document.Id.ToString(), actor.IpAddress,
                $"{document.Reference} v{version.VersionNumber}"),
            ct);

        return ApplicationResult<StoredDocumentResponse>.Success(Map(document, version));
    }

    public async Task<ApplicationResult<DocumentDownload>> DownloadAsync(
        Guid documentId,
        int? versionNumber,
        CancellationToken ct)
    {
        var document = await Documents().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == documentId, ct);

        if (document is null)
        {
            return ApplicationResult<DocumentDownload>.NotFound("Pièce inaccessible.");
        }

        var wanted = versionNumber ?? document.CurrentVersionNumber;

        var version = await db.Set<DocumentVersion>().AsNoTracking()
            .SingleOrDefaultAsync(current => current.DocumentId == documentId && current.VersionNumber == wanted, ct);

        if (version is null)
        {
            return ApplicationResult<DocumentDownload>.NotFound(
                document.IsEmpty ? "Cette pièce ne contient aucun fichier." : $"Version {wanted} introuvable.");
        }

        var content = await db.Set<DocumentContent>().AsNoTracking()
            .SingleOrDefaultAsync(current => current.DocumentVersionId == version.Id, ct);

        if (content is null)
        {
            return ApplicationResult<DocumentDownload>.NotFound("Le contenu de cette version est introuvable.");
        }

        // LE TYPE SERVI EST LE TYPE REEL, jamais celui declare au depot : servir un executable en
        // « application/pdf » parce que son nom finit par .pdf reviendrait a propager le mensonge.
        return ApplicationResult<DocumentDownload>.Success(new DocumentDownload(
            version.FileName,
            FileSignatures.ServeAs(version.DetectedContentType),
            version.Sha256,
            content.Content,
            FileSignatures.IsSafeToOpen(version.DetectedContentType)));
    }

    public Task<ApplicationResult<StoredDocumentResponse>> ReclassifyAsync(
        Guid documentId,
        ReclassifyDocumentRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            (document, _) => document.Reclassify(
                request.Title, request.Category, request.Tags, request.RetentionUntil),
            actor,
            "document.reclassified",
            ct);

    public Task<ApplicationResult<StoredDocumentResponse>> CheckOutAsync(
        Guid documentId,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            (document, now) => document.CheckOut(now, actor.UserName),
            actor,
            "document.checked_out",
            ct);

    public Task<ApplicationResult<StoredDocumentResponse>> CheckInAsync(
        Guid documentId,
        CheckInDocumentRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            (document, _) => document.CheckIn(actor.UserName, request.Force),
            actor,
            request.Force ? "document.check_in_forced" : "document.checked_in",
            ct);

    public Task<ApplicationResult<StoredDocumentResponse>> SealAsync(
        Guid documentId,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            async (document, now) =>
            {
                var version = await CurrentVersionAsync(document, ct);

                if (version is null)
                {
                    throw new InvalidOperationException("Cette pièce ne contient aucun fichier : rien à sceller.");
                }

                document.Seal(version.Sha256, now, actor.UserName);
            },
            actor,
            "document.sealed",
            ct);

    public Task<ApplicationResult<StoredDocumentResponse>> WithdrawAsync(
        Guid documentId,
        WithdrawDocumentRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            (document, now) => document.Withdraw(request.Reason, now, actor.UserName),
            actor,
            "document.withdrawn",
            ct);

    public Task<ApplicationResult<StoredDocumentResponse>> RestoreAsync(
        Guid documentId,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            documentId,
            (document, now) => document.Restore(now, actor.UserName),
            actor,
            "document.restored",
            ct);

    public async Task<ApplicationResult<TextExtractionResponse>> ExtractTextAsync(
        Guid documentId,
        int? versionNumber,
        OperationContext actor,
        CancellationToken ct)
    {
        var document = await Documents().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == documentId, ct);

        if (document is null)
        {
            return ApplicationResult<TextExtractionResponse>.NotFound("Pièce inaccessible.");
        }

        var wanted = versionNumber ?? document.CurrentVersionNumber;

        var version = await db.Set<DocumentVersion>().AsNoTracking()
            .SingleOrDefaultAsync(current => current.DocumentId == documentId && current.VersionNumber == wanted, ct);

        if (version is null)
        {
            return ApplicationResult<TextExtractionResponse>.NotFound(
                document.IsEmpty ? "Cette pièce ne contient aucun fichier." : $"Version {wanted} introuvable.");
        }

        var content = await db.Set<DocumentContent>()
            .SingleOrDefaultAsync(current => current.DocumentVersionId == version.Id, ct);

        if (content is null)
        {
            return ApplicationResult<TextExtractionResponse>.NotFound("Le contenu de cette version est introuvable.");
        }

        var type = version.EffectiveContentType;
        var engine = extractors.Where(current => current.CanHandle(type)).OrderBy(current => current.Order).FirstOrDefault();
        var now = DateTimeOffset.UtcNow;

        if (engine is null)
        {
            content.RecordExtraction(TextExtractionOutcome.Unsupported, null, $"aucun moteur pour {type}", now);
            await db.SaveChangesAsync(ct);

            return ApplicationResult<TextExtractionResponse>.Success(new TextExtractionResponse(
                documentId, wanted, TextExtractionOutcome.Unsupported, null, 0,
                $"Aucun moteur de lecture pour le type « {type} » : la pièce reste téléchargeable, "
                + "elle n'est simplement pas cherchable par son contenu."));
        }

        var result = await engine.ExtractAsync(content.Content, type, ct);

        content.RecordExtraction(result.Outcome, result.Text, result.Method, now);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "document.text_extracted", Entity,
                documentId.ToString(), actor.IpAddress, $"{document.Reference} v{wanted} : {content.Extraction}"),
            ct);
        await db.SaveChangesAsync(ct);

        return ApplicationResult<TextExtractionResponse>.Success(new TextExtractionResponse(
            documentId, wanted, content.Extraction, result.Method, content.ExtractedLength,
            Describe(content.Extraction, content.ExtractedLength)));
    }

    // ------------------------------------------------------------------ Interne

    private static string Describe(TextExtractionOutcome outcome, int length) => outcome switch
    {
        TextExtractionOutcome.Extracted => $"{length} caractères indexés : la pièce est cherchable par son contenu.",
        TextExtractionOutcome.NoTextFound =>
            "Aucun texte dans ce fichier. Un PDF fait de pages scannées n'en contient pas : "
            + "la pièce reste cherchable par son titre et ses mots-clés.",
        TextExtractionOutcome.Unsupported => "Format dont ce produit ne sait pas lire le texte.",
        TextExtractionOutcome.Failed => "Lecture impossible : fichier chiffré, tronqué ou corrompu.",
        _ => null
    } ?? string.Empty;

    /// <summary>SHA-256 en minuscules. Sert d'empreinte d'integrite ET de detection de doublon.</summary>
    private static string Fingerprint(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>
    /// Echappe les jokers du motif LIKE. Sans cela, chercher « 100 % » rendrait toutes les pieces :
    /// le pourcent est le joker, et l'utilisateur n'a aucune raison de le savoir.
    /// </summary>
    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal)
        .Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>Le passage autour du terme trouve, avec des points de suspension quand on coupe.</summary>
    private static string? Excerpt(string? text, string needle)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var at = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);

        if (at < 0)
        {
            return text.Length <= ExcerptRadius * 2 ? text : text[..(ExcerptRadius * 2)] + "…";
        }

        var start = Math.Max(0, at - ExcerptRadius);
        var end = Math.Min(text.Length, at + needle.Length + ExcerptRadius);

        return (start > 0 ? "…" : string.Empty)
            + text[start..end]
            + (end < text.Length ? "…" : string.Empty);
    }

    private async Task<string> NextReferenceAsync(CancellationToken ct)
    {
        var prefix = $"DOC-{DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)}-";
        var count = await db.Set<StoredDocument>().CountAsync(document => document.Reference.StartsWith(prefix), ct);

        return prefix + (count + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    private Task<DocumentVersion?> CurrentVersionAsync(StoredDocument document, CancellationToken ct) =>
        document.IsEmpty
            ? Task.FromResult<DocumentVersion?>(null)
            : db.Set<DocumentVersion>().AsNoTracking()
                .SingleOrDefaultAsync(
                    version => version.DocumentId == document.Id
                        && version.VersionNumber == document.CurrentVersionNumber, ct);

    /// <summary>
    /// Les versions courantes de plusieurs pieces, en UNE requete. Les charger une par une ferait
    /// une requete par ligne de liste - le defaut classique, invisible en test et ruineux en salle.
    /// </summary>
    private async Task<Dictionary<Guid, DocumentVersion>> CurrentVersionsAsync(
        IReadOnlyCollection<StoredDocument> documents,
        CancellationToken ct)
    {
        var ids = documents.Where(document => !document.IsEmpty).Select(document => document.Id).ToList();

        if (ids.Count == 0)
        {
            return [];
        }

        var versions = await db.Set<DocumentVersion>().AsNoTracking()
            .Where(version => ids.Contains(version.DocumentId))
            .ToListAsync(ct);

        return versions
            .GroupBy(version => version.DocumentId)
            .ToDictionary(group => group.Key, group => group.MaxBy(version => version.VersionNumber)!);
    }

    private static DocumentVersion? Current(Dictionary<Guid, DocumentVersion> versions, StoredDocument document) =>
        versions.GetValueOrDefault(document.Id);

    /// <summary>
    /// L'etat d'extraction de plusieurs versions, SANS leurs octets : la projection ne selectionne
    /// que trois colonnes, et c'est ce qui permet d'afficher un historique sans tirer les fichiers.
    /// </summary>
    private async Task<Dictionary<Guid, ExtractionState>> ExtractionStateAsync(
        IReadOnlyCollection<Guid> versionIds,
        CancellationToken ct)
    {
        if (versionIds.Count == 0)
        {
            return [];
        }

        var rows = await db.Set<DocumentContent>().AsNoTracking()
            .Where(content => versionIds.Contains(content.DocumentVersionId))
            .Select(content => new
            {
                content.DocumentVersionId,
                content.Extraction,
                content.ExtractionMethod,
                content.ExtractedAt,
                Length = content.ExtractedText == null ? 0 : content.ExtractedText.Length
            })
            .ToListAsync(ct);

        return rows.ToDictionary(
            row => row.DocumentVersionId,
            row => new ExtractionState(row.Extraction, row.ExtractionMethod, row.ExtractedAt, row.Length));
    }

    private sealed record ExtractionState(
        TextExtractionOutcome Outcome, string? Method, DateTimeOffset? At, int Length);

    private Task<ApplicationResult<StoredDocumentResponse>> MutateAsync(
        Guid documentId,
        Action<StoredDocument, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct) =>
        MutateAsync(documentId, (document, now) =>
        {
            change(document, now);
            return Task.CompletedTask;
        }, actor, action, ct);

    private async Task<ApplicationResult<StoredDocumentResponse>> MutateAsync(
        Guid documentId,
        Func<StoredDocument, DateTimeOffset, Task> change,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var document = await Documents().SingleOrDefaultAsync(current => current.Id == documentId, ct);

        if (document is null)
        {
            return ApplicationResult<StoredDocumentResponse>.NotFound("Pièce inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            await change(document, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<StoredDocumentResponse>.Validation(exception.Message);
        }

        document.MarkUpdated(actor.UserName, now);

        await SaveAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, document.Id.ToString(),
                actor.IpAddress, document.Reference),
            ct);

        return ApplicationResult<StoredDocumentResponse>.Success(await MapWithStateAsync(document, ct));
    }

    /// <summary>Une piece avec sa version courante ET l'etat d'extraction de celle-ci.</summary>
    private async Task<StoredDocumentResponse> MapWithStateAsync(StoredDocument document, CancellationToken ct)
    {
        var version = await CurrentVersionAsync(document, ct);

        if (version is null)
        {
            return Map(document, null);
        }

        var states = await ExtractionStateAsync([version.Id], ct);

        return Map(document, version, states.GetValueOrDefault(version.Id));
    }

    private async Task SaveAsync(AuditLogEntry entry, CancellationToken ct)
    {
        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(entry, ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    /// <summary>
    /// L'etat d'extraction est PASSE, jamais suppose : une surcharge qui rendrait toujours
    /// « non tentee » ferait afficher a la liste que rien n'est indexe, sur un module dont la
    /// recherche plein texte est l'interet principal. Les deux seuls appelants qui passent null
    /// sont ceux qui viennent de creer la version - la, « non tentee » est la verite.
    /// </summary>
    private static StoredDocumentResponse Map(
        StoredDocument document, DocumentVersion? version, ExtractionState? state = null) => new(
        document.Id,
        document.Reference,
        document.HotelUnitCode,
        document.Title,
        document.Category,
        document.Tags,
        document.SubjectType,
        document.SubjectId,
        document.SubjectReference,
        document.Status,
        document.DepositedAt,
        document.CreatedByActor,
        document.CurrentVersionNumber,
        document.RetentionUntil,
        document.IsSealed,
        document.SealedAt,
        document.SealedBy,
        document.SealedSha256,
        document.SealedVersionNumber,
        document.CheckedOutBy,
        document.CheckedOutAt,
        document.WithdrawnAt,
        document.WithdrawnBy,
        document.WithdrawalReason,
        version?.FileName,
        version is null ? null : FileSignatures.ServeAs(version.DetectedContentType),
        version?.SizeBytes,
        version?.Sha256,
        version?.ContentTypeMismatch ?? false,
        state?.Outcome ?? TextExtractionOutcome.NotAttempted,
        state?.Length ?? 0);

    private static DocumentVersionResponse Map(DocumentVersion version, ExtractionState? state) => new(
        version.Id,
        version.VersionNumber,
        version.FileName,
        version.DeclaredContentType,
        version.DetectedContentType,
        version.ContentTypeMismatch,
        version.SizeBytes,
        version.Sha256,
        version.Note,
        version.UploadedAt,
        version.UploadedBy,
        state?.Outcome ?? TextExtractionOutcome.NotAttempted,
        state?.Method,
        state?.At,
        state?.Length ?? 0);
}
