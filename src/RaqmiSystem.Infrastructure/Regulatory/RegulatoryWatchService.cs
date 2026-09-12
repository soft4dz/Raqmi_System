using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Regulatory;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Regulatory;

/// <summary>
/// Veille juridique et reglementaire.
///
/// PERIMETRE D'UNITE, CAS PARTICULIER ASSUME. Un TEXTE reglementaire ne porte pas d'unite : la
/// loi de finances vaut pour le groupe entier, et la restreindre a une unite n'aurait pas de
/// sens. Les ECHEANCES, elles, portent une unite facultative et sont filtrees : un responsable
/// restreint voit les textes, mais seulement les echeances de ses unites et celles du groupe.
/// </summary>
public sealed class RegulatoryWatchService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IRegulatoryWatchService
{
    private const string Entity = "regulatory";

    private IQueryable<ComplianceDeadline> Deadlines() => currentScope.Scope.IsGlobal
        ? db.Set<ComplianceDeadline>()
        : db.Set<ComplianceDeadline>().Where(deadline =>
            deadline.HotelUnitCode == null || currentScope.Scope.AllowedUnitCodes.Contains(deadline.HotelUnitCode));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ApplicationResult<IReadOnlyList<RegulatoryTextResponse>>> GetTextsAsync(
        bool includeArchived,
        CancellationToken ct)
    {
        var query = db.Set<RegulatoryText>().AsNoTracking();

        if (!includeArchived)
        {
            query = query.Where(text => !text.IsArchived);
        }

        var texts = await query
            .OrderByDescending(text => text.PublishedOn)
            .ThenBy(text => text.Reference)
            .Take(500)
            .ToListAsync(ct);

        var ids = texts.Select(text => text.Id).ToArray();
        var today = Today;

        var deadlines = await Deadlines()
            .AsNoTracking()
            .Where(deadline => ids.Contains(deadline.RegulatoryTextId) && deadline.Status == ComplianceDeadlineStatus.Open)
            .Select(deadline => new { deadline.RegulatoryTextId, deadline.DueOn })
            .ToListAsync(ct);

        var byText = deadlines.GroupBy(entry => entry.RegulatoryTextId).ToDictionary(
            group => group.Key,
            group => (Open: group.Count(), Late: group.Count(entry => entry.DueOn < today)));

        return ApplicationResult<IReadOnlyList<RegulatoryTextResponse>>.Success(
            texts.Select(text =>
            {
                var counts = byText.GetValueOrDefault(text.Id);

                return new RegulatoryTextResponse(
                    text.Id, text.Reference, text.Title, text.Source, text.PublishedOn, text.Summary, text.Url,
                    text.Impact, text.ImpactNote, text.AssessedAt, text.AssessedBy, text.IsArchived,
                    counts.Open, counts.Late);
            }).ToList());
    }

    public async Task<ApplicationResult<RegulatoryTextResponse>> CreateTextAsync(
        CreateRegulatoryTextRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        RegulatoryText text;

        try
        {
            text = new RegulatoryText(request.Reference, request.Title, request.Source, request.PublishedOn, request.Summary, request.Url);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<RegulatoryTextResponse>.Validation(exception.Message);
        }

        text.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(text);

        try
        {
            await SaveAsync(actor, "regulatory.text.created", text.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<RegulatoryTextResponse>.Conflict($"La reference {text.Reference} est deja suivie.");
        }

        return ApplicationResult<RegulatoryTextResponse>.Success(MapText(text, 0, 0));
    }

    public Task<ApplicationResult<RegulatoryTextResponse>> AssessTextAsync(
        Guid textId,
        AssessRegulatoryTextRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        return MutateTextAsync(
            textId,
            text => text.Assess(request.Impact, request.Note, DateTimeOffset.UtcNow, actor.UserName),
            actor,
            "regulatory.text.assessed",
            ct);
    }

    public Task<ApplicationResult<RegulatoryTextResponse>> ArchiveTextAsync(
        Guid textId,
        OperationContext actor,
        CancellationToken ct)
    {
        return MutateTextAsync(textId, text => text.Archive(), actor, "regulatory.text.archived", ct);
    }

    public async Task<ApplicationResult<IReadOnlyList<ComplianceDeadlineResponse>>> GetDeadlinesAsync(
        bool onlyOpen,
        CancellationToken ct)
    {
        var query = Deadlines().AsNoTracking();

        if (onlyOpen)
        {
            query = query.Where(deadline => deadline.Status == ComplianceDeadlineStatus.Open);
        }

        var rows = await query
            .Join(db.Set<RegulatoryText>().AsNoTracking(), d => d.RegulatoryTextId, t => t.Id, (d, t) => new { Deadline = d, Text = t })
            .OrderBy(x => x.Deadline.Status)
            .ThenBy(x => x.Deadline.DueOn)
            .Take(500)
            .ToListAsync(ct);

        var today = Today;

        return ApplicationResult<IReadOnlyList<ComplianceDeadlineResponse>>.Success(
            rows.Select(x => MapDeadline(x.Deadline, x.Text.Reference, today)).ToList());
    }

    public async Task<ApplicationResult<ComplianceDeadlineResponse>> CreateDeadlineAsync(
        CreateComplianceDeadlineRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var text = await db.Set<RegulatoryText>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == request.RegulatoryTextId, ct);

        if (text is null)
        {
            return ApplicationResult<ComplianceDeadlineResponse>.NotFound("Texte introuvable.");
        }

        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<ComplianceDeadlineResponse>.NotFound("Unite inaccessible.");
        }

        ComplianceDeadline deadline;

        try
        {
            deadline = new ComplianceDeadline(text.Id, unit, request.Label, request.DueOn, request.Owner);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<ComplianceDeadlineResponse>.Validation(exception.Message);
        }

        deadline.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(deadline);
        await SaveAsync(actor, "regulatory.deadline.created", deadline.Id, ct);

        return ApplicationResult<ComplianceDeadlineResponse>.Success(MapDeadline(deadline, text.Reference, Today));
    }

    public async Task<ApplicationResult<ComplianceDeadlineResponse>> SettleDeadlineAsync(
        Guid deadlineId,
        SettleComplianceDeadlineRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var deadline = await Deadlines().SingleOrDefaultAsync(current => current.Id == deadlineId, ct);

        if (deadline is null)
        {
            return ApplicationResult<ComplianceDeadlineResponse>.NotFound("Echeance inaccessible.");
        }

        try
        {
            deadline.Settle(request.Waived, request.SettledOn, request.Note);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ComplianceDeadlineResponse>.Validation(exception.Message);
        }

        deadline.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, "regulatory.deadline.settled", deadline.Id, ct);

        var reference = await db.Set<RegulatoryText>()
            .AsNoTracking()
            .Where(text => text.Id == deadline.RegulatoryTextId)
            .Select(text => text.Reference)
            .SingleAsync(ct);

        return ApplicationResult<ComplianceDeadlineResponse>.Success(MapDeadline(deadline, reference, Today));
    }

    private async Task<ApplicationResult<RegulatoryTextResponse>> MutateTextAsync(
        Guid textId,
        Action<RegulatoryText> mutation,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var text = await db.Set<RegulatoryText>().SingleOrDefaultAsync(current => current.Id == textId, ct);

        if (text is null)
        {
            return ApplicationResult<RegulatoryTextResponse>.NotFound("Texte introuvable.");
        }

        try
        {
            mutation(text);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<RegulatoryTextResponse>.Validation(exception.Message);
        }

        text.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, action, text.Id, ct);

        return ApplicationResult<RegulatoryTextResponse>.Success(MapText(text, 0, 0));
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

    private static RegulatoryTextResponse MapText(RegulatoryText text, int open, int late) => new(
        text.Id, text.Reference, text.Title, text.Source, text.PublishedOn, text.Summary, text.Url,
        text.Impact, text.ImpactNote, text.AssessedAt, text.AssessedBy, text.IsArchived, open, late);

    private static ComplianceDeadlineResponse MapDeadline(ComplianceDeadline deadline, string reference, DateOnly today) => new(
        deadline.Id, deadline.RegulatoryTextId, reference, deadline.HotelUnitCode, deadline.Label,
        deadline.DueOn, deadline.Owner, deadline.Status, deadline.SettledOn, deadline.SettlementNote,
        deadline.IsLate(today));
}
