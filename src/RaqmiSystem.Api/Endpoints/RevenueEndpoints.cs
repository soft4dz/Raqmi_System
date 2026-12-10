using RaqmiSystem.Application.Common;
using RaqmiSystem.Domain.Organization;
using System.Globalization;
using RaqmiSystem.Application.Revenue;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Api.Endpoints;

internal static class RevenueEndpoints
{
    public static RouteGroupBuilder MapRevenueEndpoints(this RouteGroupBuilder api)
    {
        MapDailyRevenueEndpoints(api);
        MapRevenueCategoryEndpoints(api);
        return api;
    }

    private static void MapDailyRevenueEndpoints(RouteGroupBuilder api)
    {
        var revenue = api.MapGroup("/revenue/daily")
            .WithTags("Daily revenue");

        revenue.MapGet("", async (
            DateOnly? from,
            DateOnly? to,
            string? hotelUnitCode,
            string? status,
            IDailyRevenueService service,
            CancellationToken cancellationToken) =>
        {
            if (from.HasValue && to.HasValue && from > to)
            {
                return Results.BadRequest(new ErrorResponse("The from date cannot be after the to date."));
            }

            if (!TryParseStatus(status, out var parsedStatus, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.ListAsync(from, to, hotelUnitCode, parsedStatus, cancellationToken);
            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.RevenueRead);

        revenue.MapGet("/summary", async (
            DateOnly? from,
            DateOnly? to,
            string? hotelUnitCode,
            string? status,
            IDailyRevenueService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseStatus(status, out var parsedStatus, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetSummaryAsync(from, to, hotelUnitCode, parsedStatus, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueRead);

        revenue.MapGet("/dashboard", async (
            string? date,
            System.Security.Claims.ClaimsPrincipal user,
            IDailyRevenueService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseBusinessDate(date, out var businessDate, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            // Restreint au perimetre d'unites de l'appelant (Mon Espace lit cette route).
            var result = await service.GetUnitDashboardAsync(businessDate, cancellationToken, user.GetUnitScope());
            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        revenue.MapGet("/{id:guid}", async (
            Guid id,
            IDailyRevenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueRead);

        revenue.MapPost("", async (
            CreateDailyRevenueRequest request,
            IDailyRevenueService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/revenue/daily/{result.Value.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);

        revenue.MapPut("/{id:guid}", async (
            Guid id,
            UpdateDailyRevenueRequest request,
            IDailyRevenueService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);

        revenue.MapPost("/{id:guid}/submit", async (
            Guid id,
            IDailyRevenueService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SubmitAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);

        revenue.MapPost("/{id:guid}/validate", async (
            Guid id,
            IDailyRevenueService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ValidateAsync(id, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueValidate);

        revenue.MapPost("/{id:guid}/reject", async (
            Guid id,
            RejectDailyRevenueRequest request,
            IDailyRevenueService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RejectAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueValidate);
    }

    /// <summary>
    /// Paramétrage des catégories de recettes. La lecture relève de revenue.read (les écrans de
    /// saisie en ont besoin pour se construire) ; le paramétrage relève de revenue.write - pas
    /// de clé nouvelle : qui peut saisir les recettes d'une entreprise peut en nommer les
    /// catégories.
    /// </summary>
    private static void MapRevenueCategoryEndpoints(RouteGroupBuilder api)
    {
        var categories = api.MapGroup("/revenue/categories")
            .WithTags("Revenue categories");

        categories.MapGet("", async (
            string? sector,
            string? hotelUnitCode,
            bool? includeInactive,
            IRevenueCategoryService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseSector(sector, out var parsedSector, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.ListAsync(parsedSector, hotelUnitCode, includeInactive == true, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueRead);

        categories.MapGet("/{code}", async (
            string code,
            IRevenueCategoryService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(code, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueRead);

        categories.MapPost("", async (
            CreateRevenueCategoryRequest request,
            IRevenueCategoryService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/revenue/categories/{result.Value.Code}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);

        categories.MapPut("/{code}", async (
            string code,
            UpdateRevenueCategoryRequest request,
            IRevenueCategoryService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(code, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);

        categories.MapDelete("/{code}", async (
            string code,
            IRevenueCategoryService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteAsync(code, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded
                ? Results.NoContent()
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RevenueWrite);
    }

    private static bool TryParseStatus(string? status, out DailyRevenueStatus? parsedStatus, out string error)
    {
        parsedStatus = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(status))
        {
            return true;
        }

        if (Enum.TryParse<DailyRevenueStatus>(status.Trim(), ignoreCase: true, out var value) &&
            Enum.IsDefined(value))
        {
            parsedStatus = value;
            return true;
        }

        error = "Daily revenue status must be Draft, Submitted, Validated or Rejected.";
        return false;
    }

    private static bool TryParseSector(string? sector, out BusinessSector? parsedSector, out string error)
    {
        parsedSector = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(sector))
        {
            return true;
        }

        if (Enum.TryParse<BusinessSector>(sector.Trim(), ignoreCase: true, out var value) &&
            Enum.IsDefined(value))
        {
            parsedSector = value;
            return true;
        }

        error = "Business sector must be one of: " + string.Join(", ", Enum.GetNames<BusinessSector>()) + ".";
        return false;
    }

    private static bool TryParseBusinessDate(string? date, out DateOnly businessDate, out string error)
    {
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(date))
        {
            businessDate = BusinessClock.Today();
            return true;
        }

        if (DateOnly.TryParse(date.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out businessDate))
        {
            return true;
        }

        error = "The date must be a valid date (yyyy-MM-dd).";
        return false;
    }
}
