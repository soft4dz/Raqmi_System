using RaqmiSystem.Domain.Common;
using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Domain.Messaging;

/// <summary>
/// « Messagerie interne » (module 1.10, docs/reorganisation/14 § 6) : un échange entre collègues,
/// de préférence À PROPOS D'UN DOSSIER - une facture, une réclamation, une anomalie.
///
/// Le dossier se désigne comme dans la GED (<see cref="DocumentSubjectType"/> et identifiant) :
/// un lien polymorphe ne porte aucune clé étrangère, c'est le service qui vérifie, à la
/// création, que le dossier existe et que l'auteur le voit. Sa référence lisible est recopiée
/// ici, pour que la liste des conversations n'ait pas à relire sept modules.
///
/// Une conversation n'existe jamais vide : elle naît avec son premier message. Elle ne se
/// supprime pas à la main ; seule la purge de conservation (celle du journal d'audit, décision 7)
/// l'efface, en entier.
/// </summary>
public sealed class Conversation : AuditableEntity
{
    public const int SubjectMaxLength = 200;

    public const int LinkedReferenceMaxLength = 40;

    /// <summary>
    /// Au plus cinquante participants, auteur compris : au-delà, c'est une note de service, et
    /// les instructions de direction existent pour cela.
    /// </summary>
    public const int MaxParticipants = 50;

    private Conversation()
    {
    }

    public Conversation(
        string? subject,
        DocumentSubjectType? linkedSubjectType,
        Guid? linkedSubjectId,
        string? linkedSubjectReference,
        DateTimeOffset utcNow)
    {
        Subject = NormalizeSubject(subject);

        var hasType = linkedSubjectType is not null;
        var hasId = linkedSubjectId is not null && linkedSubjectId != Guid.Empty;
        var reference = string.IsNullOrWhiteSpace(linkedSubjectReference) ? null : linkedSubjectReference.Trim();

        // Un lien se donne EN ENTIER ou pas du tout, comme dans la GED.
        if (hasType != hasId || hasType != (reference is not null))
        {
            throw new ArgumentException("Un dossier se désigne par son type, son identifiant et sa référence, ensemble.");
        }

        if (linkedSubjectType is { } type && !Enum.IsDefined(type))
        {
            throw new ArgumentException("Ce type de dossier n'existe pas.", nameof(linkedSubjectType));
        }

        LinkedSubjectType = linkedSubjectType;
        LinkedSubjectId = hasId ? linkedSubjectId : null;
        LinkedSubjectReference = reference is null
            ? null
            : reference.Length <= LinkedReferenceMaxLength ? reference : reference[..LinkedReferenceMaxLength];

        LastMessageAt = utcNow;
        CreatedAt = utcNow;
    }

    /// <summary>Sujet facultatif : une conversation sur un dossier se nomme déjà par lui.</summary>
    public string? Subject { get; private set; }

    public DocumentSubjectType? LinkedSubjectType { get; private set; }

    public Guid? LinkedSubjectId { get; private set; }

    public string? LinkedSubjectReference { get; private set; }

    /// <summary>
    /// Le nombre de messages envoyés, retirés compris : c'est aussi le rang du dernier. Le rang
    /// sert de marque de lecture (« lu jusqu'au message 12 »), plus sûre qu'une heure : deux
    /// messages de la même milliseconde ne se confondent pas.
    /// </summary>
    public int MessageCount { get; private set; }

    public DateTimeOffset LastMessageAt { get; private set; }

    /// <summary>
    /// Réserve le rang du prochain message. La base garantit l'unicité du couple (conversation,
    /// rang) : deux envois simultanés ne prennent pas le même, le second est refusé et rejoué.
    /// </summary>
    public int RegisterMessage(DateTimeOffset utcNow)
    {
        MessageCount++;
        LastMessageAt = utcNow;
        return MessageCount;
    }

    private static string? NormalizeSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var trimmed = subject.Trim();

        if (trimmed.Length > SubjectMaxLength)
        {
            throw new ArgumentException($"Le sujet tient en {SubjectMaxLength} caractères au plus.", nameof(subject));
        }

        return trimmed;
    }
}
