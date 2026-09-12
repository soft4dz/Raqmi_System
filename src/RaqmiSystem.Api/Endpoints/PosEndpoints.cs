using RaqmiSystem.Application.Pos;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Le point de vente.
///
/// LES CINQ CLES NE SE RECOUVRENT PAS, ET C'EST VOULU. <c>fnb.pos.read</c> consulte ;
/// <c>fnb.pos.manage</c> prend les commandes ; <c>fnb.pos.prepare</c> avance les bons au poste ;
/// <c>fnb.pos.settle</c> encaisse ; <c>fnb.cash_session.manage</c> ouvre et cloture le tiroir.
/// Un serveur n'encaisse pas, un caissier ne declare pas son propre ecart de caisse : c'est la
/// separation des taches du metier, portee par les cles plutot que par une consigne orale.
///
/// LE PERIMETRE D'UNITE N'EST PAS PORTE ICI. Ces routes designent un point de vente par son
/// identifiant, jamais par un code d'unite : le filtre d'API ne peut donc rien en dire. C'est
/// <c>PosService</c> qui filtre CHACUNE de ses requetes sur le perimetre du jeton
/// (<c>ICurrentUnitScope</c>), listes comme acces par identifiant.
/// </summary>
internal static class PosEndpoints
{
    public static RouteGroupBuilder MapPosEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/pos").WithTags("POS");

        MapOutletEndpoints(group);
        MapOrderEndpoints(group);
        MapCashSessionEndpoints(group);

        return api;
    }

    private static void MapOutletEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/outlets", async (
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOutletsAsync(cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapPost("/outlets", async (
            CreatePosOutletRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateOutletAsync(request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosConfigure);

        group.MapGet("/outlets/{outletId:guid}/tables", async (
            Guid outletId,
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetTablesAsync(outletId, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapPut("/outlets/{outletId:guid}/tables", async (
            Guid outletId,
            UpsertPosTableRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpsertTableAsync(outletId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosConfigure);

        group.MapGet("/outlets/{outletId:guid}/products", async (
            Guid outletId,
            bool? includeInactive,
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetProductsAsync(outletId, includeInactive ?? false, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapPost("/outlets/{outletId:guid}/products", async (
            Guid outletId,
            CreatePosProductRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateProductAsync(outletId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosConfigure);
    }

    private static void MapOrderEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/outlets/{outletId:guid}/orders", async (
            Guid outletId,
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOrdersAsync(outletId, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapPost("/outlets/{outletId:guid}/orders", async (
            Guid outletId,
            OpenPosOrderRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.OpenOrderAsync(outletId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosManage);

        group.MapPost("/orders/{orderId:guid}/lines", async (
            Guid orderId,
            AddPosLineRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddLineAsync(orderId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosManage);

        group.MapPost("/orders/{orderId:guid}/send", async (
            Guid orderId,
            ServePosOrderRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SendLinesAsync(orderId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosManage);

        group.MapPost("/orders/{orderId:guid}/lines/{lineId:guid}/status", async (
            Guid orderId,
            Guid lineId,
            PosLineTransitionRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AdvanceLineAsync(orderId, lineId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosPrepare);

        group.MapPost("/orders/{orderId:guid}/serve", async (
            Guid orderId,
            ServePosOrderRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ServeOrderAsync(orderId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosManage);

        group.MapPost("/orders/{orderId:guid}/settle", async (
            Guid orderId,
            SettlePosOrderRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SettleOrderAsync(orderId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosSettle);

        group.MapPost("/orders/{orderId:guid}/cancel", async (
            Guid orderId,
            CancelPosOrderRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CancelOrderAsync(orderId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosManage);
    }

    private static void MapCashSessionEndpoints(RouteGroupBuilder group)
    {
        // Caisse fermee n'est pas une erreur : c'est l'etat normal d'un point de vente hors
        // service. La route rend donc 200 avec un corps nul, et non 404 - un 404 pousserait le
        // client a traiter la fermeture comme une panne.
        group.MapGet("/outlets/{outletId:guid}/cash-session", async (
            Guid outletId,
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOpenSessionAsync(outletId, cancellationToken);

            if (!result.Succeeded)
            {
                return result.ToHttpResult();
            }

            // LE LITTERAL « null » EST ECRIT A LA MAIN, ET C'EST NECESSAIRE. ASP.NET Core
            // court-circuite sur une valeur nulle - Results.Ok(null) COMME Results.Json(null)
            // n'ecrivent AUCUN corps - et le client, qui attend du JSON, tombe alors sur une
            // chaine vide. Le defaut a ete trouve a la premiere ouverture reelle de l'ecran, pas
            // par les tests : ils lisaient le corps en texte et acceptaient le vide.
            return result.Value is null
                ? Results.Content("null", "application/json")
                : Results.Ok(result.Value);
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapGet("/outlets/{outletId:guid}/cash-sessions", async (
            Guid outletId,
            IPosService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetSessionHistoryAsync(outletId, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosRead);

        group.MapPost("/outlets/{outletId:guid}/cash-session", async (
            Guid outletId,
            OpenPosCashSessionRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.OpenSessionAsync(outletId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosCashSession);

        group.MapPost("/outlets/{outletId:guid}/cash-session/close", async (
            Guid outletId,
            ClosePosCashSessionRequest request,
            IPosService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CloseSessionAsync(outletId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.PosCashSession);
    }
}
