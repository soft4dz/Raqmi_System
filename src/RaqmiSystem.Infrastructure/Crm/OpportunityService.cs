using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Crm;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Crm;

/// <summary>
/// Pipeline de prospection.
///
/// PERIMETRE D'UNITE FACULTATIF, comme les contrats fournisseurs : une affaire de groupe - un
/// seminaire reparti sur deux hotels - ne porte pas d'unite. Un responsable restreint voit ses
/// unites et le groupe.
///
/// L'AFFAIRE NE CREE RIEN AILLEURS. Gagner marque gagne ; ouvrir la fiche client, la reservation
/// ou l'allotement reste un geste humain dans les modules 10.4, 10 et 10.6. Automatiser la
/// creation depuis ici ferait ecrire ce module dans trois autres, et c'est exactement le couplage
/// que ce lot evite.
/// </summary>
public sealed class OpportunityService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IOpportunityService
{
    private const string Entity = "opportunity";

    private IQueryable<Opportunity> Opportunities() => currentScope.Scope.IsGlobal
        ? db.Set<Opportunity>()
        : db.Set<Opportunity>().Where(opportunity =>
            opportunity.HotelUnitCode == null
            || currentScope.Scope.AllowedUnitCodes.Contains(opportunity.HotelUnitCode));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ApplicationResult<IReadOnlyList<OpportunityResponse>>> GetAsync(
        bool includeClosed,
        CancellationToken ct)
    {
        var query = Opportunities().AsNoTracking();

        if (!includeClosed)
        {
            query = query.Where(opportunity =>
                opportunity.Stage != OpportunityStage.Gagne && opportunity.Stage != OpportunityStage.Perdu);
        }

        var opportunities = await query
            // L'entonnoir se lit du plus avance au plus froid, puis par relance la plus urgente.
            .OrderByDescending(opportunity => opportunity.Stage)
            .ThenBy(opportunity => opportunity.NextActionOn)
            .Take(500)
            .ToListAsync(ct);

        var today = Today;

        return ApplicationResult<IReadOnlyList<OpportunityResponse>>.Success(
            opportunities.Select(opportunity => Map(opportunity, today)).ToList());
    }

    public async Task<ApplicationResult<OpportunityResponse>> CreateAsync(
        CreateOpportunityRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<OpportunityResponse>.NotFound("Unite inaccessible.");
        }

        // Meme raison que pour le numero d'anomalie : la reference se lit puis s'ecrit.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var reference = await NextReferenceAsync(ct);
            var now = DateTimeOffset.UtcNow;

            Opportunity opportunity;

            try
            {
                opportunity = new Opportunity(
                    unit,
                    reference,
                    request.Title,
                    request.ProspectName,
                    request.CustomerCode,
                    request.EstimatedAmount,
                    request.ExpectedCloseOn,
                    request.Owner,
                    now);
            }
            catch (ArgumentException exception)
            {
                return ApplicationResult<OpportunityResponse>.Validation(exception.Message);
            }

            opportunity.MarkCreated(actor.UserName, now);
            db.Add(opportunity);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "opportunity.created", Entity,
                    opportunity.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<OpportunityResponse>.Success(Map(opportunity, Today));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<OpportunityResponse>.Conflict(
                "Un autre poste vient d'ouvrir une affaire au meme instant : rien n'a ete enregistre. Reessayez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<OpportunityResponse>.Conflict(
                "Un autre poste a ecrit au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    public Task<ApplicationResult<OpportunityResponse>> MoveAsync(
        Guid opportunityId,
        MoveOpportunityRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            opportunityId,
            (opportunity, now) => opportunity.MoveTo(request.Stage, now),
            actor,
            "opportunity.moved",
            ct);

    public Task<ApplicationResult<OpportunityResponse>> PlanNextActionAsync(
        Guid opportunityId,
        PlanNextActionRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            opportunityId,
            (opportunity, _) => opportunity.PlanNextAction(request.Action, request.On),
            actor,
            "opportunity.planned",
            ct);

    public Task<ApplicationResult<OpportunityResponse>> WinAsync(
        Guid opportunityId,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            opportunityId,
            (opportunity, now) => opportunity.Win(now, actor.UserName),
            actor,
            "opportunity.won",
            ct);

    public Task<ApplicationResult<OpportunityResponse>> LoseAsync(
        Guid opportunityId,
        LoseOpportunityRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            opportunityId,
            (opportunity, now) => opportunity.Lose(request.Reason, now, actor.UserName),
            actor,
            "opportunity.lost",
            ct);

    /// <summary>
    /// Prochaine reference de l'annee civile, comptee sur la table ENTIERE : elle est unique pour
    /// tout le groupe. Une affaire ne se supprime pas, le comptage vaut donc sequence.
    /// </summary>
    private async Task<string> NextReferenceAsync(CancellationToken ct)
    {
        var prefix = $"OPP-{DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)}-";
        var count = await db.Set<Opportunity>().CountAsync(o => o.Reference.StartsWith(prefix), ct);

        return prefix + (count + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    private async Task<ApplicationResult<OpportunityResponse>> MutateAsync(
        Guid opportunityId,
        Action<Opportunity, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var opportunity = await Opportunities().SingleOrDefaultAsync(current => current.Id == opportunityId, ct);

        if (opportunity is null)
        {
            return ApplicationResult<OpportunityResponse>.NotFound("Affaire inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            change(opportunity, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<OpportunityResponse>.Validation(exception.Message);
        }

        opportunity.MarkUpdated(actor.UserName, now);

        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, opportunity.Id.ToString(), actor.IpAddress, null),
            ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return ApplicationResult<OpportunityResponse>.Success(Map(opportunity, Today));
    }

    private static OpportunityResponse Map(Opportunity opportunity, DateOnly today) => new(
        opportunity.Id,
        opportunity.Reference,
        opportunity.HotelUnitCode,
        opportunity.Title,
        opportunity.ProspectName,
        opportunity.CustomerCode,
        opportunity.EstimatedAmount,
        opportunity.ExpectedCloseOn,
        opportunity.Owner,
        opportunity.Stage,
        opportunity.StageChangedAt,
        Math.Max(today.DayNumber - DateOnly.FromDateTime(opportunity.StageChangedAt.UtcDateTime).DayNumber, 0),
        opportunity.NextAction,
        opportunity.NextActionOn,
        opportunity.LostReason,
        opportunity.ClosedAt,
        opportunity.ClosedBy,
        opportunity.IsStale(today));
}
