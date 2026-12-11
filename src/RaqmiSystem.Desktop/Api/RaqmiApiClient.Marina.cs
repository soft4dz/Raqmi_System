using System.Net.Http;
using RaqmiSystem.Application.Marina;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> MarinaCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/marina/" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<BerthResponse>> GetBerthsAsync(string url, bool includeInactive) =>
        MarinaCall<IReadOnlyList<BerthResponse>>(url, $"berths?includeInactive={includeInactive.ToString().ToLowerInvariant()}");

    public Task<BerthResponse> CreateBerthAsync(string url, CreateBerthRequest request) =>
        MarinaCall<BerthResponse>(url, "berths", request);

    public Task<IReadOnlyList<VesselResponse>> GetVesselsAsync(string url) =>
        MarinaCall<IReadOnlyList<VesselResponse>>(url, "vessels");

    public Task<VesselResponse> CreateVesselAsync(string url, CreateVesselRequest request) =>
        MarinaCall<VesselResponse>(url, "vessels", request);

    public Task<IReadOnlyList<BerthAssignmentResponse>> GetBerthAssignmentsAsync(string url, bool onlyActive) =>
        MarinaCall<IReadOnlyList<BerthAssignmentResponse>>(url, $"assignments?onlyActive={onlyActive.ToString().ToLowerInvariant()}");

    public Task<BerthAssignmentResponse> CreateBerthAssignmentAsync(string url, CreateBerthAssignmentRequest request) =>
        MarinaCall<BerthAssignmentResponse>(url, "assignments", request);

    public Task<BerthAssignmentResponse> EndBerthAssignmentAsync(string url, Guid id, EndBerthAssignmentRequest request) =>
        MarinaCall<BerthAssignmentResponse>(url, $"assignments/{id}/end", request);

    public Task<BerthAssignmentResponse> CancelBerthAssignmentAsync(string url, Guid id, CancelBerthAssignmentRequest request) =>
        MarinaCall<BerthAssignmentResponse>(url, $"assignments/{id}/cancel", request);
}
