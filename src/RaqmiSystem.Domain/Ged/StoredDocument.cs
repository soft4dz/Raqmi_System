using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Ged;

/// <summary>
/// Une piece de la gestion documentaire : un dossier qui porte des versions successives.
///
/// TROIS ENTITES, ET LE DECOUPAGE EST LE POINT TECHNIQUE LE PLUS IMPORTANT DU MODULE.
/// <see cref="StoredDocument"/> porte le classement et le lien metier ; <see cref="DocumentVersion"/>
/// porte les metadonnees d'un versement ; <see cref="DocumentContent"/> porte les OCTETS et le texte
/// extrait, dans une table a part.
///
/// Pourquoi separer les octets : Entity Framework charge TOUTES les colonnes scalaires d'une
/// entite qu'il materialise. Avec un plafond a 50 Mo par fichier, afficher la liste des versions
/// d'un contrat tirerait des centaines de megaoctets sur le reseau pour n'afficher que des dates.
/// Les octets vivent donc dans une entite qu'on ne charge QUE pour servir le fichier.
///
/// LA PIECE EVOLUE, LA VERSION JAMAIS. C'est la difference avec la chaine des pieces emises
/// (<c>documents.rendered_documents</c>), ou c'est la PIECE qui est immuable : une facture rendue
/// ne se re-rend pas. Ici, un contrat re-signe recoit une version de plus et les precedentes
/// restent. Deux tables dans le meme schema, deux regles opposees, et c'est voulu.
/// </summary>
public sealed class StoredDocument : AuditableEntity
{
    public const int ReferenceMaxLength = 24;

    public const int TitleMaxLength = 200;

    public const int NoteMaxLength = 2000;

    public const int TagsMaxLength = 400;

    private StoredDocument()
    {
    }

    public StoredDocument(
        string? hotelUnitCode,
        string reference,
        string title,
        DocumentCategory category,
        string? tags,
        DocumentSubjectType? subjectType,
        Guid? subjectId,
        string? subjectReference,
        DateOnly? retentionUntil,
        DateTimeOffset now,
        string actor)
    {
        // UNITE NULLE = PORTEE GROUPE, et c'est la convention deja tenue par les contrats
        // fournisseurs et les instructions de direction : un texte reglementaire ou une note au
        // groupe entier n'appartient a aucun hotel. La piece HERITE de la portee de son objet ;
        // forcer une unite ici rangerait un texte national dans un hotel au hasard.
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Category = DomainText.RequireDefined(category, nameof(category));
        Tags = NormaliseTags(tags);

        // LE LIEN EST COMPLET OU ABSENT. Un type sans identifiant designerait « une anomalie » sans
        // dire laquelle, et l'ecran d'anomalie ne retrouverait jamais la piece.
        if (subjectType is null != subjectId is null)
        {
            throw new ArgumentException(
                "Un rattachement se donne en entier : le type de l'objet ET son identifiant.",
                nameof(subjectType));
        }

        if (subjectType is { } declared)
        {
            SubjectType = DomainText.RequireDefined(declared, nameof(subjectType));
            SubjectId = subjectId;

            // La reference lisible (ANO-2026-0014) est RECOPIEE de l'objet, jamais saisie : elle
            // sert a lire la liste documentaire sans interroger cinq modules.
            SubjectReference = DomainText.RequireCode(subjectReference, nameof(subjectReference), 40);
        }

        RetentionUntil = retentionUntil;
        CreatedByActor = DomainText.Require(actor, nameof(actor), 160);
        DepositedAt = now;
    }

    /// <summary>Unite de la piece, ou nul quand elle porte sur le groupe entier.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public DocumentCategory Category { get; private set; }

    /// <summary>
    /// Mots-cles libres, normalises en minuscules et separes par des virgules. Volontairement une
    /// chaine et non une table : une GED d'hotel compte quelques centaines de pieces, et une table
    /// d'etiquettes ajouterait une jointure et un ecran de gestion pour un gain nul a cette
    /// echelle. Le jour ou les etiquettes deviennent un referentiel, elles en meritent un.
    /// </summary>
    public string? Tags { get; private set; }

    public DocumentSubjectType? SubjectType { get; private set; }

    public Guid? SubjectId { get; private set; }

    public string? SubjectReference { get; private set; }

    public DocumentStatus Status { get; private set; } = DocumentStatus.Active;

    public DateTimeOffset DepositedAt { get; private set; }

    public string CreatedByActor { get; private set; } = string.Empty;

    /// <summary>Numero de la derniere version versee. Zero tant qu'aucun fichier n'est arrive.</summary>
    public int CurrentVersionNumber { get; private set; }

    /// <summary>
    /// Duree de conservation legale, indicative. LE MODULE NE PURGE RIEN : afficher une date
    /// d'echeance est utile, effacer automatiquement ce que cette date designe serait la seule
    /// operation destructrice du produit, et elle se declencherait sans que personne la demande.
    /// </summary>
    public DateOnly? RetentionUntil { get; private set; }

    /// <summary>
    /// Scellee : gel legal. Plus aucune version, aucun retrait. C'est ce qu'on pose sur une piece
    /// produite a un controle ou versee a un dossier, pour qu'elle ne bouge plus.
    ///
    /// CE N'EST PAS UNE SIGNATURE. Une signature electronique au sens legal suppose un certificat
    /// qualifie, une autorite de certification et un horodatage qualifie - rien de tout cela
    /// n'existe ici. Le scellement atteste que CES octets etaient la a CETTE date, sous le nom de
    /// CETTE personne, et rien de plus. Le mot « signature » n'apparait nulle part dans ce module.
    /// </summary>
    public bool IsSealed { get; private set; }

    public DateTimeOffset? SealedAt { get; private set; }

    public string? SealedBy { get; private set; }

    /// <summary>
    /// Empreinte de la version scellee, recopiee au moment du scellement. La relire depuis la
    /// version reviendrait a faire confiance a la table qu'on pretend justement sceller.
    /// </summary>
    public string? SealedSha256 { get; private set; }

    public int? SealedVersionNumber { get; private set; }

    /// <summary>
    /// Qui detient la piece pour la retravailler. Un seul a la fois : deux personnes qui versent
    /// chacune leur correction d'un contrat produisent deux versions dont l'une ecrase l'autre
    /// dans les faits, sans que personne le voie.
    /// </summary>
    public string? CheckedOutBy { get; private set; }

    public DateTimeOffset? CheckedOutAt { get; private set; }

    public DateTimeOffset? WithdrawnAt { get; private set; }

    public string? WithdrawnBy { get; private set; }

    public string? WithdrawalReason { get; private set; }

    public bool IsActive => Status == DocumentStatus.Active;

    public bool IsCheckedOut => CheckedOutBy is not null;

    /// <summary>Une piece sans fichier : le dossier existe, rien n'a encore ete verse.</summary>
    public bool IsEmpty => CurrentVersionNumber == 0;

    /// <summary>
    /// Prepare la version suivante. Rend l'objet a ajouter au contexte ; c'est le service qui
    /// ecrit, parce que lui seul connait la transaction.
    /// </summary>
    public DocumentVersion AddVersion(
        string fileName,
        string declaredContentType,
        string? detectedContentType,
        long sizeBytes,
        string sha256,
        string? note,
        DateTimeOffset now,
        string actor)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException(
                "Cette pièce est retirée : elle ne reçoit plus de version. Rétablissez-la d'abord.");
        }

        if (IsSealed)
        {
            throw new InvalidOperationException(
                $"Cette pièce est scellée depuis le {SealedAt:dd/MM/yyyy} : elle ne reçoit plus de version.");
        }

        var writer = DomainText.Require(actor, nameof(actor), 160);

        // LA RESERVATION EST OPPOSABLE A TOUT LE MONDE SAUF A SON DETENTEUR. Ne pas la tenir
        // ferait de la reservation un affichage, ce qui est pire que pas de reservation : on
        // croirait la piece protegee.
        if (CheckedOutBy is not null && !string.Equals(CheckedOutBy, writer, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Pièce réservée par {CheckedOutBy} depuis le {CheckedOutAt:dd/MM/yyyy HH:mm}.");
        }

        var version = new DocumentVersion(
            Id,
            CurrentVersionNumber + 1,
            fileName,
            declaredContentType,
            detectedContentType,
            sizeBytes,
            sha256,
            note,
            now,
            writer);

        CurrentVersionNumber = version.VersionNumber;

        // Verser LIBERE la reservation : la garder obligerait a un second geste que personne ne
        // ferait, et la piece resterait bloquee au nom de quelqu'un qui a fini.
        CheckedOutBy = null;
        CheckedOutAt = null;

        return version;
    }

    /// <summary>Reserve la piece pour la retravailler.</summary>
    public void CheckOut(DateTimeOffset now, string actor)
    {
        var holder = DomainText.Require(actor, nameof(actor), 160);

        if (!IsActive)
        {
            throw new InvalidOperationException("Cette pièce est retirée.");
        }

        if (IsSealed)
        {
            throw new InvalidOperationException("Cette pièce est scellée : elle ne se retravaille plus.");
        }

        if (CheckedOutBy is not null)
        {
            throw new InvalidOperationException(string.Equals(CheckedOutBy, holder, StringComparison.OrdinalIgnoreCase)
                ? "Vous détenez déjà cette pièce."
                : $"Pièce déjà réservée par {CheckedOutBy} depuis le {CheckedOutAt:dd/MM/yyyy HH:mm}.");
        }

        CheckedOutBy = holder;
        CheckedOutAt = now;
    }

    /// <summary>
    /// Rend la piece sans rien verser. <paramref name="force"/> permet a un responsable de liberer
    /// la reservation de quelqu'un d'autre - un collaborateur parti en conge laisserait sinon un
    /// contrat bloque indefiniment. Le geste est distinct, et il porte sa propre cle.
    /// </summary>
    public void CheckIn(string actor, bool force = false)
    {
        if (CheckedOutBy is null)
        {
            throw new InvalidOperationException("Cette pièce n'est réservée par personne.");
        }

        var holder = DomainText.Require(actor, nameof(actor), 160);

        if (!force && !string.Equals(CheckedOutBy, holder, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Pièce réservée par {CheckedOutBy} : seul son détenteur peut la rendre.");
        }

        CheckedOutBy = null;
        CheckedOutAt = null;
    }

    /// <summary>Pose le gel legal sur la version courante.</summary>
    public void Seal(string sha256, DateTimeOffset now, string actor)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("Cette pièce est retirée : elle ne se scelle pas.");
        }

        if (IsEmpty)
        {
            throw new InvalidOperationException("Cette pièce ne contient aucun fichier : il n'y a rien à sceller.");
        }

        if (IsSealed)
        {
            throw new InvalidOperationException($"Pièce déjà scellée le {SealedAt:dd/MM/yyyy}.");
        }

        IsSealed = true;
        SealedAt = now;
        SealedBy = DomainText.Require(actor, nameof(actor), 160);
        // EN MINUSCULES, comme DocumentVersion.Sha256 : RequireCode normalise en MAJUSCULES, et
        // laisser passer ca ferait diverger l'empreinte scellee de celle de la version qu'elle
        // scelle - deux chaines qui designent les memes octets sans jamais etre egales.
        SealedSha256 = DomainText.RequireCode(sha256, nameof(sha256), 64).ToLowerInvariant();
        SealedVersionNumber = CurrentVersionNumber;

        // Sceller libere la reservation : une piece gelee que quelqu'un « detient » encore est un
        // etat qui ne veut rien dire.
        CheckedOutBy = null;
        CheckedOutAt = null;
    }

    /// <summary>
    /// Retire la piece avec un motif. ELLE NE S'EFFACE PAS : ses versions restent, son historique
    /// reste. Un document efface est un document qui n'a jamais existe, ce qu'aucun controle
    /// n'accepte - et c'est la regle de tout le produit.
    /// </summary>
    public void Withdraw(string reason, DateTimeOffset now, string actor)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("Cette pièce est déjà retirée.");
        }

        if (IsSealed)
        {
            throw new InvalidOperationException(
                "Cette pièce est scellée : c'est précisément ce que le scellement empêche.");
        }

        Status = DocumentStatus.Withdrawn;
        WithdrawalReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        WithdrawnAt = now;
        WithdrawnBy = DomainText.Require(actor, nameof(actor), 160);
        CheckedOutBy = null;
        CheckedOutAt = null;
    }

    /// <summary>
    /// Retablit une piece retiree. Le motif du retrait RESTE lisible : une piece retiree par erreur
    /// puis retablie a bien ete retiree, et l'effacer rendrait l'historique faux.
    /// </summary>
    public void Restore(DateTimeOffset now, string actor)
    {
        if (IsActive)
        {
            throw new InvalidOperationException("Cette pièce n'est pas retirée.");
        }

        Status = DocumentStatus.Active;
        MarkUpdated(DomainText.Require(actor, nameof(actor), 160), now);
    }

    /// <summary>Reclasse la piece. Le rattachement metier, lui, ne se change pas : voir le service.</summary>
    public void Reclassify(string title, DocumentCategory category, string? tags, DateOnly? retentionUntil)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("Cette pièce est retirée.");
        }

        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Category = DomainText.RequireDefined(category, nameof(category));
        Tags = NormaliseTags(tags);
        RetentionUntil = retentionUntil;
    }

    /// <summary>
    /// Minuscules, sans doublon, separees par « , ». La normalisation vit dans le domaine parce
    /// que la recherche en depend : « Contrat », « contrat » et « CONTRAT » doivent se trouver
    /// l'un l'autre, et laisser l'ecran s'en charger ferait dependre les donnees de qui les saisit.
    /// </summary>
    private static string? NormaliseTags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags))
        {
            return null;
        }

        var parts = tags
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(tag => tag.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (parts.Count == 0)
        {
            return null;
        }

        var joined = string.Join(", ", parts);

        return joined.Length <= TagsMaxLength
            ? joined
            : throw new ArgumentException(
                $"Trop de mots-clés : {TagsMaxLength} caractères au maximum.", nameof(tags));
    }
}
