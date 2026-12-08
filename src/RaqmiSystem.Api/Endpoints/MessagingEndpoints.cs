using RaqmiSystem.Application.Messaging;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Messagerie interne (module 1.10, docs/reorganisation/14 § 6).
///
/// UNE CLE, messaging.conversation.use, semee dans tous les profils. Elle ouvre SES propres
/// conversations et rien d'autre : aucune route ne prend un autre compte en parametre, et une
/// conversation dont l'appelant n'est pas participant repond 404, administrateur compris
/// (decision 5). La cle ne se cumule avec aucune autre pour lire les messages d'autrui.
///
/// /unread-count est la seule route interrogee periodiquement (toutes les 60 s par le client,
/// decision 2) : une requete de comptage, sans texte.
/// </summary>
internal static class MessagingEndpoints
{
    public static RouteGroupBuilder MapMessagingEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/messaging").WithTags("Messagerie interne");

        group.MapGet("/conversations", async (
            DocumentSubjectType? subjectType,
            Guid? subjectId,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListAsync(subjectType, subjectId, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapPost("/conversations", async (
            CreateConversationRequest request,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/messaging/conversations/{result.Value.Conversation.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapGet("/conversations/{id:guid}/messages", async (
            Guid id,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapPost("/conversations/{id:guid}/messages", async (
            Guid id,
            SendMessageRequest request,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SendAsync(id, request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/messaging/conversations/{id}/messages", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapPost("/conversations/{id:guid}/messages/{messageId:guid}/withdraw", async (
            Guid id,
            Guid messageId,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.WithdrawAsync(id, messageId, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        // upTo facultatif : le rang du dernier message AFFICHE, pour ne pas marquer lu un message
        // arrive entre l'affichage et l'appel. Sans lui, tout le fil est marque lu.
        group.MapPost("/conversations/{id:guid}/read", async (
            Guid id,
            int? upTo,
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.MarkReadAsync(id, upTo, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapGet("/unread-count", async (
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetUnreadCountAsync(httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        group.MapGet("/recipients", async (
            IMessagingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListRecipientsAsync(httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.MessagingUse);

        return api;
    }
}
