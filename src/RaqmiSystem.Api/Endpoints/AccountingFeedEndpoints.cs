using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Alimentation comptable : ce que l'exploitation verse en comptabilite.
///
/// TROIS CLES, ET LA SEPARATION EST LE SUJET. Definir le schema decide QUELS COMPTES recoivent le
/// chiffre d'affaires - une decision de comptable, prise une fois. Centraliser une journee est un
/// geste d'exploitation, repete. Les donner a la meme cle laisserait un operateur de nuit rerouter
/// les ventes vers un autre compte.
///
/// L'APERCU EST UNE ROUTE DE LECTURE : il montre l'ecriture qui SERAIT produite, sans rien ecrire,
/// et il la montre meme quand elle est bloquee - c'est comme ca qu'on repare un schema incomplet.
/// </summary>
internal static class AccountingFeedEndpoints
{
    public static RouteGroupBuilder MapAccountingFeedEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/accounting/feed").WithTags("Alimentation comptable");

        group.MapGet("/schemes", async (IAccountingFeedService service, CancellationToken ct) =>
            (await service.GetSchemesAsync(ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        group.MapPut("/schemes", async (SaveSalesPostingSchemeRequest request, IAccountingFeedService service, HttpContext http, CancellationToken ct) =>
            (await service.SaveSchemeAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingConfigure);

        group.MapGet("/sales/{hotelUnitCode}/{businessDate}/preview", async (
                string hotelUnitCode, DateOnly businessDate, IAccountingFeedService service, CancellationToken ct) =>
            (await service.PreviewAsync(hotelUnitCode, businessDate, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        group.MapPost("/sales/{hotelUnitCode}/{businessDate}", async (
                string hotelUnitCode, DateOnly businessDate, IAccountingFeedService service, HttpContext http, CancellationToken ct) =>
            (await service.CentraliseAsync(hotelUnitCode, businessDate, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRun);

        group.MapGet("/sales", async (DateOnly from, DateOnly to, IAccountingFeedService service, CancellationToken ct) =>
            (await service.GetCentralisationsAsync(from, to, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PostingRead);

        return api;
    }
}
