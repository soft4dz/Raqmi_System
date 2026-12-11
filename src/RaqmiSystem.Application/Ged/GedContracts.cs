using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Application.Ged;

public sealed record StoredDocumentResponse(
    Guid Id,
    string Reference,
    // Nulle = portee groupe, comme les contrats fournisseurs et les instructions.
    string? HotelUnitCode,
    string Title,
    DocumentCategory Category,
    string? Tags,
    DocumentSubjectType? SubjectType,
    Guid? SubjectId,
    string? SubjectReference,
    DocumentStatus Status,
    DateTimeOffset DepositedAt,
    string CreatedByActor,
    int CurrentVersionNumber,
    DateOnly? RetentionUntil,
    bool IsSealed,
    DateTimeOffset? SealedAt,
    string? SealedBy,
    string? SealedSha256,
    int? SealedVersionNumber,
    string? CheckedOutBy,
    DateTimeOffset? CheckedOutAt,
    DateTimeOffset? WithdrawnAt,
    string? WithdrawnBy,
    string? WithdrawalReason,
    // Rappel de la version courante, pour que la liste soit lisible sans un second appel.
    string? FileName,
    string? ContentType,
    long? SizeBytes,
    string? Sha256,
    bool ContentTypeMismatch,
    TextExtractionOutcome Extraction,
    int ExtractedLength);

public sealed record DocumentVersionResponse(
    Guid Id,
    int VersionNumber,
    string FileName,
    string DeclaredContentType,
    string? DetectedContentType,
    bool ContentTypeMismatch,
    long SizeBytes,
    string Sha256,
    string? Note,
    DateTimeOffset UploadedAt,
    string UploadedBy,
    TextExtractionOutcome Extraction,
    string? ExtractionMethod,
    DateTimeOffset? ExtractedAt,
    int ExtractedLength);

/// <summary>Le fichier lui-meme. Sort du service uniquement quand quelqu'un le telecharge.</summary>
public sealed record DocumentDownload(
    string FileName,
    string ContentType,
    string Sha256,
    byte[] Content,
    // Le poste a-t-il le droit d'OUVRIR ce fichier, ou seulement de l'enregistrer ? Decide par le
    // serveur a partir du type REEL, jamais de l'extension : « tout format » a ete choisi pour le
    // stockage, pas pour faire du client un lanceur de programmes.
    bool SafeToOpen);

/// <summary>Ce qu'on depose. Les octets arrivent deja lus : l'application ne connait pas HTTP.</summary>
public sealed record UploadDocumentRequest(
    string? HotelUnitCode,
    string Title,
    DocumentCategory Category,
    string FileName,
    string ContentType,
    byte[] Content,
    string? Tags = null,
    DocumentSubjectType? SubjectType = null,
    Guid? SubjectId = null,
    DateOnly? RetentionUntil = null,
    string? Note = null);

public sealed record AddDocumentVersionRequest(
    string FileName,
    string ContentType,
    byte[] Content,
    string? Note = null);

public sealed record ReclassifyDocumentRequest(
    string Title,
    DocumentCategory Category,
    string? Tags = null,
    DateOnly? RetentionUntil = null);

public sealed record WithdrawDocumentRequest(string Reason);

public sealed record CheckInDocumentRequest(bool Force = false);

/// <summary>
/// Les criteres de recherche. <paramref name="Text"/> cherche dans le titre, la reference, les
/// mots-cles ET le texte extrait du fichier.
/// </summary>
public sealed record DocumentSearchRequest(
    string? Text = null,
    DocumentCategory? Category = null,
    DocumentSubjectType? SubjectType = null,
    Guid? SubjectId = null,
    bool IncludeWithdrawn = false,
    bool OnlySealed = false,
    DateOnly? From = null,
    DateOnly? To = null);

/// <summary>Une piece trouvee, avec l'extrait qui a declenche la trouvaille.</summary>
public sealed record DocumentSearchHit(
    StoredDocumentResponse Document,
    // Le passage du texte extrait autour du terme cherche, ou null quand la piece a ete trouvee
    // par son titre ou ses mots-cles. Sans cet extrait, une recherche plein texte rend une liste
    // de titres dont on ne sait pas pourquoi ils sont la.
    string? Excerpt);

/// <summary>Resultat d'une extraction de texte relancee a la demande.</summary>
public sealed record TextExtractionResponse(
    Guid DocumentId,
    int VersionNumber,
    TextExtractionOutcome Outcome,
    string? Method,
    int ExtractedLength,
    string? Message);
