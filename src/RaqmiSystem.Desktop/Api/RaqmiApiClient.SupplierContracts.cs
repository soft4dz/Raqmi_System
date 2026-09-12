using System.Net.Http;
using RaqmiSystem.Application.Purchasing;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> ContractCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/supplier-contracts" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<SupplierContractResponse>> GetSupplierContractsAsync(string url, bool includeClosed) =>
        ContractCall<IReadOnlyList<SupplierContractResponse>>(
            url, $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}");

    public Task<SupplierContractResponse> CreateSupplierContractAsync(string url, CreateSupplierContractRequest request) =>
        ContractCall<SupplierContractResponse>(url, string.Empty, request);

    public Task<SupplierContractResponse> ActivateSupplierContractAsync(string url, Guid id) =>
        ContractCall<SupplierContractResponse>(url, $"/{id}/activation", new { });

    public Task<SupplierContractResponse> EndSupplierContractAsync(
        string url, Guid id, CloseSupplierContractRequest request) =>
        ContractCall<SupplierContractResponse>(url, $"/{id}/end", request);

    public Task<SupplierContractResponse> TerminateSupplierContractAsync(
        string url, Guid id, CloseSupplierContractRequest request) =>
        ContractCall<SupplierContractResponse>(url, $"/{id}/termination", request);
}
