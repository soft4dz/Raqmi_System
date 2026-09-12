using RaqmiSystem.Application.Integrations;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Integrations;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Materiels declares (module 13.5).
///
/// CE MODULE NE PILOTE RIEN. Aucune route n'ouvre une porte, ne compose un numero, n'envoie un
/// ticket ni n'encode une carte : chacun de ces gestes suppose le protocole proprietaire d'un
/// constructeur, sous licence, et le produit n'en detient aucun. Ce qu'il offre : le REGISTRE de
/// ce qui est installe, un ESSAI DE JOIGNABILITE pour les materiels reseau, et la MAIN COURANTE de
/// ces essais - de quoi dire a un installateur « la serrure du 204 ne repond plus depuis mardi ».
///
/// DEUX CLEFS SEULEMENT, la ou les appels d'offres en demandent quatre : il n'y a ici aucun geste
/// engageant a separer d'une simple saisie. Declarer un materiel n'engage pas d'argent et ne
/// decide de rien.
/// </summary>
internal static class DeviceEndpoints
{
    public static RouteGroupBuilder MapDeviceEndpoints(this RouteGroupBuilder api)
    {
        var devices = api.MapGroup("/devices").WithTags("Materiels");

        devices.MapGet("", async (
            string? hotelUnitCode,
            DeviceKind? kind,
            bool? includeRetired,
            IDeviceService service,
            CancellationToken cancellationToken) =>
        {
            var rows = await service.ListAsync(hotelUnitCode, kind, includeRetired ?? false, cancellationToken);
            return Results.Ok(rows);
        }).RequireAuthorization(PermissionCatalog.DeviceRead);

        devices.MapGet("/{id:guid}", async (
            Guid id,
            IDeviceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceRead);

        devices.MapPost("", async (
            DeclareDeviceRequest request,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeclareAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/devices/{result.Value.Device.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        devices.MapPut("/{id:guid}", async (
            Guid id,
            AmendDeviceRequest request,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AmendAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        // Une VRAIE tentative de connexion TCP, pas un ping - un hote allume dont le service est
        // mort repond au ping. Refusee pour un port serie ou USB : celui-ci est branche sur le
        // POSTE, le serveur ne peut pas l'atteindre, et un « joignable » invente serait pire que
        // pas d'essai du tout.
        devices.MapPost("/{id:guid}/probe", async (
            Guid id,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ProbeAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        devices.MapPost("/{id:guid}/observations", async (
            Guid id,
            RecordDeviceObservationRequest request,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RecordObservationAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        devices.MapPost("/{id:guid}/retire", async (
            Guid id,
            RetireDeviceRequest request,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RetireAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        devices.MapPost("/{id:guid}/restore", async (
            Guid id,
            IDeviceService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RestoreAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DeviceManage);

        return api;
    }
}
