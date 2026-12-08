using System.Net.Http;
using RaqmiSystem.Application.Anomalies;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> AnomalyCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/anomalies" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<AnomalyReportResponse>> GetAnomaliesAsync(string url, bool includeClosed) =>
        AnomalyCall<IReadOnlyList<AnomalyReportResponse>>(
            url, $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}");

    public Task<AnomalyReportResponse> CreateAnomalyAsync(string url, CreateAnomalyRequest request) =>
        AnomalyCall<AnomalyReportResponse>(url, string.Empty, request);

    public Task<AnomalyReportResponse> AssignAnomalyAsync(string url, Guid id, AssignAnomalyRequest request) =>
        AnomalyCall<AnomalyReportResponse>(url, $"/{id}/assignment", request);

    public Task<AnomalyReportResponse> CorrectAnomalyAsync(string url, Guid id, CorrectAnomalyRequest request) =>
        AnomalyCall<AnomalyReportResponse>(url, $"/{id}/correction", request);

    public Task<AnomalyReportResponse> CloseAnomalyAsync(string url, Guid id, CloseAnomalyRequest request) =>
        AnomalyCall<AnomalyReportResponse>(url, $"/{id}/closure", request);

    public Task<AnomalyReportResponse> DismissAnomalyAsync(string url, Guid id, DismissAnomalyRequest request) =>
        AnomalyCall<AnomalyReportResponse>(url, $"/{id}/dismissal", request);
}
