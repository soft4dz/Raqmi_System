using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.DataProtection;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.DataProtection;

/// <summary>
/// Protection des donnees : registre des traitements et registre des consentements.
///
/// LE REFUS QUI PORTE LE MODULE : on n'enregistre pas un consentement pour un traitement qui ne
/// repose pas sur le consentement. Une fiche de police relevant d'une obligation legale, un
/// consentement recueilli pour elle serait faux - et pire, il laisserait croire qu'un retrait
/// ferait cesser un traitement que la loi impose.
/// </summary>
public sealed class DataProtectionService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IDataProtectionService
{
    private const string Entity = "data_protection";

    private IQueryable<ProcessingActivity> Activities() => currentScope.Scope.IsGlobal
        ? db.Set<ProcessingActivity>()
        : db.Set<ProcessingActivity>().Where(activity =>
            activity.HotelUnitCode == null || currentScope.Scope.AllowedUnitCodes.Contains(activity.HotelUnitCode));

    private IQueryable<ConsentRecord> Consents() => currentScope.Scope.IsGlobal
        ? db.Set<ConsentRecord>()
        : db.Set<ConsentRecord>().Where(consent =>
            consent.HotelUnitCode == null || currentScope.Scope.AllowedUnitCodes.Contains(consent.HotelUnitCode));

    public async Task<ApplicationResult<IReadOnlyList<ProcessingActivityResponse>>> GetActivitiesAsync(
        bool includeInactive,
        CancellationToken ct)
    {
        var query = Activities().AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(activity => activity.IsActive);
        }

        var activities = await query.OrderBy(activity => activity.Code).Take(500).ToListAsync(ct);
        var codes = activities.Select(activity => activity.Code).ToArray();

        var consents = await Consents()
            .AsNoTracking()
            .Where(consent => codes.Contains(consent.ActivityCode))
            .Select(consent => new { consent.ActivityCode, consent.WithdrawnOn })
            .ToListAsync(ct);

        var byActivity = consents.GroupBy(entry => entry.ActivityCode).ToDictionary(
            group => group.Key,
            group => (Active: group.Count(entry => entry.WithdrawnOn is null),
                      Withdrawn: group.Count(entry => entry.WithdrawnOn is not null)));

        return ApplicationResult<IReadOnlyList<ProcessingActivityResponse>>.Success(
            activities.Select(activity =>
            {
                var counts = byActivity.GetValueOrDefault(activity.Code);
                return MapActivity(activity, counts.Active, counts.Withdrawn);
            }).ToList());
    }

    public async Task<ApplicationResult<ProcessingActivityResponse>> CreateActivityAsync(
        CreateProcessingActivityRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<ProcessingActivityResponse>.NotFound("Unite inaccessible.");
        }

        ProcessingActivity activity;

        try
        {
            activity = new ProcessingActivity(
                request.Code,
                request.Name,
                request.Purpose,
                request.LegalBasis,
                request.DataCategories,
                request.Recipients,
                request.RetentionMonths,
                request.Owner,
                unit);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<ProcessingActivityResponse>.Validation(exception.Message);
        }

        activity.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(activity);

        try
        {
            await SaveAsync(actor, "data_protection.activity.created", activity.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ProcessingActivityResponse>.Conflict($"Le traitement {activity.Code} existe deja.");
        }

        return ApplicationResult<ProcessingActivityResponse>.Success(MapActivity(activity, 0, 0));
    }

    public async Task<ApplicationResult<ProcessingActivityResponse>> DeactivateActivityAsync(
        Guid activityId,
        OperationContext actor,
        CancellationToken ct)
    {
        var activity = await Activities().SingleOrDefaultAsync(current => current.Id == activityId, ct);

        if (activity is null)
        {
            return ApplicationResult<ProcessingActivityResponse>.NotFound("Traitement inaccessible.");
        }

        activity.Deactivate();
        activity.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, "data_protection.activity.deactivated", activity.Id, ct);

        return ApplicationResult<ProcessingActivityResponse>.Success(MapActivity(activity, 0, 0));
    }

    public async Task<ApplicationResult<IReadOnlyList<ConsentRecordResponse>>> GetConsentsAsync(
        string? activityCode,
        bool onlyActive,
        CancellationToken ct)
    {
        var query = Consents().AsNoTracking();

        var normalized = activityCode?.Trim().ToUpperInvariant();

        if (!string.IsNullOrEmpty(normalized))
        {
            query = query.Where(consent => consent.ActivityCode == normalized);
        }

        if (onlyActive)
        {
            query = query.Where(consent => consent.WithdrawnOn == null);
        }

        var rows = await query
            .Join(db.Set<ProcessingActivity>().AsNoTracking(), c => c.ActivityCode, a => a.Code,
                (c, a) => new { Consent = c, Activity = a })
            .OrderByDescending(x => x.Consent.GivenOn)
            .ThenBy(x => x.Consent.SubjectReference)
            .Take(1000)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<ConsentRecordResponse>>.Success(
            rows.Select(x => MapConsent(x.Consent, x.Activity.Name)).ToList());
    }

    public async Task<ApplicationResult<ConsentRecordResponse>> RecordConsentAsync(
        CreateConsentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var code = request.ActivityCode?.Trim().ToUpperInvariant() ?? string.Empty;

        var activity = await Activities().AsNoTracking().SingleOrDefaultAsync(current => current.Code == code, ct);

        if (activity is null)
        {
            return ApplicationResult<ConsentRecordResponse>.NotFound("Traitement inaccessible.");
        }

        if (!activity.IsActive)
        {
            return ApplicationResult<ConsentRecordResponse>.Validation($"Le traitement {activity.Code} est desactive.");
        }

        // LE REFUS CENTRAL DU MODULE. Enregistrer un consentement sur un traitement fonde sur une
        // obligation legale ou un contrat laisserait croire qu'un retrait ferait cesser un
        // traitement que la loi impose. On le dit, on ne l'enregistre pas.
        if (!activity.RequiresConsent)
        {
            return ApplicationResult<ConsentRecordResponse>.Validation(
                $"Le traitement {activity.Code} repose sur « {DescribeBasis(activity.LegalBasis)} », pas sur le consentement : "
                + "aucun consentement n'a a etre recueilli pour lui, et son retrait ne le ferait pas cesser.");
        }

        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<ConsentRecordResponse>.NotFound("Unite inaccessible.");
        }

        ConsentRecord consent;

        try
        {
            consent = new ConsentRecord(
                activity.Code, request.SubjectReference, request.SubjectName, request.Channel, request.GivenOn, unit);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<ConsentRecordResponse>.Validation(exception.Message);
        }

        consent.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(consent);

        try
        {
            await SaveAsync(actor, "data_protection.consent.recorded", consent.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ConsentRecordResponse>.Conflict(
                "Cette personne a deja un consentement en cours pour ce traitement.");
        }

        return ApplicationResult<ConsentRecordResponse>.Success(MapConsent(consent, activity.Name));
    }

    public async Task<ApplicationResult<ConsentRecordResponse>> WithdrawConsentAsync(
        Guid consentId,
        WithdrawConsentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var consent = await Consents().SingleOrDefaultAsync(current => current.Id == consentId, ct);

        if (consent is null)
        {
            return ApplicationResult<ConsentRecordResponse>.NotFound("Consentement inaccessible.");
        }

        try
        {
            consent.Withdraw(request.WithdrawnOn, request.Note);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ConsentRecordResponse>.Validation(exception.Message);
        }

        consent.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, "data_protection.consent.withdrawn", consent.Id, ct);

        var name = await db.Set<ProcessingActivity>()
            .AsNoTracking()
            .Where(activity => activity.Code == consent.ActivityCode)
            .Select(activity => activity.Name)
            .SingleAsync(ct);

        return ApplicationResult<ConsentRecordResponse>.Success(MapConsent(consent, name));
    }

    private static string DescribeBasis(ProcessingLegalBasis basis) => basis switch
    {
        ProcessingLegalBasis.Contract => "l'execution du contrat",
        ProcessingLegalBasis.LegalObligation => "une obligation legale",
        ProcessingLegalBasis.LegitimateInterest => "l'interet legitime",
        _ => "le consentement"
    };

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

    private static ProcessingActivityResponse MapActivity(ProcessingActivity activity, int active, int withdrawn) => new(
        activity.Id, activity.Code, activity.Name, activity.Purpose, activity.LegalBasis, activity.DataCategories,
        activity.Recipients, activity.RetentionMonths, activity.Owner, activity.HotelUnitCode, activity.IsActive,
        activity.RequiresConsent, active, withdrawn);

    private static ConsentRecordResponse MapConsent(ConsentRecord consent, string activityName) => new(
        consent.Id, consent.ActivityCode, activityName, consent.SubjectReference, consent.SubjectName,
        consent.Channel, consent.GivenOn, consent.WithdrawnOn, consent.WithdrawalNote, consent.HotelUnitCode,
        consent.IsActive);
}
