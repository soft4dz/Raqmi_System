using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Appels d'offres (module 12.5).
///
/// QUATRE CLEFS, ET LA SEPARATION EST LE MODULE. Celui qui enregistre les plis
/// (<c>purchasing.tender.manage</c>) ne doit pas etre celui qui les ouvre
/// (<c>purchasing.tender.open</c>) : sinon il connait les montants avant tout le monde et rien ne
/// l'empeche d'en deposer un de plus. Et celui qui ouvre n'est pas forcement celui qui attribue
/// (<c>purchasing.tender.award</c>) : depouiller est un constat, attribuer est une decision.
///
/// AUCUNE ROUTE NE REND UN MONTANT DE PLI AVANT L'OUVERTURE, quelle que soit la clef detenue. Ce
/// n'est pas l'autorisation qui le garantit mais la projection du service : les montants valent
/// <c>null</c> tant que la consultation n'est pas ouverte. Une clef ne se confond pas avec un
/// calendrier - meme l'administrateur systeme attend l'ouverture.
/// </summary>
internal static class TenderEndpoints
{
    public static RouteGroupBuilder MapTenderEndpoints(this RouteGroupBuilder api)
    {
        var tenders = api.MapGroup("/tenders").WithTags("Appels d'offres");

        tenders.MapGet("", async (
            string? hotelUnitCode,
            TenderStatus? status,
            bool? includeClosed,
            ITenderService service,
            CancellationToken cancellationToken) =>
        {
            var rows = await service.ListAsync(hotelUnitCode, status, includeClosed ?? false, cancellationToken);
            return Results.Ok(rows);
        }).RequireAuthorization(PermissionCatalog.TenderRead);

        tenders.MapGet("/{id:guid}", async (
            Guid id,
            ITenderService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderRead);

        tenders.MapPost("", async (
            CreateTenderRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/tenders/{result.Value.Tender.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapPut("/{id:guid}", async (
            Guid id,
            AmendTenderRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AmendAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapPost("/{id:guid}/lots", async (
            Guid id,
            AddTenderLotRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddLotAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapDelete("/{id:guid}/lots/{lotId:guid}", async (
            Guid id,
            Guid lotId,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RemoveLotAsync(id, lotId, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapPost("/{id:guid}/publish", async (
            Guid id,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.PublishAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapPost("/{id:guid}/bids", async (
            Guid id,
            SubmitTenderBidRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SubmitBidAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        tenders.MapDelete("/{id:guid}/bids/{bidId:guid}", async (
            Guid id,
            Guid bidId,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.WithdrawBidAsync(id, bidId, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        // L'ACTE CENTRAL DU MODULE, et le seul qui n'a pas de retour : apres lui les montants sont
        // lisibles par tous, et plus aucun pli n'est accepte.
        tenders.MapPost("/{id:guid}/open", async (
            Guid id,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.OpenAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderOpen);

        tenders.MapPost("/{id:guid}/lots/{lotId:guid}/award", async (
            Guid id,
            Guid lotId,
            AwardTenderLotRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AwardLotAsync(id, lotId, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderAward);

        tenders.MapPost("/{id:guid}/lots/{lotId:guid}/unsuccessful", async (
            Guid id,
            Guid lotId,
            DeclareLotUnsuccessfulRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeclareLotUnsuccessfulAsync(
                id, lotId, request, httpContext.ToOperationContext(), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderAward);

        tenders.MapPost("/{id:guid}/cancel", async (
            Guid id,
            CancelTenderRequest request,
            ITenderService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CancelAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.TenderManage);

        return api;
    }
}
