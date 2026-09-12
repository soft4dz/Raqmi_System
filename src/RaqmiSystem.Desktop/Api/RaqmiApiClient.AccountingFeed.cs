using System.Net.Http;
using RaqmiSystem.Application.Accounting;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> FeedCall<T>(string url, string path, object? body = null, HttpMethod? method = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post),
            "/api/v1/accounting/feed" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<SalesPostingSchemeResponse>> GetPostingSchemesAsync(string url) =>
        FeedCall<IReadOnlyList<SalesPostingSchemeResponse>>(url, "/schemes");

    public Task<SalesPostingSchemeResponse> SavePostingSchemeAsync(string url, SaveSalesPostingSchemeRequest request) =>
        FeedCall<SalesPostingSchemeResponse>(url, "/schemes", request, HttpMethod.Put);

    /// <summary>Ce qui SERAIT poste : aucune ecriture n'est creee par cet appel.</summary>
    public Task<SalesCentralisationPreview> PreviewCentralisationAsync(string url, string unit, DateOnly date) =>
        FeedCall<SalesCentralisationPreview>(url, $"/sales/{Uri.EscapeDataString(unit)}/{date:yyyy-MM-dd}/preview");

    public Task<SalesCentralisationResponse> CentraliseSalesAsync(string url, string unit, DateOnly date) =>
        FeedCall<SalesCentralisationResponse>(url, $"/sales/{Uri.EscapeDataString(unit)}/{date:yyyy-MM-dd}", new { });

    public Task<IReadOnlyList<SalesCentralisationResponse>> GetCentralisationsAsync(
        string url, DateOnly from, DateOnly to) =>
        FeedCall<IReadOnlyList<SalesCentralisationResponse>>(
            url, $"/sales?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
}
