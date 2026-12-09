using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Sessions de caisse (P1-13). <c>finance.cash_session.read</c> lit ; <c>.operate</c> ouvre,
/// tient et clot SA caisse ; <c>.validate</c> lit toutes les sessions du perimetre, clot une
/// caisse abandonnee et valide la cloture d'un autre ; <c>finance.cash_register.manage</c>
/// parametre les caisses.
/// </summary>
internal static class CashSessionEndpoints
{
    public static RouteGroupBuilder MapCashSessionEndpoints(this RouteGroupBuilder api)
    {
        var registers = api.MapGroup("/treasury/cash-registers").WithTags("Cash registers");

        registers.MapGet("", async (
            string? hotelUnitCode,
            bool? includeInactive,
            ICashSessionService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.ListRegistersAsync(hotelUnitCode, includeInactive == true, cancellationToken)))
            .RequireAuthorization(PermissionCatalog.CashSessionRead);

        registers.MapPost("", async (
            CreateCashRegisterRequest request,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateRegisterAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/treasury/cash-registers/{result.Value.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashRegisterManage);

        registers.MapPut("/{id:guid}", async (
            Guid id,
            UpdateCashRegisterRequest request,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateRegisterAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashRegisterManage);

        var sessions = api.MapGroup("/treasury/cash-sessions").WithTags("Cash sessions");

        sessions.MapGet("", async (
            DateOnly? from,
            DateOnly? to,
            string? hotelUnitCode,
            CashSessionStatus? status,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListSessionsAsync(
                from,
                to,
                hotelUnitCode,
                status,
                httpContext.User.HasPermission(PermissionCatalog.CashSessionValidate),
                httpContext.ToOperationContext(),
                cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashSessionRead);

        // La session ouverte de l'appelant : 204 quand il n'en a pas.
        sessions.MapGet("/current", async (
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var current = await service.GetCurrentAsync(httpContext.ToOperationContext(), cancellationToken);
            return current is null ? Results.NoContent() : Results.Ok(current);
        }).RequireAuthorization(PermissionCatalog.CashSessionOperate);

        // L'etat de caisse : la session, ses lignes par mode et ses encaissements.
        sessions.MapGet("/{id:guid}", async (
            Guid id,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(
                id,
                httpContext.User.HasPermission(PermissionCatalog.CashSessionValidate),
                httpContext.ToOperationContext(),
                cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashSessionRead);

        sessions.MapPost("", async (
            OpenCashSessionRequest request,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.OpenAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/treasury/cash-sessions/{result.Value.Session.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashSessionOperate);

        // Le caissier clot sa session ; un valideur peut clore celle d'un autre (caisse abandonnee).
        sessions.MapPost("/{id:guid}/close", async (
            Guid id,
            CloseCashSessionRequest request,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var canCloseForOthers = httpContext.User.HasPermission(PermissionCatalog.CashSessionValidate);

            if (!canCloseForOthers && !httpContext.User.HasPermission(PermissionCatalog.CashSessionOperate))
            {
                return Results.Forbid();
            }

            var result = await service.CloseAsync(id, request, canCloseForOthers, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashSessionRead);

        sessions.MapPost("/{id:guid}/validate", async (
            Guid id,
            ValidateCashSessionRequest request,
            ICashSessionService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ValidateAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CashSessionValidate);

        return api;
    }
}
