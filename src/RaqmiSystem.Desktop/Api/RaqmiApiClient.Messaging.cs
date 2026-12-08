using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Messaging;
using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Messagerie interne (module 1.10). Toutes les routes portent sur les conversations du jeton :
/// aucune ne prend un autre compte en paramètre.
/// </summary>
public sealed partial class RaqmiApiClient
{
    private const string MessagingPath = "/api/v1/messaging";

    public async Task<IReadOnlyList<ConversationSummaryResponse>> GetConversationsAsync(
        string apiBaseUrl,
        DocumentSubjectType? linkedSubjectType = null,
        Guid? linkedSubjectId = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = $"{MessagingPath}/conversations";

        if (linkedSubjectType is { } type && linkedSubjectId is { } id)
        {
            path += $"?subjectType={type}&subjectId={id}";
        }

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, path, null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<ConversationSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<ConversationDetailResponse> CreateConversationAsync(
        string apiBaseUrl,
        CreateConversationRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{MessagingPath}/conversations", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<ConversationDetailResponse>(response, cancellationToken);
    }

    public async Task<ConversationDetailResponse> GetConversationAsync(
        string apiBaseUrl,
        Guid conversationId,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{MessagingPath}/conversations/{conversationId}/messages", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<ConversationDetailResponse>(response, cancellationToken);
    }

    public async Task<ConversationMessageResponse> SendMessageAsync(
        string apiBaseUrl,
        Guid conversationId,
        SendMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{MessagingPath}/conversations/{conversationId}/messages", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<ConversationMessageResponse>(response, cancellationToken);
    }

    public async Task<ConversationMessageResponse> WithdrawMessageAsync(
        string apiBaseUrl,
        Guid conversationId,
        Guid messageId,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{MessagingPath}/conversations/{conversationId}/messages/{messageId}/withdraw", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<ConversationMessageResponse>(response, cancellationToken);
    }

    /// <summary>Marque lu jusqu'au message <paramref name="upToSequence"/>, le dernier affiché.</summary>
    public async Task<MessagingUnreadCountResponse> MarkConversationReadAsync(
        string apiBaseUrl,
        Guid conversationId,
        int upToSequence,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = $"{MessagingPath}/conversations/{conversationId}/read?upTo={upToSequence.ToString(CultureInfo.InvariantCulture)}";
        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, path, null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<MessagingUnreadCountResponse>(response, cancellationToken);
    }

    /// <summary>La seule route interrogée toutes les 60 s (décision 2) : deux entiers, aucun texte.</summary>
    public async Task<MessagingUnreadCountResponse> GetMessagingUnreadCountAsync(
        string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{MessagingPath}/unread-count", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<MessagingUnreadCountResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<MessagingRecipientResponse>> GetMessagingRecipientsAsync(
        string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{MessagingPath}/recipients", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<MessagingRecipientResponse[]>(response, cancellationToken);
    }
}
