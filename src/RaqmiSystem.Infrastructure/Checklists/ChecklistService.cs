using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Checklists;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Checklists;
using RaqmiSystem.Infrastructure.Persistence;
namespace RaqmiSystem.Infrastructure.Checklists;

public sealed class ChecklistService(RaqmiDbContext db, ICurrentUnitScope currentScope, IAuditLogWriter audit) : IChecklistService
{
    private IQueryable<ChecklistTemplate> Templates() { var q = db.Set<ChecklistTemplate>().AsQueryable(); var codes = currentScope.Scope.AllowedUnitCodes.ToArray(); return currentScope.Scope.IsGlobal ? q : q.Where(x => codes.Contains(x.HotelUnitCode)); }
    private IQueryable<ChecklistRun> Runs() { var q = db.Set<ChecklistRun>().AsQueryable(); var codes = currentScope.Scope.AllowedUnitCodes.ToArray(); return currentScope.Scope.IsGlobal ? q : q.Where(x => codes.Contains(x.HotelUnitCode)); }
    public async Task<IReadOnlyList<ChecklistTemplateResponse>> ListTemplatesAsync(CancellationToken ct) => (await Templates().AsNoTracking().Include(x => x.Items).OrderBy(x => x.Name).ToListAsync(ct)).Select(Map).ToArray();
    public async Task<IReadOnlyList<ChecklistRunResponse>> ListRunsAsync(CancellationToken ct) => (await Runs().AsNoTracking().Include(x => x.Answers).ToListAsync(ct)).OrderByDescending(x => x.CreatedAt).Select(Map).ToArray();
    public async Task<ApplicationResult<ChecklistTemplateResponse>> CreateTemplateAsync(CreateChecklistTemplateRequest request, OperationContext actor, CancellationToken ct)
    {
        if (!currentScope.Scope.Allows(request.HotelUnitCode)) return ApplicationResult<ChecklistTemplateResponse>.NotFound("Unité introuvable.");
        try
        {
            if (request.Items is null || request.Items.Any(x => x is null)) return ApplicationResult<ChecklistTemplateResponse>.Validation("Les points de contrôle sont obligatoires.");
            var entity = new ChecklistTemplate(request.HotelUnitCode, request.Name, request.Items.Select(x => (x.Label, x.Required)));
            if (!await db.HotelUnits.AnyAsync(x => x.Code == entity.HotelUnitCode && x.IsActive, ct)) return ApplicationResult<ChecklistTemplateResponse>.Validation("Unité active introuvable.");
            entity.MarkCreated(actor.UserName, DateTimeOffset.UtcNow); db.Add(entity); await Audit("template.created", entity.Id, actor, ct); return ApplicationResult<ChecklistTemplateResponse>.Success(Map(entity));
        }
        catch (ArgumentException e) { return ApplicationResult<ChecklistTemplateResponse>.Validation(e.Message); }
    }
    public async Task<ApplicationResult<ChecklistRunResponse>> StartAsync(StartChecklistRequest request, OperationContext actor, CancellationToken ct)
    {
        var template = await Templates().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == request.TemplateId, ct);
        if (template is null) return ApplicationResult<ChecklistRunResponse>.NotFound("Modèle introuvable.");
        try { var run = new ChecklistRun(template, request.Location); run.MarkCreated(actor.UserName, DateTimeOffset.UtcNow); db.Add(run); await Audit("run.started", run.Id, actor, ct); return ApplicationResult<ChecklistRunResponse>.Success(Map(run)); }
        catch (ArgumentException e) { return ApplicationResult<ChecklistRunResponse>.Validation(e.Message); }
    }
    public Task<ApplicationResult<ChecklistRunResponse>> AnswerAsync(Guid id, Guid answerId, AnswerChecklistRequest request, OperationContext actor, CancellationToken ct) => Mutate(id, request.Revision, x => x.Answer(answerId, request.Answer, request.Observation), "run.answered", actor, ct);
    public Task<ApplicationResult<ChecklistRunResponse>> CompleteAsync(Guid id, CompleteChecklistRequest request, OperationContext actor, CancellationToken ct) => Mutate(id, request.Revision, x => x.Complete(), "run.completed", actor, ct);
    public Task<ApplicationResult<ChecklistRunResponse>> ResolveAsync(Guid id, Guid answerId, ResolveChecklistRequest request, OperationContext actor, CancellationToken ct) => Mutate(id, request.Revision, x => x.Resolve(answerId, request.Resolution, actor.UserName), "discrepancy.resolved", actor, ct);
    private async Task<ApplicationResult<ChecklistRunResponse>> Mutate(Guid id, Guid revision, Action<ChecklistRun> action, string eventName, OperationContext actor, CancellationToken ct)
    {
        var run = await Runs().Include(x => x.Answers).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return ApplicationResult<ChecklistRunResponse>.NotFound("Contrôle introuvable.");
        if (run.Revision != revision) return ApplicationResult<ChecklistRunResponse>.Conflict("Contrôle modifié par un autre utilisateur. Actualisez.");
        try { action(run); run.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow); await Audit(eventName, id, actor, ct); return ApplicationResult<ChecklistRunResponse>.Success(Map(run)); }
        catch (ArgumentException e) { return ApplicationResult<ChecklistRunResponse>.Validation(e.Message); }
        catch (InvalidOperationException e) { return ApplicationResult<ChecklistRunResponse>.Conflict(e.Message); }
        catch (DbUpdateConcurrencyException) { return ApplicationResult<ChecklistRunResponse>.Conflict("Contrôle modifié par un autre utilisateur. Actualisez."); }
    }
    private Task Audit(string action, Guid id, OperationContext actor, CancellationToken ct) => audit.WriteAsync(new(actor.UserId, actor.UserName, "checklist." + action, "control.checklists", id.ToString(), actor.IpAddress, null), ct);
    private static ChecklistTemplateResponse Map(ChecklistTemplate x) => new(x.Id, x.HotelUnitCode, x.Name, x.Items.OrderBy(i => i.Position).Select(i => new ChecklistItemRequest(i.Label, i.Required)).ToArray());
    private static ChecklistRunResponse Map(ChecklistRun x) => new(x.Id, x.HotelUnitCode, x.Name, x.Location, x.CreatedAt, x.CompletedAt, x.Revision, x.Answers.OrderBy(i => i.Position).Select(i => new ChecklistAnswerResponse(i.Id, i.Label, i.Required, i.Answer, i.Observation, i.Resolution, i.ResolvedAt, i.ResolvedBy)).ToArray());
}
