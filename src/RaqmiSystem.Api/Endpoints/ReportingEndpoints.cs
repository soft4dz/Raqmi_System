using System.Security.Claims;
using RaqmiSystem.Application.Reporting;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Reporting;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Automatic reports: the code-defined catalog, parameterized executions and the execution
/// journal.
///
/// A single permission guards the whole module: "reports.read". Running a report IS a read (it
/// creates no business data - the journal line is a trace, like an audit row), and the journal
/// itself answers "who pulled what", which the same population that runs reports must be able
/// to consult. No superfluous admin key.
///
/// reports.read ouvre le MODULE, pas les modules sources : un rapport dont la definition porte
/// une <see cref="ReportDefinition.SourceReadPermission"/> (encaissements : tresorerie ; balance
/// agee : creances) n'est ni liste au catalogue ni executable (403) pour un appelant qui ne
/// detient pas cette cle - sinon le rapport serait un chemin detourne vers des chiffres que la
/// route du module refuserait.
/// </summary>
internal static class ReportingEndpoints
{
    public static RouteGroupBuilder MapReportingEndpoints(this RouteGroupBuilder api)
    {
        var reporting = api.MapGroup("/reporting")
            .WithTags("Reporting");

        reporting.MapGet("/catalog", (ClaimsPrincipal user, IReportingService service) =>
        {
            var visible = service.GetCatalog()
                .Where(report => CanReadSource(user, ReportCatalog.Find(report.Code)))
                .ToArray();

            return Results.Ok(visible);
        }).RequireAuthorization(PermissionCatalog.ReportsRead);

        reporting.MapPost("/run", async (
            RunReportRequest request,
            IReportingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // Un code inconnu reste l'affaire du service (404) ; un rapport connu dont le module
            // source n'est pas lisible est refuse AVANT toute execution, donc sans journal.
            if (!CanReadSource(httpContext.User, ReportCatalog.Find(request.Code)))
            {
                return Results.Forbid();
            }

            var result = await service.RunAsync(request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.ReportsRead);

        reporting.MapGet("/executions", async (
            string? reportCode,
            IReportingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListExecutionsAsync(reportCode, cancellationToken);
            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.ReportsRead);

        return api;
    }

    /// <summary>
    /// L'appelant lit-il le module source du rapport ? Vrai pour un rapport sans exigence propre
    /// et pour un code inconnu (que le service refusera lui-meme).
    /// </summary>
    private static bool CanReadSource(ClaimsPrincipal user, ReportDefinition? definition)
    {
        return definition?.SourceReadPermission is not { } permission
            || user.HasPermission(permission);
    }
}
