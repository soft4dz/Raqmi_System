using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Ecritures automatiques (P1-6) et etats financiers SCF.
///
/// MEMES TROIS CLES QUE L'ALIMENTATION DU LOT 5 : lire (finance.posting.read), decider des comptes
/// (finance.posting.configure), declencher un passage (finance.posting.run). Le passage periodique
/// du serveur n'a besoin d'aucune : il tourne au nom du systeme.
///
/// Les etats financiers se lisent avec la cle de lecture de la comptabilite : ils ne montrent rien
/// que la balance ne montre deja.
/// </summary>
internal static class AutomaticPostingEndpoints
{
    public static RouteGroupBuilder MapAutomaticPostingEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/accounting/automatic").WithTags("Écritures automatiques");

        group.MapGet("/settings", async (IAutomaticPostingService service, CancellationToken ct) =>
            (await service.GetSettingsAsync(ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        group.MapPut("/settings", async (SaveAutomaticPostingSettingsRequest request, IAutomaticPostingService service, HttpContext http, CancellationToken ct) =>
            (await service.SaveSettingsAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingConfigure);

        group.MapGet("/pending", async (string? hotelUnitCode, IAutomaticPostingService service, CancellationToken ct) =>
            (await service.GetPendingAsync(hotelUnitCode, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        group.MapGet("/postings", async (DateOnly from, DateOnly to, string? hotelUnitCode, IAutomaticPostingService service, CancellationToken ct) =>
            (await service.GetPostingsAsync(from, to, hotelUnitCode, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        group.MapPost("/run", async (string? hotelUnitCode, IAutomaticPostingService service, HttpContext http, CancellationToken ct) =>
            (await service.RunAsync(hotelUnitCode, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRun);

        var statements = api.MapGroup("/accounting/statements").WithTags("États financiers SCF");

        statements.MapGet("/balance-sheet", async (DateOnly asOf, IFinancialStatementService service, CancellationToken ct) =>
            Results.Ok(await service.GetBalanceSheetAsync(asOf, ct)))
            .RequireAuthorization(PermissionCatalog.FinanceAccountingRead);

        statements.MapGet("/income-statement", async (DateOnly? from, DateOnly to, IFinancialStatementService service, CancellationToken ct) =>
            Results.Ok(await service.GetIncomeStatementAsync(from, to, ct)))
            .RequireAuthorization(PermissionCatalog.FinanceAccountingRead);

        return api;
    }
}
