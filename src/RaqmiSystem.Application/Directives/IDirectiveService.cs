using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Directives;

namespace RaqmiSystem.Application.Directives;

public sealed record InstructionAcknowledgementResponse(string Actor, DateTimeOffset AcknowledgedAt);

public sealed record DirectionInstructionResponse(
    Guid Id,
    string? HotelUnitCode,
    string Title,
    string Body,
    InstructionPriority Priority,
    DateOnly? DueOn,
    InstructionStatus Status,
    DateTimeOffset? IssuedAt,
    string? IssuedBy,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    string? ClosureNote,
    bool IsLate,
    int AcknowledgementCount,
    bool AcknowledgedByMe,
    IReadOnlyList<InstructionAcknowledgementResponse> Acknowledgements);

public sealed record CreateInstructionRequest(
    string Title,
    string Body,
    InstructionPriority Priority,
    DateOnly? DueOn = null,
    string? HotelUnitCode = null);

public sealed record ReviseInstructionRequest(
    string Title,
    string Body,
    InstructionPriority Priority,
    DateOnly? DueOn = null);

public sealed record CloseInstructionRequest(string Note);

public sealed record CancelInstructionRequest(string Reason);

/// <summary>
/// Decisions et instructions de direction : la note qu'un dirigeant adresse a ses equipes, et la
/// preuve de qui l'a lue.
///
/// TROIS REGLES, ET ELLES SONT DU MEME ORDRE QU'UNE FACTURE EMISE. Le texte se modifie tant qu'il
/// est en brouillon et JAMAIS apres diffusion - sans quoi les accuses de reception porteraient sur
/// un texte qui n'existe plus. On n'accuse reception qu'UNE fois, et l'unicite est garantie en
/// base. Et une instruction diffusee ne s'annule pas : elle se cloture AVEC un compte rendu,
/// parce que des gens l'ont deja appliquee.
/// </summary>
public interface IDirectiveService
{
    Task<ApplicationResult<IReadOnlyList<DirectionInstructionResponse>>> GetInstructionsAsync(
        bool includeClosed, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> CreateAsync(
        CreateInstructionRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> ReviseAsync(
        Guid instructionId, ReviseInstructionRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> IssueAsync(
        Guid instructionId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> AcknowledgeAsync(
        Guid instructionId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> CloseAsync(
        Guid instructionId, CloseInstructionRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<DirectionInstructionResponse>> CancelAsync(
        Guid instructionId, CancelInstructionRequest request, OperationContext actor, CancellationToken ct);
}
