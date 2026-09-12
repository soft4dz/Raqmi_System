using System.Net.Http;
using RaqmiSystem.Application.Directives;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> DirectiveCall<T>(string url, string path, object? body = null, HttpMethod? method = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post),
            "/api/v1/instructions" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<DirectionInstructionResponse>> GetInstructionsAsync(string url, bool includeClosed) =>
        DirectiveCall<IReadOnlyList<DirectionInstructionResponse>>(
            url, $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}");

    public Task<DirectionInstructionResponse> CreateInstructionAsync(string url, CreateInstructionRequest request) =>
        DirectiveCall<DirectionInstructionResponse>(url, string.Empty, request);

    public Task<DirectionInstructionResponse> ReviseInstructionAsync(string url, Guid id, ReviseInstructionRequest request) =>
        DirectiveCall<DirectionInstructionResponse>(url, $"/{id}", request, HttpMethod.Put);

    public Task<DirectionInstructionResponse> IssueInstructionAsync(string url, Guid id) =>
        DirectiveCall<DirectionInstructionResponse>(url, $"/{id}/issue", new { });

    public Task<DirectionInstructionResponse> AcknowledgeInstructionAsync(string url, Guid id) =>
        DirectiveCall<DirectionInstructionResponse>(url, $"/{id}/acknowledge", new { });

    public Task<DirectionInstructionResponse> CloseInstructionAsync(string url, Guid id, CloseInstructionRequest request) =>
        DirectiveCall<DirectionInstructionResponse>(url, $"/{id}/close", request);

    public Task<DirectionInstructionResponse> CancelInstructionAsync(string url, Guid id, CancelInstructionRequest request) =>
        DirectiveCall<DirectionInstructionResponse>(url, $"/{id}/cancel", request);
}
