using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Anomalies;

namespace RaqmiSystem.Application.Anomalies;

public sealed record AnomalyReportResponse(
    Guid Id,
    string Reference,
    string HotelUnitCode,
    string Title,
    string Description,
    AnomalySource Source,
    AnomalySeverity Severity,
    AnomalyStatus Status,
    string? Location,
    string? SourceReference,
    DateOnly? DueOn,
    DateTimeOffset DeclaredAt,
    string DeclaredBy,
    string? Assignee,
    DateTimeOffset? AssignedAt,
    string? CorrectionNote,
    string? CorrectedBy,
    DateTimeOffset? CorrectedAt,
    string? ClosureNote,
    string? ClosedBy,
    DateTimeOffset? ClosedAt,
    bool IsLate);

public sealed record CreateAnomalyRequest(
    string HotelUnitCode,
    string Title,
    string Description,
    AnomalySource Source,
    AnomalySeverity Severity,
    string? Location = null,
    DateOnly? DueOn = null,
    string? SourceReference = null);

public sealed record AssignAnomalyRequest(string Assignee);

public sealed record CorrectAnomalyRequest(string Note);

public sealed record CloseAnomalyRequest(string Note);

public sealed record DismissAnomalyRequest(string Reason);

/// <summary>
/// Journal des anomalies : le registre de ce qui ne va pas, d'ou que ca vienne.
///
/// IL COMPLETE LES CHECKLISTS (22.4), IL NE LES REMPLACE PAS. Une checklist ne voit que ce qu'elle
/// inspecte, quand elle est jouee ; ce registre recoit aussi ce qu'un client rapporte et ce qu'un
/// collaborateur remonte, c'est-a-dire l'essentiel de ce qui se signale reellement dans un hotel.
///
/// TROIS REGLES. Une anomalie a TOUJOURS une unite - un fait se produit quelque part. Corriger et
/// cloturer sont deux gestes distincts, chacun date et nomme, separes par une cle de permission
/// plutot que par un refus. Et une anomalie ne se supprime jamais : « sans suite » existe, avec un
/// motif obligatoire.
/// </summary>
public interface IAnomalyService
{
    Task<ApplicationResult<IReadOnlyList<AnomalyReportResponse>>> GetAsync(bool includeClosed, CancellationToken ct);

    Task<ApplicationResult<AnomalyReportResponse>> CreateAsync(
        CreateAnomalyRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<AnomalyReportResponse>> AssignAsync(
        Guid anomalyId, AssignAnomalyRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<AnomalyReportResponse>> CorrectAsync(
        Guid anomalyId, CorrectAnomalyRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<AnomalyReportResponse>> CloseAsync(
        Guid anomalyId, CloseAnomalyRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<AnomalyReportResponse>> DismissAsync(
        Guid anomalyId, DismissAnomalyRequest request, OperationContext actor, CancellationToken ct);
}
