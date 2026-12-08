using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Application.Messaging;

/// <summary>
/// Messagerie interne (module 1.10, docs/reorganisation/14 § 6).
///
/// Tout passe par l'appelant : on ne lit, n'écrit et ne marque comme lues que SES conversations.
/// Une conversation dont l'appelant n'est pas participant n'existe pas pour lui (404), qu'il
/// soit administrateur ou non (décision 5) : aucune méthode ne prend un autre compte en
/// paramètre.
/// </summary>
public interface IMessagingService
{
    /// <summary>
    /// Les conversations de l'appelant, non lues en tête puis de la plus récente à la plus
    /// ancienne ; filtrées sur un dossier quand <paramref name="linkedSubjectType"/> et
    /// <paramref name="linkedSubjectId"/> sont donnés.
    /// </summary>
    Task<ApplicationResult<IReadOnlyList<ConversationSummaryResponse>>> ListAsync(
        DocumentSubjectType? linkedSubjectType,
        Guid? linkedSubjectId,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ConversationDetailResponse>> CreateAsync(
        CreateConversationRequest request,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ConversationDetailResponse>> GetAsync(
        Guid conversationId,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ConversationMessageResponse>> SendAsync(
        Guid conversationId,
        SendMessageRequest request,
        OperationContext actor,
        CancellationToken cancellationToken);

    /// <summary>
    /// Avance la marque de lecture de l'appelant jusqu'à <paramref name="upToSequence"/>, ou
    /// jusqu'au dernier message s'il est nul. Ne recule jamais.
    /// </summary>
    Task<ApplicationResult<MessagingUnreadCountResponse>> MarkReadAsync(
        Guid conversationId,
        int? upToSequence,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ConversationMessageResponse>> WithdrawAsync(
        Guid conversationId,
        Guid messageId,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MessagingUnreadCountResponse>> GetUnreadCountAsync(
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<IReadOnlyList<MessagingRecipientResponse>>> ListRecipientsAsync(
        OperationContext actor,
        CancellationToken cancellationToken);
}
