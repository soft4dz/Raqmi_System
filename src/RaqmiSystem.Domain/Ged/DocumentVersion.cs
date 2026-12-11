using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Ged;

/// <summary>
/// Un versement : les metadonnees d'un fichier depose, SANS ses octets.
///
/// UNE VERSION NE SE MODIFIE PAS. Aucune methode ne mute cet objet apres sa construction, et
/// l'entite n'a ni <c>UpdatedAt</c> ni <c>UpdatedBy</c> - c'est le meme choix que
/// <c>RenderedDocument</c>, pour la meme raison : un fichier depose est un fait, et un fait
/// qu'on retouche n'est plus un fait. Corriger, c'est verser une version de plus.
///
/// DEUX TYPES DE CONTENU, ET C'EST VOULU. <see cref="DeclaredContentType"/> est ce que le fichier
/// PRETEND etre (son extension, l'en-tete du navigateur) ; <see cref="DetectedContentType"/> est ce
/// que ses premiers octets DISENT qu'il est. Quand les deux divergent, c'est soit une erreur de
/// manipulation, soit une attaque - dans les deux cas ca doit se voir, et non se corriger en
/// silence.
/// </summary>
public sealed class DocumentVersion
{
    public const int FileNameMaxLength = 260;

    public const int ContentTypeMaxLength = 160;

    public const int NoteMaxLength = 1000;

    /// <summary>Longueur de la ligne de diagnostic d'extraction. Au-dela, elle est coupee.</summary>
    public const int MethodMaxLength = 120;

    /// <summary>
    /// Plafond par fichier, decide avec l'exploitant : 50 Mo. Le contenu vit en base
    /// (<c>bytea</c>), donc chaque octet est aussi dans chaque sauvegarde - mille pieces a ce
    /// plafond pesent jusqu'a 50 Go. Le point de bascule vers un stockage externe est dit dans la
    /// fiche du module.
    /// </summary>
    public const long MaxSizeBytes = 50L * 1024 * 1024;

    private DocumentVersion()
    {
    }

    internal DocumentVersion(
        Guid documentId,
        int versionNumber,
        string fileName,
        string declaredContentType,
        string? detectedContentType,
        long sizeBytes,
        string sha256,
        string? note,
        DateTimeOffset now,
        string actor)
    {
        if (versionNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(versionNumber), "Les versions commencent à 1.");
        }

        if (sizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "Un fichier vide n'est pas un document.");
        }

        if (sizeBytes > MaxSizeBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sizeBytes),
                $"Fichier de {sizeBytes / 1048576.0:N1} Mo : le plafond est de {MaxSizeBytes / 1048576} Mo.");
        }

        var fingerprint = DomainText.RequireCode(sha256, nameof(sha256), 64);

        if (fingerprint.Length != 64)
        {
            throw new ArgumentException("Une empreinte SHA-256 fait 64 caractères.", nameof(sha256));
        }

        Id = Guid.NewGuid();
        DocumentId = documentId;
        VersionNumber = versionNumber;
        FileName = SafeFileName(fileName);
        DeclaredContentType = DomainText.Require(declaredContentType, nameof(declaredContentType), ContentTypeMaxLength);
        DetectedContentType = DomainText.Optional(detectedContentType, nameof(detectedContentType), ContentTypeMaxLength);
        SizeBytes = sizeBytes;
        Sha256 = fingerprint.ToLowerInvariant();
        Note = DomainText.Optional(note, nameof(note), NoteMaxLength);
        UploadedAt = now;
        UploadedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public int VersionNumber { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string DeclaredContentType { get; private set; } = string.Empty;

    public string? DetectedContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public string Sha256 { get; private set; } = string.Empty;

    public string? Note { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public string UploadedBy { get; private set; } = string.Empty;

    /// <summary>
    /// Le type declare et le type reel se contredisent-ils ? Un <c>contrat.pdf</c> qui n'est pas un
    /// PDF est exactement la forme que prend une piece jointe hostile.
    /// </summary>
    public bool ContentTypeMismatch =>
        DetectedContentType is not null
        && !string.Equals(DetectedContentType, DeclaredContentType, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Le type REEL, quand on a su le lire ; sinon le type declare. C'est cette valeur qui decide
    /// si le poste a le droit d'ouvrir le fichier, jamais l'extension : l'extension est choisie par
    /// celui qui depose.
    /// </summary>
    public string EffectiveContentType => DetectedContentType ?? DeclaredContentType;

    /// <summary>
    /// Le nom du fichier, debarrasse de tout chemin et de tout caractere qui ferait sortir d'un
    /// dossier a l'ecriture. Le client ecrit la piece dans un repertoire temporaire pour l'ouvrir :
    /// un nom contenant « ..\ » ecrirait ailleurs.
    /// </summary>
    private static string SafeFileName(string value)
    {
        var trimmed = DomainText.Require(value, nameof(value), FileNameMaxLength);

        // On coupe sur les DEUX separateurs, quel que soit le systeme d'origine du depot : un
        // fichier envoye depuis Windows garde ses antislashs meme si le serveur tourne sous Linux.
        var name = trimmed;
        var cut = name.LastIndexOfAny(['/', '\\', ':']);

        if (cut >= 0)
        {
            name = name[(cut + 1)..];
        }

        foreach (var forbidden in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(forbidden, '_');
        }

        name = name.Trim('.', ' ');

        return string.IsNullOrWhiteSpace(name)
            ? throw new ArgumentException("Nom de fichier inexploitable.", nameof(value))
            : name;
    }
}

/// <summary>
/// Les octets d'une version, et le texte qu'on en a tire.
///
/// TABLE SEPAREE, ET C'EST LA DECISION TECHNIQUE CENTRALE DU MODULE. Entity Framework materialise
/// toutes les colonnes scalaires d'une entite : si les octets vivaient sur
/// <see cref="DocumentVersion"/>, afficher l'historique d'un contrat de dix versions tirerait
/// jusqu'a 500 Mo pour n'afficher que des dates et des noms. Ici, lister les versions ne touche
/// jamais cette table ; on ne la charge que pour servir un fichier.
///
/// Le texte extrait y vit aussi : il derive des octets, il change avec eux, et le sortir d'ici
/// obligerait a le maintenir en coherence a la main.
/// </summary>
public sealed class DocumentContent
{
    private DocumentContent()
    {
    }

    public DocumentContent(Guid documentVersionId, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (content.Length == 0)
        {
            throw new ArgumentException("Un fichier vide n'est pas un document.", nameof(content));
        }

        DocumentVersionId = documentVersionId;

        // Copie defensive : l'appelant garde son tableau, et un tableau partage qu'on modifierait
        // apres coup changerait un contenu deja archive.
        Content = [.. content];
    }

    /// <summary>Cle primaire ET etrangere : une version, un contenu.</summary>
    public Guid DocumentVersionId { get; private set; }

    public byte[] Content { get; private set; } = [];

    /// <summary>
    /// Le texte lu dans le fichier, quand on a su le lire. Colonne de texte ordinaire, cherchee
    /// par comparaison : le depot n'a AUCUNE configuration specifique a PostgreSQL, et un
    /// <c>tsvector</c> avec index GIN serait la premiere - il casserait la construction du schema
    /// sous SQLite, sur laquelle repose toute la suite de tests.
    /// </summary>
    public string? ExtractedText { get; private set; }

    public TextExtractionOutcome Extraction { get; private set; } = TextExtractionOutcome.NotAttempted;

    public DateTimeOffset? ExtractedAt { get; private set; }

    /// <summary>Ce qui a lu le fichier : « couche texte PDF », « OCR fra+ara »… Utile au diagnostic.</summary>
    public string? ExtractionMethod { get; private set; }

    /// <summary>Nombre de caracteres retenus. Zero avec l'issue <c>NoTextFound</c>.</summary>
    public int ExtractedLength => ExtractedText?.Length ?? 0;

    /// <summary>
    /// Enregistre le resultat d'une extraction. REJOUABLE : on relance une extraction quand un
    /// moteur s'ajoute - un PDF image reste sans texte jusqu'au jour ou l'OCR arrive, et il doit
    /// pouvoir etre relu sans reverser le fichier.
    /// </summary>
    public void RecordExtraction(
        TextExtractionOutcome outcome,
        string? text,
        string? method,
        DateTimeOffset now,
        int maxLength = 1_000_000)
    {
        Extraction = DomainText.RequireDefined(outcome, nameof(outcome));
        ExtractedAt = now;

        // LE LIBELLE EST TRONQUE, JAMAIS REFUSE. C'est une ligne de diagnostic - « OCR
        // indisponible : dossier de langues absent (C:\...	essdata) » depasse allegrement la
        // colonne - et la faire LEVER ferait echouer l'extraction a cause du texte qui explique
        // pourquoi elle a echoue. Exactement a l'envers.
        ExtractionMethod = method is null || string.IsNullOrWhiteSpace(method)
            ? null
            : method.Trim() is var trimmed && trimmed.Length <= DocumentVersion.MethodMaxLength
                ? trimmed
                : trimmed[..DocumentVersion.MethodMaxLength];

        if (outcome != TextExtractionOutcome.Extracted || string.IsNullOrWhiteSpace(text))
        {
            ExtractedText = null;

            // Une extraction qui reussit sans rendre un caractere n'a rien trouve, et le dire
            // autrement laisserait croire que la recherche a couvert cette piece.
            if (outcome == TextExtractionOutcome.Extracted)
            {
                Extraction = TextExtractionOutcome.NoTextFound;
            }

            return;
        }

        // Plafond de stockage : un PDF de mille pages produirait plusieurs megaoctets de texte,
        // qui seraient relus a chaque recherche. Au-dela, on garde le debut - c'est la ou se
        // trouvent l'objet, les parties et les dates d'un contrat.
        ExtractedText = text.Length <= maxLength ? text : text[..maxLength];
    }
}
