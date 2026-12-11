using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Ged;

/// <summary>
/// Gestion documentaire (module 27).
///
/// LE MODULE PORTE LE RATTACHEMENT, PAS LES MODULES METIER. Une piece sait a quel objet elle
/// appartient ; l'anomalie, la reclamation ou le contrat n'ont AUCUNE colonne documentaire. Cinq
/// modules deja livres et testes restent donc intacts - aucune migration, aucun changement de
/// domaine - et un objet peut porter autant de pieces qu'il en faut, ce qu'une colonne
/// <c>DocumentId</c> n'aurait jamais permis.
///
/// LA PIECE EVOLUE, LA VERSION JAMAIS. C'est l'inverse de la chaine des pieces EMISES
/// (<c>IDocumentService</c>, la facture rendue), ou la piece est immuable et se re-sert octet pour
/// octet. Les deux cohabitent dans le schema <c>documents</c> sans se melanger : l'une archive ce
/// que le serveur a produit, l'autre garde ce qu'un humain a depose.
///
/// LES DROITS SE CUMULENT. Joindre une piece a une anomalie exige la cle de la GED ET celle des
/// anomalies. Sans cela, la GED serait une porte derobee : quelqu'un sans aucun droit sur les
/// reclamations pourrait y accrocher des pieces, ou lire la photo d'une anomalie qu'il n'a pas le
/// droit de consulter. Le cumul est porte par les routes, comme « ouvrir une anomalie depuis une
/// reclamation » l'est deja.
///
/// AUCUNE PURGE, JAMAIS. La date de conservation s'affiche, elle ne declenche rien. Effacer
/// automatiquement serait la seule operation destructrice du produit, et elle partirait sans que
/// personne l'ait demandee.
/// </summary>
public interface IGedService
{
    /// <summary>
    /// Recherche : titre, reference, mots-cles ET texte extrait du fichier. Rend l'extrait qui a
    /// declenche la trouvaille quand elle vient du contenu.
    /// </summary>
    Task<ApplicationResult<IReadOnlyList<DocumentSearchHit>>> SearchAsync(
        DocumentSearchRequest request, CancellationToken ct);

    /// <summary>Les pieces d'un objet metier. C'est l'appel que fait le panneau des ecrans metier.</summary>
    Task<ApplicationResult<IReadOnlyList<StoredDocumentResponse>>> GetForSubjectAsync(
        Domain.Ged.DocumentSubjectType subjectType, Guid subjectId, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> GetAsync(Guid documentId, CancellationToken ct);

    /// <summary>L'historique des versements. Ne touche JAMAIS la table des octets.</summary>
    Task<ApplicationResult<IReadOnlyList<DocumentVersionResponse>>> GetVersionsAsync(
        Guid documentId, CancellationToken ct);

    /// <summary>Depose une piece et sa premiere version en un seul geste.</summary>
    Task<ApplicationResult<StoredDocumentResponse>> UploadAsync(
        UploadDocumentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> AddVersionAsync(
        Guid documentId, AddDocumentVersionRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Le fichier. <paramref name="versionNumber"/> a null sert la version courante - c'est ce que
    /// veut un utilisateur dans 99 % des cas, et l'historique reste atteignable par son numero.
    /// </summary>
    Task<ApplicationResult<DocumentDownload>> DownloadAsync(
        Guid documentId, int? versionNumber, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> ReclassifyAsync(
        Guid documentId, ReclassifyDocumentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> CheckOutAsync(
        Guid documentId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> CheckInAsync(
        Guid documentId, CheckInDocumentRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Gel legal sur la version courante. CE N'EST PAS UNE SIGNATURE : le produit n'a ni certificat
    /// qualifie, ni autorite de certification, ni horodatage qualifie. Le scellement atteste que
    /// CES octets etaient la a CETTE date sous le nom de CETTE personne, et rien de plus.
    /// </summary>
    Task<ApplicationResult<StoredDocumentResponse>> SealAsync(
        Guid documentId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> WithdrawAsync(
        Guid documentId, WithdrawDocumentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<StoredDocumentResponse>> RestoreAsync(
        Guid documentId, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Lance - ou relance - l'extraction de texte d'une version.
    ///
    /// A LA DEMANDE, ET NON AU DEPOT, pour deux raisons : le depot d'un fichier de 50 Mo bloquerait
    /// la reception pendant l'analyse, et le depot n'a AUCUNE tache de fond ou la mettre en file
    /// (pas un <c>IHostedService</c> dans tout le produit). Relancable : un PDF image reste sans
    /// texte jusqu'au jour ou un moteur d'OCR s'ajoute, et il doit pouvoir etre relu sans reverser
    /// le fichier.
    /// </summary>
    Task<ApplicationResult<TextExtractionResponse>> ExtractTextAsync(
        Guid documentId, int? versionNumber, OperationContext actor, CancellationToken ct);
}
