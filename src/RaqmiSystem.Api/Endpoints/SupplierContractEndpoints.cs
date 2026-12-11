using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Contrats fournisseurs.
///
/// TERMINER ET RESILIER SONT DEUX ROUTES, pas un drapeau sur la meme : un contrat arrive a
/// echeance et un contrat rompu ne se lisent pas pareil quand on revoit un fournisseur, et un
/// booleen dans un corps de requete se remplit de travers.
/// </summary>
internal static class SupplierContractEndpoints
{
    public static RouteGroupBuilder MapSupplierContractEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/supplier-contracts").WithTags("Contrats fournisseurs");

        group.MapGet("", async (bool? includeClosed, ISupplierContractService service, CancellationToken ct) =>
            (await service.GetAsync(includeClosed ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierContractRead);

        group.MapPost("", async (CreateSupplierContractRequest request, ISupplierContractService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierContractManage);

        group.MapPost("/{id:guid}/activation", async (Guid id, ISupplierContractService service, HttpContext http, CancellationToken ct) =>
            (await service.ActivateAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierContractManage);

        group.MapPost("/{id:guid}/end", async (Guid id, CloseSupplierContractRequest request, ISupplierContractService service, HttpContext http, CancellationToken ct) =>
            (await service.EndAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierContractManage);

        group.MapPost("/{id:guid}/termination", async (Guid id, CloseSupplierContractRequest request, ISupplierContractService service, HttpContext http, CancellationToken ct) =>
            (await service.TerminateAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierContractManage);

        return api;
    }
}
