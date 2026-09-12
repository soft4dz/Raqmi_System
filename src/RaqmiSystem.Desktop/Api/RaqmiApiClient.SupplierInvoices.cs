using System.Net.Http;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Desktop.Api;

// Factures fournisseurs et rapprochement a trois voies.
//
// LE RAPPROCHEMENT EST UNE LECTURE, JAMAIS UN ENREGISTREMENT : l'ecran le redemande a chaque fois
// qu'il affiche une facture, parce qu'une reception saisie entre-temps peut l'avoir change.
public sealed partial class RaqmiApiClient
{
    private const string SupplierInvoicesPath = "/api/v1/supplier-invoices";

    private async Task<T> InvoiceCall<T>(string url, HttpMethod method, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url, method, SupplierInvoicesPath + path, body, true, CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<SupplierInvoiceResponse>> GetSupplierInvoicesAsync(
        string url, bool includeClosed, SupplierInvoiceStatus? status = null)
    {
        var query = $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}";

        if (status is { } wanted)
        {
            query += $"&status={wanted}";
        }

        return InvoiceCall<IReadOnlyList<SupplierInvoiceResponse>>(url, HttpMethod.Get, query);
    }

    public Task<ThreeWayMatch> GetSupplierInvoiceMatchAsync(string url, Guid id) =>
        InvoiceCall<ThreeWayMatch>(url, HttpMethod.Get, $"/{id}/match");

    public Task<SupplierInvoiceResponse> RecordSupplierInvoiceAsync(
        string url, RecordSupplierInvoiceRequest request) =>
        InvoiceCall<SupplierInvoiceResponse>(url, HttpMethod.Post, string.Empty, request);

    public Task<SupplierInvoiceResponse> AmendSupplierInvoiceAsync(
        string url, Guid id, AmendSupplierInvoiceRequest request) =>
        InvoiceCall<SupplierInvoiceResponse>(url, HttpMethod.Put, $"/{id}", request);

    public Task<SupplierInvoiceResponse> ApproveSupplierInvoiceAsync(
        string url, Guid id, ApproveSupplierInvoiceRequest request) =>
        InvoiceCall<SupplierInvoiceResponse>(url, HttpMethod.Post, $"/{id}/approval", request);

    public Task<SupplierInvoiceResponse> RejectSupplierInvoiceAsync(
        string url, Guid id, CloseSupplierInvoiceRequest request) =>
        InvoiceCall<SupplierInvoiceResponse>(url, HttpMethod.Post, $"/{id}/rejection", request);

    public Task<SupplierInvoiceResponse> CancelSupplierInvoiceAsync(
        string url, Guid id, CloseSupplierInvoiceRequest request) =>
        InvoiceCall<SupplierInvoiceResponse>(url, HttpMethod.Post, $"/{id}/cancellation", request);
}
