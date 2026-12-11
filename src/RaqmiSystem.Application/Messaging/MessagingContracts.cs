using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Application.Messaging;

/// <summary>
/// Une conversation dans la liste : ce qu'il faut pour la reconnaître et savoir s'il faut
/// l'ouvrir. L'aperçu est le début du dernier message - seul un participant reçoit cette ligne.
/// </summary>
public sealed record ConversationSummaryResponse(
    Guid Id,
    string? Subject,
    DocumentSubjectType? LinkedSubjectType,
    Guid? LinkedSubjectId,
    string? LinkedSubjectReference,
    IReadOnlyList<string> ParticipantDisplayNames,
    int MessageCount,
    int UnreadCount,
    DateTimeOffset LastMessageAt,
    string? LastMessagePreview,
    string? LastMessageAuthorDisplayName);

public sealed record ConversationParticipantResponse(
    string UserName,
    string DisplayName,
    bool IsActive,
    bool IsCurrentUser,
    int LastReadSequence,
    DateTimeOffset? LastReadAt);

public sealed record MessageDocumentLinkResponse(
    Guid DocumentId,
    string Reference,
    string Title);

/// <summary>
/// Un message du fil. Retiré, il n'a plus ni texte ni pièces : seuls restent son rang, son
/// auteur et les deux heures. <see cref="ReadByCount"/> compte les AUTRES participants dont la
/// marque de lecture a atteint ce message (accusé de lecture).
/// </summary>
public sealed record ConversationMessageResponse(
    Guid Id,
    int Sequence,
    string AuthorUserName,
    string AuthorDisplayName,
    bool IsMine,
    string? Body,
    DateTimeOffset SentAt,
    DateTimeOffset? WithdrawnAt,
    IReadOnlyList<MessageDocumentLinkResponse> Documents,
    int ReadByCount,
    bool CanWithdraw);

/// <summary>Le fil complet d'une conversation, pour un participant.</summary>
public sealed record ConversationDetailResponse(
    ConversationSummaryResponse Conversation,
    IReadOnlyList<ConversationParticipantResponse> Participants,
    IReadOnlyList<ConversationMessageResponse> Messages);

/// <param name="RecipientUserNames">Un ou plusieurs comptes actifs ; l'auteur s'y ajoute de lui-même.</param>
/// <param name="Subject">Facultatif.</param>
/// <param name="Body">Le premier message : une conversation ne naît jamais vide.</param>
/// <param name="LinkedSubjectType">« Discuter de ce dossier » : le type du dossier, avec son identifiant.</param>
/// <param name="DocumentReferences">Références de pièces de la GED accessibles à tous les participants.</param>
public sealed record CreateConversationRequest(
    IReadOnlyList<string>? RecipientUserNames,
    string? Subject,
    string? Body,
    DocumentSubjectType? LinkedSubjectType = null,
    Guid? LinkedSubjectId = null,
    IReadOnlyList<string>? DocumentReferences = null);

public sealed record SendMessageRequest(
    string? Body,
    IReadOnlyList<string>? DocumentReferences = null);

/// <summary>Le compteur de la barre latérale et de « Mon espace », seule chose interrogée toutes les 60 s.</summary>
public sealed record MessagingUnreadCountResponse(
    int UnreadMessages,
    int UnreadConversations);

/// <summary>Un destinataire proposable : tout compte actif (décision 6), sauf soi-même.</summary>
public sealed record MessagingRecipientResponse(
    string UserName,
    string DisplayName);
