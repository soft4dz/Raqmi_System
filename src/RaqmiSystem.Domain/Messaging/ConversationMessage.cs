namespace RaqmiSystem.Domain.Messaging;

/// <summary>
/// Un message. Texte seul en v1, 4 000 caractères au plus, avec des liens facultatifs vers des
/// pièces de la GED (<see cref="ConversationMessageDocument"/>).
///
/// UN MESSAGE ENVOYÉ NE SE MODIFIE PAS ET NE SE SUPPRIME PAS (§ 6). Son auteur peut le RETIRER :
/// le texte est effacé, la ligne reste à son rang avec l'heure du retrait, et le fil affiche
/// « message retiré ». Corriger un message, c'est en envoyer un autre.
/// </summary>
public sealed class ConversationMessage
{
    public const int BodyMaxLength = 4000;

    private ConversationMessage()
    {
    }

    public ConversationMessage(Guid conversationId, int sequence, Guid authorUserId, string? body, DateTimeOffset utcNow)
    {
        if (conversationId == Guid.Empty || authorUserId == Guid.Empty)
        {
            throw new ArgumentException("La conversation et l'auteur sont obligatoires.");
        }

        if (sequence <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), "Le rang d'un message commence à 1.");
        }

        ConversationId = conversationId;
        Sequence = sequence;
        AuthorUserId = authorUserId;
        Body = NormalizeBody(body);
        SentAt = utcNow;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ConversationId { get; private set; }

    /// <summary>Rang dans la conversation, à partir de 1, sans trou.</summary>
    public int Sequence { get; private set; }

    public Guid AuthorUserId { get; private set; }

    /// <summary>Le texte ; nul une fois le message retiré.</summary>
    public string? Body { get; private set; }

    public DateTimeOffset SentAt { get; private set; }

    public DateTimeOffset? WithdrawnAt { get; private set; }

    public bool IsWithdrawn => WithdrawnAt is not null;

    /// <summary>
    /// Valide un texte de message sans le construire : vide ou trop long, il est refusé avec le
    /// message qu'on montrera à l'utilisateur.
    /// </summary>
    public static string NormalizeBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException("Le message est vide.", nameof(body));
        }

        var trimmed = body.Trim();

        if (trimmed.Length > BodyMaxLength)
        {
            throw new ArgumentException(
                $"Un message tient en {BodyMaxLength} caractères au plus ({trimmed.Length} saisis) : envoyez-le en deux fois.",
                nameof(body));
        }

        return trimmed;
    }

    /// <summary>
    /// Retire le message. Seul son auteur le peut, et une fois : le second retrait dit l'état à
    /// qui croit encore pouvoir agir.
    /// </summary>
    public void Withdraw(Guid actorUserId, DateTimeOffset utcNow)
    {
        if (actorUserId != AuthorUserId)
        {
            throw new UnauthorizedAccessException("Seul l'auteur d'un message peut le retirer.");
        }

        if (IsWithdrawn)
        {
            throw new InvalidOperationException("Ce message est déjà retiré.");
        }

        Body = null;
        WithdrawnAt = utcNow;
    }
}
