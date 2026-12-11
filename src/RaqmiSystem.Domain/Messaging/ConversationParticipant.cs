namespace RaqmiSystem.Domain.Messaging;

/// <summary>
/// Un participant d'une conversation, et sa marque de lecture : le rang du dernier message lu
/// (accusé de lecture par participant, § 6). Seuls les participants lisent une conversation ;
/// aucun administrateur ne s'y ajoute (décision 5).
/// </summary>
public sealed class ConversationParticipant
{
    private ConversationParticipant()
    {
    }

    public ConversationParticipant(Guid conversationId, Guid userId, DateTimeOffset utcNow)
    {
        if (conversationId == Guid.Empty || userId == Guid.Empty)
        {
            throw new ArgumentException("La conversation et le compte sont obligatoires.");
        }

        ConversationId = conversationId;
        UserId = userId;
        JoinedAt = utcNow;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ConversationId { get; private set; }

    public Guid UserId { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    /// <summary>Rang du dernier message lu ; zéro tant que rien n'est lu.</summary>
    public int LastReadSequence { get; private set; }

    public DateTimeOffset? LastReadAt { get; private set; }

    /// <summary>
    /// Avance la marque de lecture, jamais ne la recule : ouvrir un vieux fil sur un second poste
    /// ne doit pas faire redevenir « non lus » des messages déjà lus sur le premier.
    /// </summary>
    /// <returns>Vrai si la marque a bougé.</returns>
    public bool MarkReadUpTo(int sequence, DateTimeOffset utcNow)
    {
        if (sequence <= LastReadSequence)
        {
            return false;
        }

        LastReadSequence = sequence;
        LastReadAt = utcNow;
        return true;
    }
}
