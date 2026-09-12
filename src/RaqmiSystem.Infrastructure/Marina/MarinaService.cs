using System.Data;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Marina;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Marina;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Marina;

/// <summary>
/// PortMaster : emplacements, bateaux et contrats d'amarrage.
///
/// Toutes les requetes sont filtrees sur le perimetre du jeton (<see cref="ICurrentUnitScope"/>),
/// listes comme acces par identifiant : ces routes designent leurs objets par Guid, le filtre
/// d'API ne peut donc rien en dire.
/// </summary>
public sealed class MarinaService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IMarinaService
{
    private const string Entity = "marina";

    private IQueryable<Berth> Berths() => currentScope.Scope.IsGlobal
        ? db.Set<Berth>()
        : db.Set<Berth>().Where(berth => currentScope.Scope.AllowedUnitCodes.Contains(berth.HotelUnitCode));

    private IQueryable<Vessel> Vessels() => currentScope.Scope.IsGlobal
        ? db.Set<Vessel>()
        : db.Set<Vessel>().Where(vessel => currentScope.Scope.AllowedUnitCodes.Contains(vessel.HotelUnitCode));

    private IQueryable<BerthAssignment> Assignments() => currentScope.Scope.IsGlobal
        ? db.Set<BerthAssignment>()
        : db.Set<BerthAssignment>().Where(a => currentScope.Scope.AllowedUnitCodes.Contains(a.HotelUnitCode));

    // ------------------------------------------------------------------ Emplacements

    public async Task<ApplicationResult<IReadOnlyList<BerthResponse>>> GetBerthsAsync(bool includeInactive, CancellationToken ct)
    {
        var query = Berths().AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(berth => berth.IsActive);
        }

        var berths = await query.OrderBy(berth => berth.HotelUnitCode).ThenBy(berth => berth.Code).ToListAsync(ct);
        var ids = berths.Select(berth => berth.Id).ToArray();

        // Une seule requete pour l'occupation de tout le port : peindre la liste ne doit pas
        // couter une requete par emplacement.
        var occupied = await Assignments()
            .AsNoTracking()
            .Where(a => ids.Contains(a.BerthId) && a.Status == BerthAssignmentStatus.Active)
            .Join(db.Set<Vessel>().AsNoTracking(), a => a.VesselId, v => v.Id, (a, v) => new { a.BerthId, v.Registration })
            .ToListAsync(ct);

        var byBerth = occupied
            .GroupBy(entry => entry.BerthId)
            .ToDictionary(group => group.Key, group => group.First().Registration);

        return ApplicationResult<IReadOnlyList<BerthResponse>>.Success(
            berths.Select(berth => new BerthResponse(
                berth.Id,
                berth.HotelUnitCode,
                berth.Code,
                berth.Label,
                berth.MaxLengthMeters,
                berth.MaxBeamMeters,
                berth.MaxDraftMeters,
                berth.MonthlyRate,
                berth.IsActive,
                byBerth.ContainsKey(berth.Id),
                byBerth.GetValueOrDefault(berth.Id))).ToList());
    }

    public async Task<ApplicationResult<BerthResponse>> CreateBerthAsync(
        CreateBerthRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<BerthResponse>.NotFound("Unite inaccessible.");
        }

        Berth berth;

        try
        {
            berth = new Berth(
                unit,
                request.Code,
                request.Label,
                request.MaxLengthMeters,
                request.MaxBeamMeters,
                request.MaxDraftMeters,
                request.MonthlyRate);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<BerthResponse>.Validation(exception.Message);
        }

        berth.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(berth);

        try
        {
            await SaveAsync(actor, "marina.berth.created", berth.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<BerthResponse>.Conflict($"L'emplacement {berth.Code} existe deja pour cette unite.");
        }

        return ApplicationResult<BerthResponse>.Success(new BerthResponse(
            berth.Id, berth.HotelUnitCode, berth.Code, berth.Label,
            berth.MaxLengthMeters, berth.MaxBeamMeters, berth.MaxDraftMeters,
            berth.MonthlyRate, berth.IsActive, false, null));
    }

    // ------------------------------------------------------------------ Bateaux

    public async Task<ApplicationResult<IReadOnlyList<VesselResponse>>> GetVesselsAsync(CancellationToken ct)
    {
        var vessels = await Vessels()
            .AsNoTracking()
            .OrderBy(vessel => vessel.HotelUnitCode)
            .ThenBy(vessel => vessel.Registration)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<VesselResponse>>.Success(vessels.Select(MapVessel).ToList());
    }

    public async Task<ApplicationResult<VesselResponse>> CreateVesselAsync(
        CreateVesselRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<VesselResponse>.NotFound("Unite inaccessible.");
        }

        Vessel vessel;

        try
        {
            vessel = new Vessel(
                unit,
                request.Registration,
                request.Name,
                request.OwnerName,
                request.LengthMeters,
                request.BeamMeters,
                request.DraftMeters,
                request.OwnerPhone);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<VesselResponse>.Validation(exception.Message);
        }

        vessel.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(vessel);

        try
        {
            await SaveAsync(actor, "marina.vessel.created", vessel.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<VesselResponse>.Conflict($"L'immatriculation {vessel.Registration} est deja enregistree.");
        }

        return ApplicationResult<VesselResponse>.Success(MapVessel(vessel));
    }

    // ------------------------------------------------------------------ Contrats

    public async Task<ApplicationResult<IReadOnlyList<BerthAssignmentResponse>>> GetAssignmentsAsync(
        bool onlyActive,
        CancellationToken ct)
    {
        var query = Assignments().AsNoTracking();

        if (onlyActive)
        {
            query = query.Where(a => a.Status == BerthAssignmentStatus.Active);
        }

        var rows = await query
            .Join(db.Set<Berth>().AsNoTracking(), a => a.BerthId, b => b.Id, (a, b) => new { Assignment = a, Berth = b })
            .Join(db.Set<Vessel>().AsNoTracking(), x => x.Assignment.VesselId, v => v.Id, (x, v) => new { x.Assignment, x.Berth, Vessel = v })
            .OrderByDescending(x => x.Assignment.FromDate)
            .ThenBy(x => x.Berth.Code)
            .Take(500)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<BerthAssignmentResponse>>.Success(
            rows.Select(x => Map(x.Assignment, x.Berth, x.Vessel)).ToList());
    }

    public async Task<ApplicationResult<BerthAssignmentResponse>> CreateAssignmentAsync(
        CreateBerthAssignmentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        // TOUT LE CONTROLE TIENT DANS UNE TRANSACTION SERIALIZABLE. Le chevauchement se lit puis
        // s'ecrit : deux capitaines qui affectent le meme emplacement au meme instant liraient
        // tous deux « libre ». L'index unique filtre ferme la course, la transaction la rend
        // rejouable proprement.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var berth = await Berths().SingleOrDefaultAsync(current => current.Id == request.BerthId, ct);

            if (berth is null)
            {
                return ApplicationResult<BerthAssignmentResponse>.NotFound("Emplacement inaccessible.");
            }

            var vessel = await Vessels().SingleOrDefaultAsync(current => current.Id == request.VesselId, ct);

            if (vessel is null)
            {
                return ApplicationResult<BerthAssignmentResponse>.NotFound("Bateau inaccessible.");
            }

            var overlapping = await db.Set<BerthAssignment>()
                .Where(a => a.BerthId == berth.Id && a.Status == BerthAssignmentStatus.Active)
                .ToListAsync(ct);

            if (overlapping.Any(a => a.Overlaps(request.FromDate, request.ToDate)))
            {
                return ApplicationResult<BerthAssignmentResponse>.Conflict(
                    $"L'emplacement {berth.Code} est deja occupe sur tout ou partie de cette periode.");
            }

            BerthAssignment assignment;

            try
            {
                assignment = new BerthAssignment(berth, vessel, request.FromDate, request.ToDate, request.Notes);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                return ApplicationResult<BerthAssignmentResponse>.Validation(exception.Message);
            }

            assignment.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
            db.Add(assignment);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "marina.assignment.created", Entity,
                    assignment.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<BerthAssignmentResponse>.Success(Map(assignment, berth, vessel));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<BerthAssignmentResponse>.Conflict(
                "Un contrat vient d'etre pose sur cet emplacement par un autre poste. Actualisez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<BerthAssignmentResponse>.Conflict(
                "Un autre poste a ecrit le meme emplacement au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    public Task<ApplicationResult<BerthAssignmentResponse>> EndAssignmentAsync(
        Guid assignmentId,
        EndBerthAssignmentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        return MutateAsync(
            assignmentId,
            assignment => assignment.End(request.EndedOn, request.Reason),
            actor,
            "marina.assignment.ended",
            ct);
    }

    public Task<ApplicationResult<BerthAssignmentResponse>> CancelAssignmentAsync(
        Guid assignmentId,
        CancelBerthAssignmentRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        return MutateAsync(
            assignmentId,
            assignment => assignment.Cancel(DateOnly.FromDateTime(DateTime.UtcNow), request.Reason),
            actor,
            "marina.assignment.cancelled",
            ct);
    }

    // ------------------------------------------------------------------ Outils

    private async Task<ApplicationResult<BerthAssignmentResponse>> MutateAsync(
        Guid assignmentId,
        Action<BerthAssignment> mutation,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var assignment = await Assignments().SingleOrDefaultAsync(current => current.Id == assignmentId, ct);

        if (assignment is null)
        {
            return ApplicationResult<BerthAssignmentResponse>.NotFound("Contrat inaccessible.");
        }

        try
        {
            mutation(assignment);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<BerthAssignmentResponse>.Validation(exception.Message);
        }

        assignment.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, action, assignment.Id, ct);

        var berth = await db.Set<Berth>().AsNoTracking().SingleAsync(current => current.Id == assignment.BerthId, ct);
        var vessel = await db.Set<Vessel>().AsNoTracking().SingleAsync(current => current.Id == assignment.VesselId, ct);

        return ApplicationResult<BerthAssignmentResponse>.Success(Map(assignment, berth, vessel));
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

    private static VesselResponse MapVessel(Vessel vessel) => new(
        vessel.Id, vessel.HotelUnitCode, vessel.Registration, vessel.Name, vessel.OwnerName,
        vessel.OwnerPhone, vessel.LengthMeters, vessel.BeamMeters, vessel.DraftMeters);

    private static BerthAssignmentResponse Map(BerthAssignment assignment, Berth berth, Vessel vessel) => new(
        assignment.Id,
        assignment.HotelUnitCode,
        assignment.BerthId,
        berth.Code,
        assignment.VesselId,
        vessel.Registration,
        vessel.Name,
        assignment.FromDate,
        assignment.ToDate,
        assignment.MonthlyRate,
        assignment.Status,
        assignment.EndedOn,
        assignment.ClosureReason,
        assignment.Notes);
}
