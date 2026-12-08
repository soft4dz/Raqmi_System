namespace RaqmiSystem.Domain.Messaging;

/// <summary>
/// Lien d'un message vers une pièce de la GED, déjà accessible à tous les participants au moment
/// de l'envoi (§ 6). La référence et le titre sont recopiés : le fil se relit sans dépendre de
/// la GED, et le lien ne donne aucun accès de plus - ouvrir la pièce reste une affaire de la GED,
/// avec ses propres droits.
///
/// Pas de clé étrangère vers la pièce : sa conservation suit ses propres règles, et le fil d'une
/// conversation ne doit pas retenir un document que la GED a le droit de purger.
/// </summary>
public sealed class ConversationMessageDocument
{
    /// <summary>Au plus cinq pièces par message : au-delà, c'est un dossier, pas un message.</summary>
    public const int MaxPerMessage = 5;

    private ConversationMessageDocument()
    {
    }

    public ConversationMessageDocument(Guid messageId, Guid documentId, string documentReference, string documentTitle)
    {
        if (messageId == Guid.Empty || documentId == Guid.Empty)
        {
            throw new ArgumentException("Le message et la pièce sont obligatoires.");
        }

        MessageId = messageId;
        DocumentId = documentId;
        DocumentReference = documentReference;
        DocumentTitle = documentTitle;
    }

    public Guid MessageId { get; private set; }

    public Guid DocumentId { get; private set; }

    public string DocumentReference { get; private set; } = string.Empty;

    public string DocumentTitle { get; private set; } = string.Empty;
}
