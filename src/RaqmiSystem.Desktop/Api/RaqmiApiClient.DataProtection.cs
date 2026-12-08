using System.Net.Http;
using RaqmiSystem.Application.DataProtection;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> PrivacyCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/data-protection/" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<ProcessingActivityResponse>> GetProcessingActivitiesAsync(string url, bool includeInactive) =>
        PrivacyCall<IReadOnlyList<ProcessingActivityResponse>>(
            url, $"activities?includeInactive={includeInactive.ToString().ToLowerInvariant()}");

    public Task<ProcessingActivityResponse> CreateProcessingActivityAsync(string url, CreateProcessingActivityRequest request) =>
        PrivacyCall<ProcessingActivityResponse>(url, "activities", request);

    public Task<ProcessingActivityResponse> DeactivateProcessingActivityAsync(string url, Guid id) =>
        PrivacyCall<ProcessingActivityResponse>(url, $"activities/{id}/deactivate", new { });

    public Task<IReadOnlyList<ConsentRecordResponse>> GetConsentsAsync(string url, string? activityCode, bool onlyActive) =>
        PrivacyCall<IReadOnlyList<ConsentRecordResponse>>(
            url,
            "consents?onlyActive=" + onlyActive.ToString().ToLowerInvariant()
            + (string.IsNullOrWhiteSpace(activityCode) ? string.Empty : $"&activityCode={Uri.EscapeDataString(activityCode)}"));

    public Task<ConsentRecordResponse> RecordConsentAsync(string url, CreateConsentRequest request) =>
        PrivacyCall<ConsentRecordResponse>(url, "consents", request);

    public Task<ConsentRecordResponse> WithdrawConsentAsync(string url, Guid id, WithdrawConsentRequest request) =>
        PrivacyCall<ConsentRecordResponse>(url, $"consents/{id}/withdraw", request);
}
