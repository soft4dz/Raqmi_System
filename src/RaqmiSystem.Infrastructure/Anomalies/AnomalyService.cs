using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Anomalies;

/// <summary>
/// Journal des anomalies.
///
/// Toutes les requetes sont filtrees sur le perimetre du jeton, listes comme acces par
/// identifiant : ces routes designent leurs objets par Guid, le filtre d'API ne peut donc rien en
/// dire.
/// </summary>
public sealed class AnomalyService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    INotificationDispatcher notifications,
    IAuditLogWriter audit) : IAnomalyService
{
    private const string Entity = "anomaly";

    private IQueryable<AnomalyReport> Anomalies() => currentScope.Scope.IsGlobal
        ? db.Set<AnomalyReport>()
        : db.Set<AnomalyReport>().Where(anomaly => currentScope.Scope.AllowedUnitCodes.Contains(anomaly.HotelUnitCode));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ApplicationResult<IReadOnlyList<AnomalyReportResponse>>> GetAsync(
        bool includeClosed,
        CancellationToken ct)
    {
        var query = Anomalies().AsNoTracking();

        if (!includeClosed)
        {
            query = query.Where(anomaly =>
                anomaly.Status != AnomalyStatus.Cloturee && anomaly.Status != AnomalyStatus.SansSuite);
        }

        var anomalies = await query
            // Les plus graves d'abord, puis les plus anciennes : c'est l'ordre dans lequel on
            // traite une file, pas l'ordre de saisie.
            .OrderByDescending(anomaly => anomaly.Severity)
            .ThenBy(anomaly => anomaly.DeclaredAt)
            .Take(500)
            .ToListAsync(ct);

        var today = Today;

        return ApplicationResult<IReadOnlyList<AnomalyReportResponse>>.Success(
            anomalies.Select(anomaly => Map(anomaly, today)).ToList());
    }

    public async Task<ApplicationResult<AnomalyReportResponse>> CreateAsync(
        CreateAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<AnomalyReportResponse>.NotFound("Unite inaccessible.");
        }

        // LE NUMERO SE LIT PUIS S'ECRIT : deux declarations simultanees calculeraient le meme.
        // La transaction Serializable serialise la lecture, l'index unique ferme la course.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var reference = await NextReferenceAsync(ct);
            var now = DateTimeOffset.UtcNow;

            AnomalyReport anomaly;

            try
            {
                anomaly = new AnomalyReport(
                    unit,
                    reference,
                    request.Title,
                    request.Description,
                    request.Source,
                    request.Severity,
                    request.Location,
                    request.DueOn,
                    request.SourceReference,
                    now,
                    actor.UserName);
            }
            catch (ArgumentException exception)
            {
                return ApplicationResult<AnomalyReportResponse>.Validation(exception.Message);
            }

            anomaly.MarkCreated(actor.UserName, now);
            db.Add(anomaly);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "anomaly.declared", Entity,
                    anomaly.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<AnomalyReportResponse>.Success(Map(anomaly, Today));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AnomalyReportResponse>.Conflict(
                "Un autre poste vient de declarer une anomalie au meme instant : rien n'a ete enregistre. Reessayez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AnomalyReportResponse>.Conflict(
                "Un autre poste a ecrit au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    /// <summary>
    /// Affecte l'anomalie, et PREVIENT la personne.
    ///
    /// Jusqu'au module 25.2, ce module portait « l'affectation se dit de vive voix » comme limite
    /// ecrite : personne n'etait averti. La notification part AVEC l'affectation - meme
    /// transaction - ou ne part pas du tout, ce qui est la bonne reponse : une notification qui
    /// annonce une affectation qui n'a pas eu lieu serait pire que pas de notification.
    /// </summary>
    public async Task<ApplicationResult<AnomalyReportResponse>> AssignAsync(
        Guid anomalyId,
        AssignAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var result = await MutateAsync(
            anomalyId,
            (anomaly, now) => anomaly.Assign(request.Assignee, now),
            actor,
            "anomaly.assigned",
            ct,
            async (anomaly, _) => await notifications.NotifyAsync(
                new NotifyRequest(
                    request.Assignee,
                    $"Anomalie {anomaly.Reference} vous est affectée",
                    anomaly.DueOn is { } due
                        ? $"{anomaly.Title} — à traiter pour le {due:dd/MM/yyyy}."
                        : anomaly.Title,
                    anomaly.Severity == AnomalySeverity.Critique
                        ? AlertSeverity.Urgent
                        : AlertSeverity.Attention,
                    AlertSourceKind.Event,
                    anomaly.Id,
                    anomaly.Reference,
                    anomaly.HotelUnitCode),
                actor,
                ct));

        return result;
    }

    public Task<ApplicationResult<AnomalyReportResponse>> CorrectAsync(
        Guid anomalyId,
        CorrectAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            anomalyId,
            (anomaly, now) => anomaly.Correct(request.Note, now, actor.UserName),
            actor,
            "anomaly.corrected",
            ct);

    public Task<ApplicationResult<AnomalyReportResponse>> CloseAsync(
        Guid anomalyId,
        CloseAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            anomalyId,
            (anomaly, now) => anomaly.Close(request.Note, now, actor.UserName),
            actor,
            "anomaly.closed",
            ct);

    public Task<ApplicationResult<AnomalyReportResponse>> DismissAsync(
        Guid anomalyId,
        DismissAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            anomalyId,
            (anomaly, now) => anomaly.Dismiss(request.Reason, now, actor.UserName),
            actor,
            "anomaly.dismissed",
            ct);

    /// <summary>
    /// Prochain numero de l'annee civile. Compte sur la table ENTIERE et non sur le perimetre du
    /// jeton : le numero est unique pour tout le groupe, et le calculer sur une vue restreinte
    /// donnerait le meme a deux unites differentes.
    ///
    /// Le comptage vaut sequence parce qu'une anomalie ne se supprime jamais - c'est un invariant
    /// du domaine, pas une hypothese.
    /// </summary>
    private async Task<string> NextReferenceAsync(CancellationToken ct)
    {
        var prefix = $"ANO-{DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)}-";
        var count = await db.Set<AnomalyReport>().CountAsync(anomaly => anomaly.Reference.StartsWith(prefix), ct);

        return prefix + (count + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    /// <param name="after">
    /// Ce qui doit partir AVEC le changement, dans la meme transaction : aujourd'hui la
    /// notification du nouveau porteur. Le faire apres la validation laisserait une fenetre ou
    /// l'affectation a eu lieu sans que personne l'apprenne - et rien, dans ce produit, ne
    /// rattraperait cette fenetre.
    /// </param>
    private async Task<ApplicationResult<AnomalyReportResponse>> MutateAsync(
        Guid anomalyId,
        Action<AnomalyReport, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct,
        Func<AnomalyReport, DateTimeOffset, Task>? after = null)
    {
        var anomaly = await Anomalies().SingleOrDefaultAsync(current => current.Id == anomalyId, ct);

        if (anomaly is null)
        {
            return ApplicationResult<AnomalyReportResponse>.NotFound("Anomalie inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            change(anomaly, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AnomalyReportResponse>.Validation(exception.Message);
        }

        anomaly.MarkUpdated(actor.UserName, now);

        if (after is not null)
        {
            await after(anomaly, now);
        }

        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, anomaly.Id.ToString(), actor.IpAddress, null),
            ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return ApplicationResult<AnomalyReportResponse>.Success(Map(anomaly, Today));
    }

    private static AnomalyReportResponse Map(AnomalyReport anomaly, DateOnly today) => new(
        anomaly.Id,
        anomaly.Reference,
        anomaly.HotelUnitCode,
        anomaly.Title,
        anomaly.Description,
        anomaly.Source,
        anomaly.Severity,
        anomaly.Status,
        anomaly.Location,
        anomaly.SourceReference,
        anomaly.DueOn,
        anomaly.DeclaredAt,
        anomaly.DeclaredBy,
        anomaly.Assignee,
        anomaly.AssignedAt,
        anomaly.CorrectionNote,
        anomaly.CorrectedBy,
        anomaly.CorrectedAt,
        anomaly.ClosureNote,
        anomaly.ClosedBy,
        anomaly.ClosedAt,
        anomaly.IsLate(today));
}
