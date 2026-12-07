using RaqmiSystem.Application.Checklists;
using RaqmiSystem.Domain.Identity;
namespace RaqmiSystem.Api.Endpoints;

internal static class ChecklistEndpoints
{
    public static RouteGroupBuilder MapChecklistEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/checklists").WithTags("Checklists");
        g.MapGet("/templates", async (IChecklistService s, CancellationToken ct) => Results.Ok(await s.ListTemplatesAsync(ct))).RequireAuthorization(PermissionCatalog.ChecklistsRead);
        g.MapGet("/runs", async (IChecklistService s, CancellationToken ct) => Results.Ok(await s.ListRunsAsync(ct))).RequireAuthorization(PermissionCatalog.ChecklistsRead);
        g.MapPost("/templates", async (CreateChecklistTemplateRequest r, IChecklistService s, HttpContext h, CancellationToken ct) => (await s.CreateTemplateAsync(r, h.ToOperationContext(), ct)).ToHttpResult()).RequireAuthorization(PermissionCatalog.ChecklistsWrite);
        g.MapPost("/runs", async (StartChecklistRequest r, IChecklistService s, HttpContext h, CancellationToken ct) => (await s.StartAsync(r, h.ToOperationContext(), ct)).ToHttpResult()).RequireAuthorization(PermissionCatalog.ChecklistsWrite);
        g.MapPut("/runs/{id:guid}/answers/{answerId:guid}", async (Guid id, Guid answerId, AnswerChecklistRequest r, IChecklistService s, HttpContext h, CancellationToken ct) => (await s.AnswerAsync(id, answerId, r, h.ToOperationContext(), ct)).ToHttpResult()).RequireAuthorization(PermissionCatalog.ChecklistsWrite);
        g.MapPost("/runs/{id:guid}/complete", async (Guid id, CompleteChecklistRequest r, IChecklistService s, HttpContext h, CancellationToken ct) => (await s.CompleteAsync(id, r, h.ToOperationContext(), ct)).ToHttpResult()).RequireAuthorization(PermissionCatalog.ChecklistsWrite);
        g.MapPost("/runs/{id:guid}/answers/{answerId:guid}/resolve", async (Guid id, Guid answerId, ResolveChecklistRequest r, IChecklistService s, HttpContext h, CancellationToken ct) => (await s.ResolveAsync(id, answerId, r, h.ToOperationContext(), ct)).ToHttpResult()).RequireAuthorization(PermissionCatalog.ChecklistsWrite);
        return api;
    }
}
