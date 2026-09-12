using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Factures fournisseurs et rapprochement a trois voies.
///
/// APPROUVER A SA PROPRE CLE, distincte de celle qui saisit. Saisir une facture d'apres le papier
/// est un geste repete ; dire « bon a payer » engage l'etablissement. Les donner ensemble
/// laisserait la meme personne enregistrer une facture, constater un ecart et ecrire elle-meme le
/// motif qui le justifie.
///
/// REJETER ET ANNULER SONT DEUX ROUTES, pas un drapeau : une facture refusee au fournisseur et une
/// facture saisie par erreur ne se lisent pas pareil, et seule la seconde libere le numero.
///
/// LE RAPPROCHEMENT EST UNE ROUTE DE LECTURE, recalculee a chaque appel. Rien n'est fige : une
/// reception saisie en retard corrige l'ecart d'elle-meme.
/// </summary>
internal static class SupplierInvoiceEndpoints
{
    public static RouteGroupBuilder MapSupplierInvoiceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/supplier-invoices").WithTags("Factures fournisseurs");

        group.MapGet("", async (
                bool? includeClosed,
                SupplierInvoiceStatus? status,
                ISupplierInvoiceService service,
                CancellationToken ct) =>
            (await service.GetAsync(includeClosed ?? false, status, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceRead);

        group.MapGet("/{id:guid}", async (Guid id, ISupplierInvoiceService service, CancellationToken ct) =>
            (await service.GetAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceRead);

        group.MapGet("/{id:guid}/match", async (Guid id, ISupplierInvoiceService service, CancellationToken ct) =>
            (await service.MatchAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceRead);

        group.MapPost("", async (
                RecordSupplierInvoiceRequest request,
                ISupplierInvoiceService service,
                HttpContext http,
                CancellationToken ct) =>
            (await service.RecordAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceManage);

        group.MapPut("/{id:guid}", async (
                Guid id,
                AmendSupplierInvoiceRequest request,
                ISupplierInvoiceService service,
                HttpContext http,
                CancellationToken ct) =>
            (await service.AmendAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceManage);

        group.MapPost("/{id:guid}/approval", async (
                Guid id,
                ApproveSupplierInvoiceRequest request,
                ISupplierInvoiceService service,
                HttpContext http,
                CancellationToken ct) =>
            (await service.ApproveAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceApprove);

        group.MapPost("/{id:guid}/rejection", async (
                Guid id,
                CloseSupplierInvoiceRequest request,
                ISupplierInvoiceService service,
                HttpContext http,
                CancellationToken ct) =>
            (await service.RejectAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceManage);

        group.MapPost("/{id:guid}/cancellation", async (
                Guid id,
                CloseSupplierInvoiceRequest request,
                ISupplierInvoiceService service,
                HttpContext http,
                CancellationToken ct) =>
            (await service.CancelAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.SupplierInvoiceManage);

        return api;
    }
}
