using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Directives;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Directives;

/// <summary>
/// Decisions et instructions de direction.
///
/// PERIMETRE : une instruction sans unite s'adresse au groupe entier et reste visible de tous ;
/// une instruction portant une unite n'est visible que dans le perimetre du jeton. C'est le meme
/// choix que pour les echeances de conformite, et pour la meme raison - une consigne de direction
/// destinee a un hotel n'a pas a apparaitre chez le voisin.
/// </summary>
public sealed class DirectiveService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IDirectiveService
{
    private const string Entity = "directives";

    private IQueryable<DirectionInstruction> Instructions() => currentScope.Scope.IsGlobal
        ? db.Set<DirectionInstruction>()
        : db.Set<DirectionInstruction>().Where(instruction =>
            instruction.HotelUnitCode == null || currentScope.Scope.AllowedUnitCodes.Contains(instruction.HotelUnitCode));

    public async Task<ApplicationResult<IReadOnlyList<DirectionInstructionResponse>>> GetInstructionsAsync(
        bool includeClosed,
        OperationContext actor,
        CancellationToken ct)
    {
        IQueryable<DirectionInstruction> query = Instructions()
            .AsNoTracking()
            .Include(instruction => instruction.Acknowledgements);

        if (!includeClosed)
        {
            query = query.Where(instruction =>
                instruction.Status == InstructionStatus.Draft || instruction.Status == InstructionStatus.Issued);
        }

        var instructions = await query
            .OrderBy(instruction => instruction.Status)
            .ThenByDescending(instruction => instruction.Priority)
            .ThenBy(instruction => instruction.DueOn)
            .Take(300)
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        return ApplicationResult<IReadOnlyList<DirectionInstructionResponse>>.Success(
            instructions.Select(instruction => Map(instruction, actor.UserName, today)).ToList());
    }

    public async Task<ApplicationResult<DirectionInstructionResponse>> CreateAsync(
        CreateInstructionRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<DirectionInstructionResponse>.NotFound("Unite inaccessible.");
        }

        DirectionInstruction instruction;

        try
        {
            instruction = new DirectionInstruction(unit, request.Title, request.Body, request.Priority, request.DueOn);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<DirectionInstructionResponse>.Validation(exception.Message);
        }

        instruction.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(instruction);
        await SaveAsync(actor, "directives.instruction.created", instruction.Id, ct);

        return ApplicationResult<DirectionInstructionResponse>.Success(
            Map(instruction, actor.UserName, DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    public Task<ApplicationResult<DirectionInstructionResponse>> ReviseAsync(
        Guid instructionId, ReviseInstructionRequest request, OperationContext actor, CancellationToken ct) =>
        MutateAsync(instructionId,
            instruction => instruction.Revise(request.Title, request.Body, request.Priority, request.DueOn),
            actor, "directives.instruction.revised", ct);

    public Task<ApplicationResult<DirectionInstructionResponse>> IssueAsync(
        Guid instructionId, OperationContext actor, CancellationToken ct) =>
        MutateAsync(instructionId,
            instruction => instruction.Issue(DateTimeOffset.UtcNow, actor.UserName),
            actor, "directives.instruction.issued", ct);

    public Task<ApplicationResult<DirectionInstructionResponse>> AcknowledgeAsync(
        Guid instructionId, OperationContext actor, CancellationToken ct) =>
        MutateAsync(instructionId,
            instruction => instruction.Acknowledge(actor.UserName, DateTimeOffset.UtcNow),
            actor, "directives.instruction.acknowledged", ct);

    public Task<ApplicationResult<DirectionInstructionResponse>> CloseAsync(
        Guid instructionId, CloseInstructionRequest request, OperationContext actor, CancellationToken ct) =>
        MutateAsync(instructionId,
            instruction => instruction.Close(request.Note, DateTimeOffset.UtcNow, actor.UserName),
            actor, "directives.instruction.closed", ct);

    public Task<ApplicationResult<DirectionInstructionResponse>> CancelAsync(
        Guid instructionId, CancelInstructionRequest request, OperationContext actor, CancellationToken ct) =>
        MutateAsync(instructionId,
            instruction => instruction.Cancel(request.Reason),
            actor, "directives.instruction.cancelled", ct);

    private async Task<ApplicationResult<DirectionInstructionResponse>> MutateAsync(
        Guid instructionId,
        Action<DirectionInstruction> mutation,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var instruction = await Instructions()
            .Include(current => current.Acknowledgements)
            .SingleOrDefaultAsync(current => current.Id == instructionId, ct);

        if (instruction is null)
        {
            return ApplicationResult<DirectionInstructionResponse>.NotFound("Instruction inaccessible.");
        }

        try
        {
            mutation(instruction);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<DirectionInstructionResponse>.Validation(exception.Message);
        }

        instruction.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);

        try
        {
            await SaveAsync(actor, action, instruction.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            // Deux clics rapides sur « accuser reception » : l'index unique refuse le second.
            db.ChangeTracker.Clear();
            return ApplicationResult<DirectionInstructionResponse>.Conflict(
                "Vous avez deja accuse reception de cette instruction.");
        }

        return ApplicationResult<DirectionInstructionResponse>.Success(
            Map(instruction, actor.UserName, DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    private async Task SaveAsync(OperationContext actor, string action, Guid id, CancellationToken ct)
    {
        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, id.ToString(), actor.IpAddress, null), ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    private static DirectionInstructionResponse Map(DirectionInstruction instruction, string actor, DateOnly today) => new(
        instruction.Id,
        instruction.HotelUnitCode,
        instruction.Title,
        instruction.Body,
        instruction.Priority,
        instruction.DueOn,
        instruction.Status,
        instruction.IssuedAt,
        instruction.IssuedBy,
        instruction.ClosedAt,
        instruction.ClosedBy,
        instruction.ClosureNote,
        instruction.IsLate(today),
        instruction.AcknowledgementCount,
        instruction.Acknowledgements.Any(a => string.Equals(a.Actor, actor, StringComparison.OrdinalIgnoreCase)),
        instruction.Acknowledgements
            .OrderBy(a => a.AcknowledgedAt)
            .Select(a => new InstructionAcknowledgementResponse(a.Actor, a.AcknowledgedAt))
            .ToList());
}
