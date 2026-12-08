using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.TimeClock;
using RaqmiSystem.Domain.HumanResources;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.TimeClock;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.TimeClock;

/// <summary>
/// Pointeuses et badgeuses : import des passages et rapprochement avec les collaborateurs.
///
/// LE RAPPROCHEMENT SE FAIT SUR <c>Employee.BadgeId</c>, qui existait deja dans le domaine RH :
/// ce module n'ajoute aucune colonne a la paie et ne la modifie pas. Il lit le referentiel, il
/// n'y touche pas.
/// </summary>
public sealed class TimeClockService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : ITimeClockService
{
    private const string Entity = "timeclock";

    private IQueryable<TimeClockDevice> Devices() => currentScope.Scope.IsGlobal
        ? db.Set<TimeClockDevice>()
        : db.Set<TimeClockDevice>().Where(device => currentScope.Scope.AllowedUnitCodes.Contains(device.HotelUnitCode));

    private IQueryable<ClockingImport> Imports() => currentScope.Scope.IsGlobal
        ? db.Set<ClockingImport>()
        : db.Set<ClockingImport>().Where(import => currentScope.Scope.AllowedUnitCodes.Contains(import.HotelUnitCode));

    private IQueryable<ClockingRecord> Records() => currentScope.Scope.IsGlobal
        ? db.Set<ClockingRecord>()
        : db.Set<ClockingRecord>().Where(record => currentScope.Scope.AllowedUnitCodes.Contains(record.HotelUnitCode));

    // ------------------------------------------------------------------ Badgeuses

    public async Task<ApplicationResult<IReadOnlyList<TimeClockDeviceResponse>>> GetDevicesAsync(
        bool includeInactive,
        CancellationToken ct)
    {
        var query = Devices().AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(device => device.IsActive);
        }

        var devices = await query.OrderBy(device => device.HotelUnitCode).ThenBy(device => device.Code).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;

        return ApplicationResult<IReadOnlyList<TimeClockDeviceResponse>>.Success(
            devices.Select(device => new TimeClockDeviceResponse(
                device.Id, device.HotelUnitCode, device.Code, device.Label, device.Location,
                device.LastImportAt, device.IsActive, device.IsSilent(now))).ToList());
    }

    public async Task<ApplicationResult<TimeClockDeviceResponse>> CreateDeviceAsync(
        CreateTimeClockDeviceRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<TimeClockDeviceResponse>.NotFound("Unite inaccessible.");
        }

        TimeClockDevice device;

        try
        {
            device = new TimeClockDevice(unit, request.Code, request.Label, request.Location);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<TimeClockDeviceResponse>.Validation(exception.Message);
        }

        device.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(device);

        try
        {
            await SaveAsync(actor, "timeclock.device.created", device.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<TimeClockDeviceResponse>.Conflict($"La badgeuse {device.Code} existe deja.");
        }

        return ApplicationResult<TimeClockDeviceResponse>.Success(new TimeClockDeviceResponse(
            device.Id, device.HotelUnitCode, device.Code, device.Label, device.Location, null, true, true));
    }

    // ------------------------------------------------------------------ Imports

    public async Task<ApplicationResult<IReadOnlyList<ClockingImportResponse>>> GetImportsAsync(CancellationToken ct)
    {
        var imports = await Imports()
            .AsNoTracking()
            .OrderByDescending(import => import.ImportedAt)
            .Take(200)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<ClockingImportResponse>>.Success(imports.Select(MapImport).ToList());
    }

    public async Task<ApplicationResult<ClockingImportResponse>> ImportAsync(
        ImportClockingsRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var deviceCode = request.DeviceCode?.Trim().ToUpperInvariant() ?? string.Empty;

        var device = await Devices().SingleOrDefaultAsync(current => current.Code == deviceCode, ct);

        if (device is null)
        {
            return ApplicationResult<ClockingImportResponse>.NotFound("Badgeuse inaccessible.");
        }

        if (!device.IsActive)
        {
            return ApplicationResult<ClockingImportResponse>.Validation($"La badgeuse {device.Code} est desactivee.");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            return ApplicationResult<ClockingImportResponse>.Validation("Le lot ne contient aucun pointage.");
        }

        if (request.Lines.Count > 20_000)
        {
            return ApplicationResult<ClockingImportResponse>.Validation(
                "Un import porte au maximum 20 000 pointages : decoupez le fichier.");
        }

        var now = DateTimeOffset.UtcNow;

        // LES DOUBLONS SONT DETECTES AVANT D'ECRIRE, pas rattrapes sur violation d'index. Un
        // fichier de badgeuse est reimporte en entier des qu'une connexion coupe ; sans ce filtre
        // l'import entier echouerait sur la premiere ligne deja connue au lieu de n'ecarter
        // qu'elle. L'index unique reste la garantie ultime contre deux imports SIMULTANES.
        var from = request.Lines.Min(line => line.StampedAt);
        var to = request.Lines.Max(line => line.StampedAt);

        var existing = await db.Set<ClockingRecord>()
            .AsNoTracking()
            .Where(record => record.DeviceCode == device.Code && record.StampedAt >= from && record.StampedAt <= to)
            .Select(record => new { record.BadgeNumber, record.StampedAt })
            .ToListAsync(ct);

        var known = existing
            .Select(entry => (entry.BadgeNumber, entry.StampedAt))
            .ToHashSet();

        var badges = await db.Set<Employee>()
            .AsNoTracking()
            .Where(employee => employee.HotelUnitCode == device.HotelUnitCode && employee.BadgeId != null)
            .Select(employee => new { employee.Id, employee.EmployeeNumber, employee.BadgeId, employee.Status })
            .ToListAsync(ct);

        var byBadge = badges
            .GroupBy(entry => entry.BadgeId!.ToUpperInvariant())
            .ToDictionary(group => group.Key, group => group.First());

        var import = new ClockingImport(device.Code, device.HotelUnitCode, request.Source, now, actor.UserName);
        import.MarkCreated(actor.UserName, now);
        db.Add(import);

        var matched = 0;
        var rejected = 0;
        var duplicates = 0;
        var seen = new HashSet<(string Badge, DateTimeOffset At)>();

        foreach (var line in request.Lines)
        {
            string badge;
            ClockingRecord record;

            try
            {
                record = new ClockingRecord(
                    import.Id,
                    device.Code,
                    device.HotelUnitCode,
                    line.BadgeNumber,
                    line.StampedAt,
                    BusinessClock.DateOf(line.StampedAt),
                    line.Direction);
                badge = record.BadgeNumber;
            }
            catch (ArgumentException exception)
            {
                db.ChangeTracker.Clear();
                return ApplicationResult<ClockingImportResponse>.Validation(exception.Message);
            }

            // Doublon deja en base, ou repete DANS le meme fichier : les deux sont ecartes.
            if (!seen.Add((badge, line.StampedAt)) || known.Contains((badge, line.StampedAt)))
            {
                duplicates++;
                continue;
            }

            if (byBadge.TryGetValue(badge, out var employee))
            {
                if (employee.Status == EmployeeStatus.Active)
                {
                    record.MatchTo(employee.Id, employee.EmployeeNumber);
                    matched++;
                }
                else
                {
                    record.Reject(ClockingRejection.InactiveEmployee);
                    rejected++;
                }
            }
            else
            {
                record.Reject(ClockingRejection.UnknownBadge);
                rejected++;
            }

            db.Add(record);
        }

        import.Summarise(request.Lines.Count, matched, rejected, duplicates);
        device.NoteImport(now);
        device.MarkUpdated(actor.UserName, now);

        try
        {
            await SaveAsync(actor, "timeclock.import.executed", import.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ClockingImportResponse>.Conflict(
                "Un autre import du meme lot est en cours : rien n'a ete enregistre. Reessayez.");
        }

        return ApplicationResult<ClockingImportResponse>.Success(MapImport(import));
    }

    public async Task<ApplicationResult<IReadOnlyList<ClockingRecordResponse>>> GetRecordsAsync(
        DateOnly businessDate,
        string? deviceCode,
        bool onlyRejected,
        CancellationToken ct)
    {
        var query = Records().AsNoTracking().Where(record => record.BusinessDate == businessDate);

        var normalized = deviceCode?.Trim().ToUpperInvariant();

        if (!string.IsNullOrEmpty(normalized))
        {
            query = query.Where(record => record.DeviceCode == normalized);
        }

        if (onlyRejected)
        {
            query = query.Where(record => record.Rejection != ClockingRejection.None);
        }

        var records = await query
            .OrderBy(record => record.DeviceCode)
            .ThenBy(record => record.StampedAt)
            .Take(2000)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<ClockingRecordResponse>>.Success(records.Select(MapRecord).ToList());
    }

    public async Task<ApplicationResult<int>> ReconcileAsync(
        DateOnly businessDate,
        OperationContext actor,
        CancellationToken ct)
    {
        // Le geste qui SUIT la creation du badge manquant en RH : on rejoue le rapprochement sur
        // les seules lignes rejetees. Les lignes deja rattachees ne sont pas retouchees.
        var rejected = await Records()
            .Where(record => record.BusinessDate == businessDate && record.Rejection != ClockingRejection.None)
            .ToListAsync(ct);

        if (rejected.Count == 0)
        {
            return ApplicationResult<int>.Success(0);
        }

        var units = rejected.Select(record => record.HotelUnitCode).Distinct().ToArray();

        var badges = await db.Set<Employee>()
            .AsNoTracking()
            .Where(employee => units.Contains(employee.HotelUnitCode) && employee.BadgeId != null)
            .Select(employee => new { employee.Id, employee.EmployeeNumber, employee.BadgeId, employee.HotelUnitCode, employee.Status })
            .ToListAsync(ct);

        var byUnitBadge = badges
            .GroupBy(entry => (entry.HotelUnitCode, Badge: entry.BadgeId!.ToUpperInvariant()))
            .ToDictionary(group => group.Key, group => group.First());

        var repaired = 0;

        foreach (var record in rejected)
        {
            if (byUnitBadge.TryGetValue((record.HotelUnitCode, record.BadgeNumber), out var employee)
                && employee.Status == EmployeeStatus.Active)
            {
                record.MatchTo(employee.Id, employee.EmployeeNumber);
                repaired++;
            }
        }

        if (repaired > 0)
        {
            await SaveAsync(actor, "timeclock.reconciled", Guid.Empty, ct);
        }

        return ApplicationResult<int>.Success(repaired);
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

    private static ClockingImportResponse MapImport(ClockingImport import) => new(
        import.Id, import.DeviceCode, import.HotelUnitCode, import.Source, import.ImportedAt, import.ImportedBy,
        import.TotalRows, import.MatchedRows, import.RejectedRows, import.DuplicateRows);

    private static ClockingRecordResponse MapRecord(ClockingRecord record) => new(
        record.Id, record.DeviceCode, record.BadgeNumber, record.StampedAt, record.BusinessDate,
        record.Direction, record.EmployeeNumber, record.Rejection, record.IsMatched);
}
