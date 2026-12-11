using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> ComplaintCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/complaints" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<ComplaintResponse>> GetComplaintsAsync(
        string url,
        bool includeClosed,
        ComplaintCategory? category)
    {
        var query = $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}";

        if (category is not null)
        {
            query += $"&category={category}";
        }

        return ComplaintCall<IReadOnlyList<ComplaintResponse>>(url, query);
    }

    public Task<ComplaintStatisticsResponse> GetComplaintStatisticsAsync(string url, DateOnly from, DateOnly to) =>
        ComplaintCall<ComplaintStatisticsResponse>(
            url,
            $"/statistics?from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" +
            $"&to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

    public Task<ComplaintResponse> CreateComplaintAsync(string url, CreateComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, string.Empty, request);

    public Task<ComplaintResponse> AssignComplaintAsync(string url, Guid id, AssignComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/assignment", request);

    public Task<ComplaintResponse> RespondComplaintAsync(string url, Guid id, RespondComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/response", request);

    public Task<ComplaintResponse> ResolveComplaintAsync(string url, Guid id, ResolveComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/resolution", request);

    public Task<ComplaintResponse> CloseComplaintAsync(string url, Guid id, CloseComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/closure", request);

    public Task<ComplaintResponse> DismissComplaintAsync(string url, Guid id, DismissComplaintRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/dismissal", request);

    public Task<ComplaintResponse> OpenComplaintAnomalyAsync(
        string url, Guid id, OpenComplaintAnomalyRequest request) =>
        ComplaintCall<ComplaintResponse>(url, $"/{id}/anomaly", request);
}
