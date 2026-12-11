using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Settings;

namespace RaqmiSystem.Api.Endpoints;

internal static class AuditEndpoints
{
    public static RouteGroupBuilder MapAuditEndpoints(this RouteGroupBuilder api)
    {
        var audit = api.MapGroup("/audit")
            .WithTags("Audit");

        audit.MapGet("", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            Guid? userId,
            string? action,
            int? page,
            int? pageSize,
            IAuditQueryService service,
            CancellationToken cancellationToken) =>
        {
            var resolvedPage = page ?? 1;
            var resolvedPageSize = pageSize ?? 50;

            if (resolvedPage < 1)
            {
                return Results.BadRequest(new ErrorResponse("Page must be a positive number."));
            }

            if (resolvedPageSize < 1)
            {
                return Results.BadRequest(new ErrorResponse("Page size must be a positive number."));
            }

            if (from.HasValue && to.HasValue && from > to)
            {
                return Results.BadRequest(new ErrorResponse("The from date cannot be after the to date."));
            }

            var result = await service.SearchAsync(from, to, userId, action, resolvedPage, resolvedPageSize, cancellationToken);
            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.AuditRead);

        // Purge is a data-destructive, retention-policy operation, so it is gated behind the same
        // permission as the security seed command rather than the read-only audit.read.
        // The server enforces the same floor as the retention setting
        // (ApplicationSettings.MinimumAuditRetentionDays): the desktop already refused less, but a
        // direct call could empty the trail down to yesterday. The purge is itself audited.
        audit.MapPost("/purge", async (
            int? olderThanDays,
            IAuditQueryService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // Same bounds as the retention setting the desktop pre-fills from. Below the floor the
            // trail is useless for a control; above the ceiling the value is a typo, and a huge
            // one made DateTimeOffset.AddDays throw (500 instead of 400).
            if (olderThanDays is null
                || olderThanDays < ApplicationSettings.MinimumAuditRetentionDays
                || olderThanDays > ApplicationSettings.MaximumAuditRetentionDays)
            {
                return Results.BadRequest(new ErrorResponse(
                    $"olderThanDays must be between {ApplicationSettings.MinimumAuditRetentionDays} and {ApplicationSettings.MaximumAuditRetentionDays} days: a shorter audit trail is useless for a control."));
            }

            var threshold = DateTimeOffset.UtcNow.AddDays(-olderThanDays.Value);
            var deletedCount = await service.PurgeOlderThanAsync(threshold, httpContext.ToOperationContext(), cancellationToken);

            return Results.Ok(new AuditPurgeResponse(deletedCount, threshold));
        }).RequireAuthorization(PermissionCatalog.SecuritySeed);

        return api;
    }
}
