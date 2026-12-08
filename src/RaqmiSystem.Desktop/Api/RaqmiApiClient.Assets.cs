using System.Net.Http;
using RaqmiSystem.Application.Assets;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> AssetCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/fixed-assets" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<FixedAssetResponse>> GetFixedAssetsAsync(string url, bool includeDisposed) =>
        AssetCall<IReadOnlyList<FixedAssetResponse>>(
            url, $"?includeDisposed={includeDisposed.ToString().ToLowerInvariant()}");

    public Task<FixedAssetResponse> CreateFixedAssetAsync(string url, CreateFixedAssetRequest request) =>
        AssetCall<FixedAssetResponse>(url, string.Empty, request);

    public Task<FixedAssetResponse> DisposeFixedAssetAsync(string url, Guid id, DisposeFixedAssetRequest request) =>
        AssetCall<FixedAssetResponse>(url, $"/{id}/disposal", request);

    /// <summary>Plan d'amortissement : recalcule par le serveur a chaque appel, jamais mis en cache ici.</summary>
    public Task<IReadOnlyList<DepreciationInstalmentResponse>> GetDepreciationScheduleAsync(string url, Guid id) =>
        AssetCall<IReadOnlyList<DepreciationInstalmentResponse>>(url, $"/{id}/schedule");
}
