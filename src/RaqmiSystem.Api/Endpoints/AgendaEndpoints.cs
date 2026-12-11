using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Mon agenda (module 1.11, docs/reorganisation/14 § 7).
///
/// UNE CLÉ, workspace.agenda.use, semée dans tous les profils. Elle ouvre SES propres événements
/// et rien d'autre : aucune route ne prend un autre compte en paramètre, et un événement d'un
/// autre compte répond 404, administrateur compris. Les échéances de l'ERP rendues par
/// <c>GET /workspace/agenda</c> restent bornées, source par source, par la clé de lecture du
/// module d'origine et par le périmètre d'unités.
///
/// /reminders/due-count est la seule route interrogée périodiquement (toutes les 60 s par le
/// client, décision 2) : un comptage, sans texte.
/// </summary>
internal static class AgendaEndpoints
{
    public static RouteGroupBuilder MapAgendaEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/workspace/agenda").WithTags("Mon agenda");

        // from et to : jours d'Alger, bornes comprises, 93 jours au plus (400 au-delà).
        group.MapGet("", async (
            DateOnly? from,
            DateOnly? to,
            IAgendaService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(from, to, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.AgendaUse);

        group.MapPost("/events", async (
            CalendarEventRequest request,
            IAgendaService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/workspace/agenda/events/{result.Value.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.AgendaUse);

        group.MapPut("/events/{id:guid}", async (
            Guid id,
            CalendarEventRequest request,
            IAgendaService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.AgendaUse);

        group.MapDelete("/events/{id:guid}", async (
            Guid id,
            IAgendaService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.AgendaUse);

        group.MapGet("/reminders/due-count", async (
            IAgendaService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetDueReminderCountAsync(httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.AgendaUse);

        return api;
    }
}
