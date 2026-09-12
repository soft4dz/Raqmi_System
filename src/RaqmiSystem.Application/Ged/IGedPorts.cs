using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Application.Ged;

/// <summary>Ce qu'un objet metier rend quand la GED lui demande s'il existe.</summary>
/// <param name="HotelUnitCode">
/// L'unite de l'objet, ou NUL quand il porte sur le groupe entier (texte reglementaire, note au
/// groupe, contrat-cadre). La piece en HERITE : ce n'est pas un champ libre. La chaine vide n'est
/// pas utilisee - elle confondrait « groupe » et « unite non renseignee ».
/// </param>
/// <param name="Reference">La reference lisible (ANO-2026-0014), recopiee pour que la liste se lise seule.</param>
public sealed record DocumentSubject(string? HotelUnitCode, string Reference);

/// <summary>
/// « Cet objet existe-t-il, et le jeton courant y a-t-il acces ? »
///
/// POURQUOI CE PORT EXISTE. Un lien polymorphe - un type plus un identifiant - ne peut porter
/// aucune cle etrangere : la base ne peut pas verifier qu'une piece rattachee a l'anomalie X
/// designe une anomalie qui existe. Sans cette verification, la GED accepterait n'importe quel
/// Guid, et l'ecran des anomalies afficherait des pieces jointes a des objets fantomes.
///
/// LE RESOLVEUR REND AUSSI L'UNITE, et c'est le second role du port : une piece rattachee a une
/// anomalie de l'unite ALGER ne peut pas etre rangee dans l'unite ORAN. L'unite vient de l'objet,
/// pas du formulaire.
/// </summary>
public interface IDocumentSubjectResolver
{
    /// <summary>Null quand l'objet n'existe pas OU qu'il est hors du perimetre du jeton.</summary>
    Task<DocumentSubject?> ResolveAsync(DocumentSubjectType type, Guid id, CancellationToken ct);
}

/// <summary>Ce qu'un moteur d'extraction rend.</summary>
public sealed record ExtractedText(TextExtractionOutcome Outcome, string? Text, string Method);

/// <summary>
/// Lit le texte contenu dans un fichier.
///
/// PLUSIEURS MOTEURS, UN SEUL CONTRAT. La couche texte d'un PDF se lit sans rien installer ; une
/// photo demande de l'OCR, avec ses binaires natifs et ses fichiers de langue. Les deux repondent
/// ici, et le service prend le premier qui sait traiter le type. Ajouter un moteur - OCR arabe,
/// lecture de fichiers bureautiques - c'est une implementation de plus dans le conteneur, et rien
/// d'autre a changer.
///
/// AUCUN MOTEUR N'EST UN ANTIVIRUS. Lire le texte d'un fichier ne dit rien de sa dangerosite, et
/// le produit n'a aucun moyen de l'analyser. C'est une limite dite, pas un oubli.
/// </summary>
public interface IDocumentTextExtractor
{
    /// <summary>Ordre d'essai : le plus petit passe en premier.</summary>
    int Order { get; }

    /// <summary>Ce moteur sait-il traiter ce type reel ?</summary>
    bool CanHandle(string contentType);

    /// <summary>
    /// Ne leve jamais : un fichier corrompu rend <see cref="TextExtractionOutcome.Failed"/>. Une
    /// extraction qui casse ne doit pas empecher de servir le fichier - le document reste
    /// telechargeable, il n'est simplement pas cherchable par son contenu.
    /// </summary>
    Task<ExtractedText> ExtractAsync(byte[] content, string contentType, CancellationToken ct);
}
