using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Checklists;
namespace RaqmiSystem.Application.Checklists;

public sealed record ChecklistItemRequest(string Label, bool Required);
public sealed record CreateChecklistTemplateRequest(string HotelUnitCode, string Name, IReadOnlyList<ChecklistItemRequest> Items);
public sealed record StartChecklistRequest(Guid TemplateId, string Location);
public sealed record AnswerChecklistRequest(ChecklistAnswer Answer, string? Observation, Guid Revision);
public sealed record CompleteChecklistRequest(Guid Revision);
public sealed record ResolveChecklistRequest(string Resolution, Guid Revision);
public sealed record ChecklistTemplateResponse(Guid Id, string HotelUnitCode, string Name, IReadOnlyList<ChecklistItemRequest> Items);
public sealed record ChecklistAnswerResponse(Guid Id, string Label, bool Required, ChecklistAnswer? Answer, string? Observation, string? Resolution, DateTimeOffset? ResolvedAt, string? ResolvedBy);
public sealed record ChecklistRunResponse(Guid Id, string HotelUnitCode, string Name, string Location, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, Guid Revision, IReadOnlyList<ChecklistAnswerResponse> Answers)
{
    public int OpenDiscrepancies => Answers.Count(x => x.Answer == ChecklistAnswer.NonConforme && x.ResolvedAt == null);
}
public interface IChecklistService
{
    Task<IReadOnlyList<ChecklistTemplateResponse>> ListTemplatesAsync(CancellationToken ct);
    Task<IReadOnlyList<ChecklistRunResponse>> ListRunsAsync(CancellationToken ct);
    Task<ApplicationResult<ChecklistTemplateResponse>> CreateTemplateAsync(CreateChecklistTemplateRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<ChecklistRunResponse>> StartAsync(StartChecklistRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<ChecklistRunResponse>> AnswerAsync(Guid id, Guid answerId, AnswerChecklistRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<ChecklistRunResponse>> CompleteAsync(Guid id, CompleteChecklistRequest request, OperationContext actor, CancellationToken ct);
    Task<ApplicationResult<ChecklistRunResponse>> ResolveAsync(Guid id, Guid answerId, ResolveChecklistRequest request, OperationContext actor, CancellationToken ct);
}
