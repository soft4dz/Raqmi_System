using System.Net.Http;
using RaqmiSystem.Application.Crm;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> OpportunityCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/opportunities" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<OpportunityResponse>> GetOpportunitiesAsync(string url, bool includeClosed) =>
        OpportunityCall<IReadOnlyList<OpportunityResponse>>(
            url, $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}");

    public Task<OpportunityResponse> CreateOpportunityAsync(string url, CreateOpportunityRequest request) =>
        OpportunityCall<OpportunityResponse>(url, string.Empty, request);

    public Task<OpportunityResponse> MoveOpportunityAsync(string url, Guid id, MoveOpportunityRequest request) =>
        OpportunityCall<OpportunityResponse>(url, $"/{id}/stage", request);

    public Task<OpportunityResponse> PlanOpportunityActionAsync(string url, Guid id, PlanNextActionRequest request) =>
        OpportunityCall<OpportunityResponse>(url, $"/{id}/next-action", request);

    public Task<OpportunityResponse> WinOpportunityAsync(string url, Guid id) =>
        OpportunityCall<OpportunityResponse>(url, $"/{id}/win", new { });

    public Task<OpportunityResponse> LoseOpportunityAsync(string url, Guid id, LoseOpportunityRequest request) =>
        OpportunityCall<OpportunityResponse>(url, $"/{id}/loss", request);
}
