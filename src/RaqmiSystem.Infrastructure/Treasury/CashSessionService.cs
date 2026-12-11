using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Treasury;

/// <summary>
/// Sessions de caisse (P1-13). Le rattachement des encaissements a la session ouverte, et le
/// refus d'un encaissement en especes sans session, vivent dans <see cref="CashSessionGuard"/>,
/// appele par <see cref="TreasuryService"/> : c'est la seule porte par laquelle passent les
/// encaissements de la reception, des factures (folio, creances) et du guichet de tresorerie.
///
/// LES MONTANTS SONT ADDITIONNES EN MEMOIRE, jamais par un SUM SQL : le fournisseur SQLite des
/// tests ne sait pas sommer des decimaux, et une session ne porte que quelques dizaines
/// d'encaissements.
/// </summary>
public sealed class CashSessionService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter,
    ICurrentUnitScope currentScope) : ICashSessionService
{
    private const string RegisterEntityName = "finance.cash_registers";
    private const string SessionEntityName = "finance.cash_sessions";

    // ---------------------------------------------------------------- caisses

    public async Task<IReadOnlyList<CashRegisterResponse>> ListRegistersAsync(
        string? hotelUnitCode,
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var query = ScopedRegisters().AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(register => register.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            var unit = hotelUnitCode.Trim().ToUpperInvariant();
            query = query.Where(register => register.HotelUnitCode == unit);
        }

        var registers = await query
            .OrderBy(register => register.HotelUnitCode)
            .ThenBy(register => register.Code)
            .ToArrayAsync(cancellationToken);

        var ids = registers.Select(register => register.Id).ToArray();

        var openSessions = await dbContext.Set<CashSession>()
            .AsNoTracking()
            .Where(session => ids.Contains(session.CashRegisterId) && session.Status == CashSessionStatus.Open)
            .Select(session => new { session.CashRegisterId, session.Id, session.CashierUserName })
            .ToArrayAsync(cancellationToken);

        var unitNames = await LoadUnitNamesAsync(registers.Select(register => register.HotelUnitCode), cancellationToken);

        return registers
            .Select(register =>
            {
                var open = openSessions.FirstOrDefault(session => session.CashRegisterId == register.Id);
                return MapRegister(register, unitNames.GetValueOrDefault(register.HotelUnitCode), open?.Id, open?.CashierUserName);
            })
            .ToArray();
    }

    public async Task<ApplicationResult<CashRegisterResponse>> CreateRegisterAsync(
        CreateCashRegisterRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        CashRegister register;

        try
        {
            register = new CashRegister(request.HotelUnitCode, request.Code, request.Label, request.VarianceThreshold);
        }
        catch (ArgumentException ex)
        {
            return ApplicationResult<CashRegisterResponse>.Validation(ex.Message);
        }

        if (!currentScope.Scope.Allows(register.HotelUnitCode))
        {
            return ApplicationResult<CashRegisterResponse>.NotFound("Unité introuvable.");
        }

        var unit = await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Code == register.HotelUnitCode, cancellationToken);

        if (unit is null)
        {
            return ApplicationResult<CashRegisterResponse>.Validation("Unité introuvable.");
        }

        if (!unit.IsActive)
        {
            return ApplicationResult<CashRegisterResponse>.Validation("Une caisse ne se crée pas sur une unité inactive.");
        }

        if (await dbContext.Set<CashRegister>().AnyAsync(
                current => current.HotelUnitCode == register.HotelUnitCode && current.Code == register.Code,
                cancellationToken))
        {
            return ApplicationResult<CashRegisterResponse>.Conflict("Une caisse porte déjà ce code dans cette unité.");
        }

        register.MarkCreated(context.UserName, DateTimeOffset.UtcNow);
        dbContext.Set<CashRegister>().Add(register);

        try
        {
            await WriteAuditAsync(
                "finance.cash_register.created",
                RegisterEntityName,
                register.Id,
                context,
                new { register.HotelUnitCode, register.Code, register.Label, register.VarianceThreshold },
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            dbContext.ChangeTracker.Clear();
            return ApplicationResult<CashRegisterResponse>.Conflict("Une caisse porte déjà ce code dans cette unité.");
        }

        return ApplicationResult<CashRegisterResponse>.Success(MapRegister(register, unit.Name, null, null));
    }

    public async Task<ApplicationResult<CashRegisterResponse>> UpdateRegisterAsync(
        Guid id,
        UpdateCashRegisterRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var register = await ScopedRegisters()
            .SingleOrDefaultAsync(current => current.Id == id, cancellationToken);

        if (register is null)
        {
            return ApplicationResult<CashRegisterResponse>.NotFound("Caisse introuvable.");
        }

        var openSession = await dbContext.Set<CashSession>()
            .AsNoTracking()
            .Where(session => session.CashRegisterId == id && session.Status == CashSessionStatus.Open)
            .Select(session => new { session.Id, session.CashierUserName })
            .SingleOrDefaultAsync(cancellationToken);

        if (!request.IsActive && openSession is not null)
        {
            return ApplicationResult<CashRegisterResponse>.Validation(
                "Une caisse dont une session est ouverte ne se désactive pas : clôturez d'abord la session.");
        }

        try
        {
            register.Update(request.Label, request.VarianceThreshold, request.IsActive);
        }
        catch (ArgumentException ex)
        {
            return ApplicationResult<CashRegisterResponse>.Validation(ex.Message);
        }

        register.MarkUpdated(context.UserName, DateTimeOffset.UtcNow);

        await WriteAuditAsync(
            "finance.cash_register.updated",
            RegisterEntityName,
            register.Id,
            context,
            new { register.HotelUnitCode, register.Code, register.Label, register.VarianceThreshold, register.IsActive },
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var unitNames = await LoadUnitNamesAsync([register.HotelUnitCode], cancellationToken);

        return ApplicationResult<CashRegisterResponse>.Success(
            MapRegister(register, unitNames.GetValueOrDefault(register.HotelUnitCode), openSession?.Id, openSession?.CashierUserName));
    }

    // ---------------------------------------------------------------- sessions : lecture

    public async Task<ApplicationResult<IReadOnlyList<CashSessionResponse>>> ListSessionsAsync(
        DateOnly? from,
        DateOnly? to,
        string? hotelUnitCode,
        CashSessionStatus? status,
        bool canSeeAll,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            return ApplicationResult<IReadOnlyList<CashSessionResponse>>.Validation(
                "La date de début ne peut pas suivre la date de fin.");
        }

        var query = ScopedSessions().AsNoTracking();

        if (!canSeeAll)
        {
            query = query.Where(session => session.CashierUserName == context.UserName);
        }

        if (from.HasValue)
        {
            query = query.Where(session => session.BusinessDate >= from.Value);
        }

        if (to.HasValue)
        {
            query = query.Where(session => session.BusinessDate <= to.Value);
        }

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            var unit = hotelUnitCode.Trim().ToUpperInvariant();
            query = query.Where(session => session.HotelUnitCode == unit);
        }

        if (status.HasValue)
        {
            query = query.Where(session => session.Status == status.Value);
        }

        var sessions = await query
            .OrderByDescending(session => session.BusinessDate)
            .Take(500)
            .ToArrayAsync(cancellationToken);

        var registers = await LoadRegistersAsync(sessions.Select(session => session.CashRegisterId), cancellationToken);

        IReadOnlyList<CashSessionResponse> rows = sessions
            .OrderByDescending(session => session.BusinessDate)
            .ThenByDescending(session => session.OpenedAt)
            .Select(session => MapSession(session, registers.GetValueOrDefault(session.CashRegisterId)))
            .ToArray();

        return ApplicationResult<IReadOnlyList<CashSessionResponse>>.Success(rows);
    }

    public async Task<CashSessionDetailResponse?> GetCurrentAsync(OperationContext context, CancellationToken cancellationToken)
    {
        var session = await dbContext.Set<CashSession>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                current => current.CashierUserName == context.UserName && current.Status == CashSessionStatus.Open,
                cancellationToken);

        return session is null ? null : await BuildDetailAsync(session, cancellationToken);
    }

    public async Task<ApplicationResult<CashSessionDetailResponse>> GetAsync(
        Guid id,
        bool canSeeAll,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var session = await ScopedSessions()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == id, cancellationToken);

        if (session is null || (!canSeeAll && !IsCashier(session, context)))
        {
            return ApplicationResult<CashSessionDetailResponse>.NotFound("Session de caisse introuvable.");
        }

        return ApplicationResult<CashSessionDetailResponse>.Success(await BuildDetailAsync(session, cancellationToken));
    }

    // ---------------------------------------------------------------- sessions : gestes

    public async Task<ApplicationResult<CashSessionDetailResponse>> OpenAsync(
        OpenCashSessionRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var register = await ScopedRegisters()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == request.CashRegisterId, cancellationToken);

        if (register is null)
        {
            return ApplicationResult<CashSessionDetailResponse>.NotFound("Caisse introuvable.");
        }

        if (!register.IsActive)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation("Cette caisse est désactivée : aucune session ne s'y ouvre.");
        }

        var unitActive = await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .AnyAsync(unit => unit.Code == register.HotelUnitCode && unit.IsActive, cancellationToken);

        if (!unitActive)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation("L'unité de cette caisse est inactive.");
        }

        var now = DateTimeOffset.UtcNow;
        var businessDate = BusinessClock.DateOf(now);

        // Symetrique de la garde de DailyClosingService : on n'ouvre pas une caisse sur une
        // journee deja close - ses encaissements tomberaient dans un jour fige.
        var dayClosed = await dbContext.Set<DailyClosing>()
            .AsNoTracking()
            .AnyAsync(
                closing => closing.BusinessDate == businessDate
                    && closing.HotelUnitCode == register.HotelUnitCode
                    && closing.Status == ClosingStatus.Closed,
                cancellationToken);

        if (dayClosed)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation(
                "La journée est déjà clôturée pour cette unité : aucune caisse ne s'y ouvre.");
        }

        if (await dbContext.Set<CashSession>().AnyAsync(
                session => session.CashierUserName == context.UserName && session.Status == CashSessionStatus.Open,
                cancellationToken))
        {
            return ApplicationResult<CashSessionDetailResponse>.Conflict(
                "Vous avez déjà une session de caisse ouverte : clôturez-la avant d'en ouvrir une autre.");
        }

        if (await dbContext.Set<CashSession>().AnyAsync(
                session => session.CashRegisterId == register.Id && session.Status == CashSessionStatus.Open,
                cancellationToken))
        {
            return ApplicationResult<CashSessionDetailResponse>.Conflict(
                "Une session est déjà ouverte sur cette caisse.");
        }

        CashSession session;

        try
        {
            session = new CashSession(register.Id, register.HotelUnitCode, context.UserName, businessDate, request.OpeningFloat, now);
        }
        catch (ArgumentException ex)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation(ex.Message);
        }

        session.MarkCreated(context.UserName, now);
        dbContext.Set<CashSession>().Add(session);

        try
        {
            await WriteAuditAsync(
                "finance.cash_session.opened",
                SessionEntityName,
                session.Id,
                context,
                new { session.HotelUnitCode, RegisterCode = register.Code, session.OpeningFloat, session.BusinessDate },
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Les verifications ci-dessus et l'insertion ne sont pas atomiques : deux ouvertures
            // simultanees se departagent sur ux_cash_sessions_open_register / _open_cashier.
            dbContext.ChangeTracker.Clear();
            return ApplicationResult<CashSessionDetailResponse>.Conflict(
                "Une session vient d'être ouverte sur cette caisse ou par vous : rien n'a été écrit.");
        }

        return ApplicationResult<CashSessionDetailResponse>.Success(await BuildDetailAsync(session, cancellationToken));
    }

    public async Task<ApplicationResult<CashSessionDetailResponse>> CloseAsync(
        Guid id,
        CloseCashSessionRequest request,
        bool canCloseForOthers,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var session = await ScopedSessions().SingleOrDefaultAsync(current => current.Id == id, cancellationToken);

        if (session is null || (!canCloseForOthers && !IsCashier(session, context)))
        {
            return ApplicationResult<CashSessionDetailResponse>.NotFound("Session de caisse introuvable.");
        }

        if (!session.IsOpen)
        {
            return ApplicationResult<CashSessionDetailResponse>.Conflict("Cette session de caisse est déjà close.");
        }

        var receipts = await dbContext.Set<CashReceipt>()
            .AsNoTracking()
            .Where(receipt => receipt.CashSessionId == session.Id && receipt.Status != ReceiptStatus.Cancelled)
            .Select(receipt => new { receipt.Method, receipt.Amount, receipt.Status })
            .ToArrayAsync(cancellationToken);

        var drafts = receipts.Count(receipt => receipt.Status == ReceiptStatus.Draft);

        if (drafts > 0)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation(
                $"{drafts} encaissement(s) de la session sont encore en brouillon : confirmez-les ou annulez-les avant la clôture.");
        }

        var counts = request.Counts ?? [];

        if (counts.GroupBy(count => count.Method).Any(group => group.Count() > 1))
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation("Chaque mode de paiement ne se compte qu'une fois.");
        }

        var collected = receipts
            .GroupBy(receipt => receipt.Method)
            .ToDictionary(group => group.Key, group => group.Sum(receipt => receipt.Amount));

        var threshold = await dbContext.Set<CashRegister>()
            .AsNoTracking()
            .Where(register => register.Id == session.CashRegisterId)
            .Select(register => register.VarianceThreshold)
            .SingleAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        IReadOnlyList<CashSessionCount> lines;

        try
        {
            lines = session.Close(
                collected,
                counts.ToDictionary(count => count.Method, count => count.Counted),
                threshold,
                request.Justification,
                context.UserName,
                now);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation(ex.Message);
        }

        session.MarkUpdated(context.UserName, now);
        dbContext.Set<CashSessionCount>().AddRange(lines);

        try
        {
            await WriteAuditAsync(
                "finance.cash_session.closed",
                SessionEntityName,
                session.Id,
                context,
                new
                {
                    session.HotelUnitCode,
                    session.CashierUserName,
                    session.TotalVariance,
                    session.VarianceThreshold,
                    Justified = session.Justification is not null,
                    Lines = lines.Select(line => new
                    {
                        Method = line.Method.ToString(),
                        line.Expected,
                        line.Counted,
                        line.Variance
                    })
                },
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            dbContext.ChangeTracker.Clear();
            return ApplicationResult<CashSessionDetailResponse>.Conflict(
                "Un encaissement vient d'être enregistré sur cette session pendant la clôture : rien n'a été écrit, recomptez.");
        }

        return ApplicationResult<CashSessionDetailResponse>.Success(await BuildDetailAsync(session, cancellationToken));
    }

    public async Task<ApplicationResult<CashSessionDetailResponse>> ValidateAsync(
        Guid id,
        ValidateCashSessionRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var session = await ScopedSessions().SingleOrDefaultAsync(current => current.Id == id, cancellationToken);

        if (session is null)
        {
            return ApplicationResult<CashSessionDetailResponse>.NotFound("Session de caisse introuvable.");
        }

        if (session.Status == CashSessionStatus.Validated)
        {
            return ApplicationResult<CashSessionDetailResponse>.Conflict("Cette session de caisse est déjà validée.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            session.Validate(context.UserName, request.Notes, now);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<CashSessionDetailResponse>.Validation(ex.Message);
        }

        session.MarkUpdated(context.UserName, now);

        try
        {
            await WriteAuditAsync(
                "finance.cash_session.validated",
                SessionEntityName,
                session.Id,
                context,
                new { session.HotelUnitCode, session.CashierUserName, session.TotalVariance, HasNotes = session.ValidationNotes is not null },
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            dbContext.ChangeTracker.Clear();
            return ApplicationResult<CashSessionDetailResponse>.Conflict(
                "Cette session vient d'être modifiée par une autre opération : rien n'a été écrit.");
        }

        return ApplicationResult<CashSessionDetailResponse>.Success(await BuildDetailAsync(session, cancellationToken));
    }

    // ---------------------------------------------------------------- etat de caisse

    private async Task<CashSessionDetailResponse> BuildDetailAsync(CashSession session, CancellationToken cancellationToken)
    {
        var registers = await LoadRegistersAsync([session.CashRegisterId], cancellationToken);
        var unitNames = await LoadUnitNamesAsync([session.HotelUnitCode], cancellationToken);

        var receipts = await dbContext.Set<CashReceipt>()
            .AsNoTracking()
            .Where(receipt => receipt.CashSessionId == session.Id)
            .ToArrayAsync(cancellationToken);

        IReadOnlyList<CashSessionLineResponse> lines;

        if (session.IsOpen)
        {
            // Theorique A L'INSTANT : encaissements confirmes, fond ajoute aux especes. La ligne
            // des especes est toujours presente, puisqu'elle est toujours comptee.
            var confirmed = receipts.Where(receipt => receipt.Status == ReceiptStatus.Confirmed).ToArray();

            lines = confirmed
                .Select(receipt => receipt.Method)
                .Append(PaymentMethod.Cash)
                .Distinct()
                .Order()
                .Select(method =>
                {
                    var collected = confirmed.Where(receipt => receipt.Method == method).Sum(receipt => receipt.Amount);
                    var expected = method == PaymentMethod.Cash ? collected + session.OpeningFloat : collected;
                    return new CashSessionLineResponse(method, collected, expected, null, null);
                })
                .ToArray();
        }
        else
        {
            var counts = await dbContext.Set<CashSessionCount>()
                .AsNoTracking()
                .Where(count => count.CashSessionId == session.Id)
                .ToArrayAsync(cancellationToken);

            lines = counts
                .OrderBy(count => count.Method)
                .Select(count => new CashSessionLineResponse(count.Method, count.Collected, count.Expected, count.Counted, count.Variance))
                .ToArray();
        }

        return new CashSessionDetailResponse(
            MapSession(session, registers.GetValueOrDefault(session.CashRegisterId)),
            unitNames.GetValueOrDefault(session.HotelUnitCode),
            lines,
            receipts
                .OrderBy(receipt => receipt.CreatedAt)
                .Select(receipt => new CashSessionReceiptResponse(
                    receipt.Id,
                    receipt.ReceiptDate,
                    receipt.Method,
                    receipt.Amount,
                    receipt.Status,
                    receipt.Reference,
                    receipt.Notes,
                    receipt.CreatedAt))
                .ToArray(),
            receipts.Count(receipt => receipt.Status == ReceiptStatus.Draft));
    }

    // ---------------------------------------------------------------- outils

    private IQueryable<CashRegister> ScopedRegisters()
    {
        var scope = currentScope.Scope;

        return scope.IsGlobal
            ? dbContext.Set<CashRegister>()
            : dbContext.Set<CashRegister>().Where(register => scope.AllowedUnitCodes.Contains(register.HotelUnitCode));
    }

    private IQueryable<CashSession> ScopedSessions()
    {
        var scope = currentScope.Scope;

        return scope.IsGlobal
            ? dbContext.Set<CashSession>()
            : dbContext.Set<CashSession>().Where(session => scope.AllowedUnitCodes.Contains(session.HotelUnitCode));
    }

    private static bool IsCashier(CashSession session, OperationContext context) =>
        string.Equals(session.CashierUserName, context.UserName, StringComparison.OrdinalIgnoreCase);

    private async Task<Dictionary<Guid, CashRegister>> LoadRegistersAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToArray();

        return await dbContext.Set<CashRegister>()
            .AsNoTracking()
            .Where(register => distinct.Contains(register.Id))
            .ToDictionaryAsync(register => register.Id, cancellationToken);
    }

    private async Task<Dictionary<string, string>> LoadUnitNamesAsync(IEnumerable<string> codes, CancellationToken cancellationToken)
    {
        var distinct = codes.Distinct().ToArray();

        return await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .Where(unit => distinct.Contains(unit.Code))
            .ToDictionaryAsync(unit => unit.Code, unit => unit.Name, cancellationToken);
    }

    private static CashRegisterResponse MapRegister(CashRegister register, string? unitName, Guid? openSessionId, string? openCashier) =>
        new(
            register.Id,
            register.HotelUnitCode,
            unitName,
            register.Code,
            register.Label,
            register.VarianceThreshold,
            register.IsActive,
            openSessionId,
            openCashier);

    private static CashSessionResponse MapSession(CashSession session, CashRegister? register) =>
        new(
            session.Id,
            session.CashRegisterId,
            register?.Code ?? string.Empty,
            register?.Label ?? string.Empty,
            session.HotelUnitCode,
            session.CashierUserName,
            session.BusinessDate,
            session.OpeningFloat,
            session.OpenedAt,
            session.Status,
            session.ClosedAt,
            session.ClosedBy,
            session.VarianceThreshold,
            session.TotalVariance,
            session.Justification,
            session.ValidatedAt,
            session.ValidatedBy,
            session.ValidationNotes);

    private async Task WriteAuditAsync(
        string action,
        string entityName,
        Guid entityId,
        OperationContext context,
        object details,
        CancellationToken cancellationToken)
    {
        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                entityName,
                entityId.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }
}

/// <summary>
/// La garde de caisse appelee par <see cref="TreasuryService"/> a chaque encaissement (P1-13).
///
/// LA REGLE. Une unite qui a au moins une caisse ACTIVE est sous controle de caisse. Dans une
/// telle unite, un encaissement en ESPECES exige une session ouverte par celui qui encaisse, sur
/// une caisse de cette unite ; sans elle il est refuse. Tout encaissement - quel que soit son
/// mode - fait par un caissier dont la session est ouverte dans l'unite y est RATTACHE : la carte,
/// le cheque et le virement recus au comptoir se retrouvent dans le comptage de cloture.
///
/// Un cheque ou un virement saisi hors session (la comptabilite qui enregistre un virement recu
/// d'un client societe) reste accepte : il n'entre dans aucun tiroir. Le tiroir du POS a sa
/// propre session (<c>PosCashSession</c>) et passe <see cref="CashSessionPolicy.PosDrawer"/>.
/// </summary>
internal sealed class CashSessionGuard(RaqmiDbContext dbContext)
{
    public async Task<(CashSession? Session, string? Error)> ResolveAsync(
        string hotelUnitCode,
        PaymentMethod method,
        string userName,
        CancellationToken cancellationToken)
    {
        var unit = hotelUnitCode.Trim().ToUpperInvariant();

        var session = await dbContext.Set<CashSession>()
            .SingleOrDefaultAsync(
                current => current.CashierUserName == userName && current.Status == CashSessionStatus.Open,
                cancellationToken);

        if (session is not null && session.HotelUnitCode == unit)
        {
            return (session, null);
        }

        if (method != PaymentMethod.Cash)
        {
            return (null, null);
        }

        var controlled = await dbContext.Set<CashRegister>()
            .AnyAsync(register => register.HotelUnitCode == unit && register.IsActive, cancellationToken);

        if (!controlled)
        {
            return (null, null);
        }

        return session is not null
            ? (null, $"Votre session de caisse est ouverte sur l'unité {session.HotelUnitCode} : un encaissement en espèces de l'unité {unit} exige une session sur une caisse de cette unité.")
            : (null, "Aucune session de caisse ouverte : ouvrez votre caisse (fond de caisse déclaré) avant d'encaisser des espèces.");
    }

    /// <summary>
    /// La session d'un encaissement deja rattache, chargee pour etre « touchee ». Rend une erreur
    /// si elle est close : un encaissement d'une session close est fige avec elle.
    /// </summary>
    public async Task<(CashSession? Session, string? Error)> LoadAttachedAsync(
        Guid? cashSessionId,
        CancellationToken cancellationToken)
    {
        if (cashSessionId is null)
        {
            return (null, null);
        }

        var session = await dbContext.Set<CashSession>()
            .SingleAsync(current => current.Id == cashSessionId.Value, cancellationToken);

        return session.IsOpen
            ? (session, null)
            : (null, "Cet encaissement appartient à une session de caisse close : il est figé avec elle.");
    }
}
