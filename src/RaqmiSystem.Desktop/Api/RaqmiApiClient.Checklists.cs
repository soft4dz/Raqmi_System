using System.Net.Http;
using RaqmiSystem.Application.Checklists;
namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> ChecklistCall<T>(string url, HttpMethod method, string path, object? body = null)
    { EnsureAuthenticated(); var response = await SendAsync(url, method, "/api/v1/checklists" + path, body, includeAuthorization: true, CancellationToken.None); return await ReadResponseAsync<T>(response, CancellationToken.None); }
    public Task<List<ChecklistTemplateResponse>> GetChecklistTemplatesAsync(string url) => ChecklistCall<List<ChecklistTemplateResponse>>(url, HttpMethod.Get, "/templates");
    public Task<List<ChecklistRunResponse>> GetChecklistRunsAsync(string url) => ChecklistCall<List<ChecklistRunResponse>>(url, HttpMethod.Get, "/runs");
    public Task<ChecklistTemplateResponse> CreateChecklistTemplateAsync(string url, CreateChecklistTemplateRequest r) => ChecklistCall<ChecklistTemplateResponse>(url, HttpMethod.Post, "/templates", r);
    public Task<ChecklistRunResponse> StartChecklistAsync(string url, StartChecklistRequest r) => ChecklistCall<ChecklistRunResponse>(url, HttpMethod.Post, "/runs", r);
    public Task<ChecklistRunResponse> AnswerChecklistAsync(string url, Guid id, Guid answerId, AnswerChecklistRequest r) => ChecklistCall<ChecklistRunResponse>(url, HttpMethod.Put, $"/runs/{id}/answers/{answerId}", r);
    public Task<ChecklistRunResponse> CompleteChecklistAsync(string url, Guid id, CompleteChecklistRequest r) => ChecklistCall<ChecklistRunResponse>(url, HttpMethod.Post, $"/runs/{id}/complete", r);
    public Task<ChecklistRunResponse> ResolveChecklistAsync(string url, Guid id, Guid answerId, ResolveChecklistRequest r) => ChecklistCall<ChecklistRunResponse>(url, HttpMethod.Post, $"/runs/{id}/answers/{answerId}/resolve", r);
}
