using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Alertes et notifications (module 25.2).
///
/// LA BOITE EST PERSONNELLE, et les routes le sont donc aussi : aucune ne prend de destinataire en
/// parametre. On ouvre SA boite, on ecarte SON alerte, on marque SA notification lue. Une route qui
/// accepterait un nom permettrait de lire - ou de vider - la boite de quelqu'un d'autre.
///
/// AUCUNE ROUTE NE DEPOSE UNE NOTIFICATION. C'est delibere : notifier n'est pas un geste
/// d'utilisateur, c'est la consequence d'un geste metier. Les modules passent par
/// <c>INotificationDispatcher</c>, qui n'est pas expose - sinon n'importe qui pourrait ecrire dans
/// la boite de n'importe qui, sans qu'aucun fait ne se soit produit.
///
/// LE FILTRE DE DROIT EST DANS LE SERVICE, pas ici : la boite agrege SEPT sources appartenant a
/// sept modules, et une seule politique de route ne peut pas exprimer sept conditions. Le service
/// retire source par source ce que l'appelant n'a pas le droit de voir.
/// </summary>
internal static class AlertEndpoints
{
    public static RouteGroupBuilder MapAlertEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/alerts").WithTags("Alertes & notifications");

        group.MapGet("", async (
            bool? includeDismissed,
            bool? includeRead,
            IAlertService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.GetInboxAsync(
                includeDismissed ?? false, includeRead ?? false, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        group.MapPost("/dismissals", async (
            DismissAlertRequest body, IAlertService service, HttpContext http, CancellationToken ct) =>
            (await service.DismissAsync(body, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        group.MapPost("/restorations", async (
            DismissAlertRequest body, IAlertService service, HttpContext http, CancellationToken ct) =>
            (await service.RestoreAsync(body.AlertKey, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        group.MapPost("/notifications/{id:guid}/read", async (
            Guid id, IAlertService service, HttpContext http, CancellationToken ct) =>
            (await service.MarkReadAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        group.MapPost("/notifications/read-all", async (
            IAlertService service, HttpContext http, CancellationToken ct) =>
            (await service.MarkAllReadAsync(http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        group.MapGet("/preferences", async (IAlertService service, CancellationToken ct) =>
            (await service.GetPreferencesAsync(ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertRead);

        // REGLER est separe de CONSULTER : le delai de prevenance d'un preavis engage
        // l'etablissement, et le baisser ferait rater des denonciations sans que personne comprenne.
        group.MapPost("/preferences/{sourceKind}", async (
            AlertSourceKind sourceKind,
            UpdateAlertPreferenceRequest body,
            IAlertService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.UpdatePreferenceAsync(sourceKind, body, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.AlertConfigure);

        return api;
    }
}
