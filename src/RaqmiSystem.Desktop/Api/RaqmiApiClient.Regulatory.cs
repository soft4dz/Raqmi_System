using System.Net.Http;
using RaqmiSystem.Application.Regulatory;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> RegulatoryCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/regulatory/" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<RegulatoryTextResponse>> GetRegulatoryTextsAsync(string url, bool includeArchived) =>
        RegulatoryCall<IReadOnlyList<RegulatoryTextResponse>>(
            url, $"texts?includeArchived={includeArchived.ToString().ToLowerInvariant()}");

    public Task<RegulatoryTextResponse> CreateRegulatoryTextAsync(string url, CreateRegulatoryTextRequest request) =>
        RegulatoryCall<RegulatoryTextResponse>(url, "texts", request);

    public Task<RegulatoryTextResponse> AssessRegulatoryTextAsync(string url, Guid id, AssessRegulatoryTextRequest request) =>
        RegulatoryCall<RegulatoryTextResponse>(url, $"texts/{id}/assessment", request);

    public Task<RegulatoryTextResponse> ArchiveRegulatoryTextAsync(string url, Guid id) =>
        RegulatoryCall<RegulatoryTextResponse>(url, $"texts/{id}/archive", new { });

    public Task<IReadOnlyList<ComplianceDeadlineResponse>> GetComplianceDeadlinesAsync(string url, bool onlyOpen) =>
        RegulatoryCall<IReadOnlyList<ComplianceDeadlineResponse>>(
            url, $"deadlines?onlyOpen={onlyOpen.ToString().ToLowerInvariant()}");

    public Task<ComplianceDeadlineResponse> CreateComplianceDeadlineAsync(string url, CreateComplianceDeadlineRequest request) =>
        RegulatoryCall<ComplianceDeadlineResponse>(url, "deadlines", request);

    public Task<ComplianceDeadlineResponse> SettleComplianceDeadlineAsync(
        string url, Guid id, SettleComplianceDeadlineRequest request) =>
        RegulatoryCall<ComplianceDeadlineResponse>(url, $"deadlines/{id}/settle", request);
}
