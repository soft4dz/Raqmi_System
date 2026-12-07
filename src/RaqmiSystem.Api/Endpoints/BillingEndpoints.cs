using RaqmiSystem.Application.Billing;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

internal static class BillingEndpoints
{

    public static RouteGroupBuilder MapBillingEndpoints(this RouteGroupBuilder api)
    {
        MapCustomerEndpoints(api);
        MapInvoiceEndpoints(api);
        return api;
    }

    private static void MapCustomerEndpoints(RouteGroupBuilder api)
    {
        var customers = api.MapGroup("/billing/customers")
            .WithTags("Customers");

        customers.MapGet("", async (
            string? search,
            bool? includeInactive,
            IBillingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListCustomersAsync(search, includeInactive == true, cancellationToken);
            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.CrmCustomerRead);

        customers.MapGet("/{code}", async (
            string code,
            IBillingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetCustomerAsync(code, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CrmCustomerRead);

        customers.MapPost("", async (
            CreateCustomerRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateCustomerAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/billing/customers/{result.Value.Code}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CrmCustomerManage);

        customers.MapPut("/{code}", async (
            string code,
            UpdateCustomerRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateCustomerAsync(code, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CrmCustomerManage);

        customers.MapPost("/{code}/activate", async (
            string code,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetCustomerActiveAsync(code, true, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CrmCustomerManage);

        customers.MapPost("/{code}/deactivate", async (
            string code,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetCustomerActiveAsync(code, false, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.CrmCustomerManage);
    }

    private static void MapInvoiceEndpoints(RouteGroupBuilder api)
    {
        var invoices = api.MapGroup("/billing/invoices")
            .WithTags("Invoices");

        invoices.MapGet("", async (
            DateOnly? from,
            DateOnly? to,
            string? customerCode,
            string? hotelUnitCode,
            string? status,
            IBillingService service,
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

            var result = await service.ListInvoicesAsync(
                from,
                to,
                customerCode,
                hotelUnitCode,
                parsedStatus,
                cancellationToken);

            return Results.Ok(result);
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceRead);

        invoices.MapGet("/{id:guid}", async (
            Guid id,
            IBillingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetInvoiceAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceRead);

        invoices.MapPost("", async (
            CreateInvoiceRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateInvoiceAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/billing/invoices/{result.Value.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceManage);

        invoices.MapPut("/{id:guid}/lines", async (
            Guid id,
            UpdateInvoiceLinesRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateInvoiceLinesAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceManage);

        // Le corps est OPTIONNEL : une facture de prestations s'emet comme avant, sans rien
        // preciser. Il ne devient necessaire que pour indiquer le magasin d'ou sortent les lignes
        // d'articles suivis en stock.
        invoices.MapPost("/{id:guid}/issue", async (
            Guid id,
            IssueInvoiceRequest? request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // LEVIER OPTIONNEL (voir SecurityContextExtensions.HasPermission) : indiquer un
            // magasin de sortie fait sortir des quantites du stock a travers le module Stocks.
            // Sans inventory.write, invoices.issue deviendrait un chemin detourne vers le registre
            // des mouvements - meme doctrine que la double cle des routes MICE, appliquee ici a
            // un drapeau parce qu'une emission sans magasin reste ouverte a invoices.issue seul.
            if (!string.IsNullOrWhiteSpace(request?.WarehouseCode)
                && !httpContext.User.HasPermission(PermissionCatalog.InventoryMovementRecord))
            {
                return Results.Forbid();
            }

            var result = await service.IssueInvoiceAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceIssue);

        // Le corps est OPTIONNEL : sans mode de paiement, la facture est seulement marquee
        // payee (comportement historique) et la reponse le signale ; avec, un encaissement reel
        // est cree en tresorerie.
        invoices.MapPost("/{id:guid}/pay", async (
            Guid id,
            PayInvoiceRequest? request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // LEVIER OPTIONNEL : indiquer un mode de paiement ecrit un encaissement dans le
            // module Tresorerie. Sans treasury.write, invoices.write deviendrait un chemin
            // detourne vers la caisse - meme doctrine que la double cle des routes MICE.
            if (request?.Method is not null
                && !httpContext.User.HasPermission(PermissionCatalog.FinanceReceiptManage))
            {
                return Results.Forbid();
            }

            var result = await service.PayInvoiceAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceManage);

        invoices.MapPost("/{id:guid}/cancel", async (
            Guid id,
            CancelInvoiceRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CancelInvoiceAsync(id, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceManage);

        // FACTURE D'AVOIR : une facture emise ne s'annule plus, elle se corrige par un avoir. Meme
        // droit que l'emission (billing.invoice.issue) : un avoir est une piece legale numerotee
        // qui diminue la TVA declaree, il ne peut pas etre plus accessible que la facture elle-meme.
        invoices.MapPost("/{id:guid}/credit-notes", async (
            Guid id,
            IssueCreditNoteRequest request,
            IBillingService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.IssueCreditNoteAsync(id, request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/billing/credit-notes/{result.Value.Id}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceIssue);

        invoices.MapGet("/{id:guid}/credit-notes", async (
            Guid id,
            IBillingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListCreditNotesForInvoiceAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceRead);

        var creditNotes = api.MapGroup("/billing/credit-notes")
            .WithTags("Credit notes");

        creditNotes.MapGet("/{id:guid}", async (
            Guid id,
            IBillingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetCreditNoteAsync(id, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.BillingInvoiceRead);
    }

    private static bool TryParseStatus(string? status, out InvoiceStatus? parsedStatus, out string error)
    {
        parsedStatus = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(status))
        {
            return true;
        }

        if (Enum.TryParse<InvoiceStatus>(status.Trim(), ignoreCase: true, out var value) &&
            Enum.IsDefined(value))
        {
            parsedStatus = value;
            return true;
        }

        error = "Invoice status must be Draft, Issued, Paid, Cancelled or Credited.";
        return false;
    }
}
