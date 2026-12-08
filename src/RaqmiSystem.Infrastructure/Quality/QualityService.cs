using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Quality;

/// <summary>
/// Qualite et reclamations clients.
///
/// Toutes les requetes sont filtrees sur le perimetre du jeton, les acces par identifiant comme les
/// listes : ces routes designent leurs objets par Guid, le filtre d'API ne peut donc rien en dire.
/// </summary>
public sealed class QualityService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAnomalyService anomalies,
    INotificationDispatcher notifications,
    IAuditLogWriter audit) : IQualityService
{
    private const string Entity = "complaint";

    private IQueryable<CustomerComplaint> Complaints() => currentScope.Scope.IsGlobal
        ? db.Set<CustomerComplaint>()
        : db.Set<CustomerComplaint>()
            .Where(complaint => currentScope.Scope.AllowedUnitCodes.Contains(complaint.HotelUnitCode));

    public async Task<ApplicationResult<IReadOnlyList<ComplaintResponse>>> GetAsync(
        bool includeClosed,
        ComplaintCategory? category,
        CancellationToken ct)
    {
        var query = Complaints().AsNoTracking();

        if (!includeClosed)
        {
            query = query.Where(complaint =>
                complaint.Status != ComplaintStatus.Cloturee && complaint.Status != ComplaintStatus.SansSuite);
        }

        if (category is not null)
        {
            query = query.Where(complaint => complaint.Category == category);
        }

        var complaints = await query
            // CE QUI ATTEND UNE PREMIERE REPONSE PASSE DEVANT, puis le plus ancien. C'est l'ordre
            // dans lequel on rappelle des clients : celui qu'on n'a pas encore rappele d'abord, et
            // parmi eux celui qui attend depuis le plus longtemps.
            .OrderBy(complaint => complaint.FirstRespondedAt != null)
            .ThenBy(complaint => complaint.ReceivedAt)
            .Take(500)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;

        return ApplicationResult<IReadOnlyList<ComplaintResponse>>.Success(
            complaints.Select(complaint => Map(complaint, now)).ToList());
    }

    public async Task<ApplicationResult<ComplaintStatisticsResponse>> GetStatisticsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        if (to < from)
        {
            return ApplicationResult<ComplaintStatisticsResponse>.Validation(
                "La fin de periode precede son debut.");
        }

        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        // La periode porte sur la DATE DE RECEPTION : une reclamation appartient au mois ou le
        // client s'est plaint, pas a celui ou on a fini par la traiter. Compter sur la resolution
        // ferait disparaitre des periodes entieres les reclamations restees ouvertes - exactement
        // celles qu'il faut voir.
        var complaints = await Complaints().AsNoTracking()
            .Where(complaint => complaint.ReceivedAt >= start && complaint.ReceivedAt < end)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;

        var responded = complaints.Where(complaint => complaint.FirstRespondedAt is not null).ToList();
        var finished = complaints.Where(complaint => complaint.ResolvedAt is not null).ToList();

        var statistics = new ComplaintStatisticsResponse(
            from,
            to,
            complaints.Count,
            complaints.Count(complaint => complaint.IsOpen),
            complaints.Count(complaint => complaint.IsAwaitingFirstResponse),
            complaints.Count(complaint => complaint.Status == ComplaintStatus.Resolue),
            complaints.Count(complaint => complaint.Status == ComplaintStatus.Cloturee),
            complaints.Count(complaint => complaint.Status == ComplaintStatus.SansSuite),
            // Moyennes sur ce qui a REELLEMENT ete fait, et nulles quand rien ne l'a ete : un zero
            // se lirait « repondu instantanement », ce qui est le contraire de la verite.
            responded.Count == 0
                ? null
                : Math.Round(responded.Average(complaint => complaint.HoursToFirstResponse(now)), 1),
            finished.Count == 0
                ? null
                : Math.Round(finished.Average(complaint => complaint.HoursToResolution(now)), 1),
            complaints.Sum(complaint => complaint.GestureAmount ?? 0m),
            complaints
                .GroupBy(complaint => complaint.Category)
                .Select(group => new ComplaintCategoryLine(
                    group.Key, group.Count(), group.Sum(complaint => complaint.GestureAmount ?? 0m)))
                .OrderByDescending(line => line.Count)
                .ToList(),
            // Les reclamations sans cause connue - non encore traitees - ne comptent dans aucune
            // ligne de cause. Les ranger sous « Autre » melangerait « on ne sait pas encore » et
            // « on sait, c'est autre chose ».
            complaints
                .Where(complaint => complaint.RootCause is not null)
                .GroupBy(complaint => complaint.RootCause!.Value)
                .Select(group => new ComplaintCauseLine(
                    group.Key, group.Count(), group.Sum(complaint => complaint.GestureAmount ?? 0m)))
                .OrderByDescending(line => line.Count)
                .ToList());

        return ApplicationResult<ComplaintStatisticsResponse>.Success(statistics);
    }

    public async Task<ApplicationResult<ComplaintResponse>> CreateAsync(
        CreateComplaintRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<ComplaintResponse>.NotFound("Unite inaccessible.");
        }

        var customerCode = request.CustomerCode;
        Guid? reservationId = null;
        string? reservationNumber = null;

        if (!string.IsNullOrWhiteSpace(request.ReservationNumber))
        {
            var number = request.ReservationNumber.Trim();

            // LE SEJOUR EST CHERCHE DANS L'UNITE DE LA RECLAMATION. Les numeros se repetent d'une
            // unite a l'autre ; chercher sans l'unite rattacherait la plainte au dossier d'un
            // autre hotel portant le meme numero.
            var reservation = await Reservations().AsNoTracking()
                .SingleOrDefaultAsync(
                    current => current.HotelUnitCode == unit && current.Number == number, ct);

            if (reservation is null)
            {
                return ApplicationResult<ComplaintResponse>.NotFound(
                    $"Aucun sejour {number} dans l'unite {unit}.");
            }

            // L'IDENTIFIANT ET LE CLIENT SONT RELUS DANS LE DOSSIER, jamais recopies de la
            // requete : une reclamation qui affiche un numero inexistant enverrait la reception
            // chercher un dossier qui n'est pas la.
            reservationId = reservation.Id;
            reservationNumber = reservation.Number;
            customerCode ??= reservation.CustomerCode;
        }

        // LE NUMERO SE LIT PUIS S'ECRIT : deux saisies simultanees calculeraient le meme. La
        // transaction Serializable serialise la lecture, l'index unique ferme la course.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var reference = await NextReferenceAsync(ct);
            var now = DateTimeOffset.UtcNow;

            CustomerComplaint complaint;

            try
            {
                complaint = new CustomerComplaint(
                    unit,
                    reference,
                    request.Title,
                    request.Description,
                    request.Source,
                    request.Category,
                    customerCode,
                    reservationId,
                    reservationNumber,
                    now,
                    actor.UserName);
            }
            catch (ArgumentException exception)
            {
                return ApplicationResult<ComplaintResponse>.Validation(exception.Message);
            }

            complaint.MarkCreated(actor.UserName, now);
            db.Add(complaint);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "complaint.received", Entity,
                    complaint.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<ComplaintResponse>.Success(Map(complaint, now));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ComplaintResponse>.Conflict(
                "Un autre poste vient d'enregistrer une reclamation au meme instant : rien n'a ete enregistre. Reessayez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ComplaintResponse>.Conflict(
                "Un autre poste a ecrit au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    /// <summary>
    /// Affecte la reclamation, et PREVIENT la personne.
    ///
    /// La fiche de ce module disait, noir sur blanc, « l'affectation se dit de vive voix » : il
    /// n'existait aucun canal. C'est cette phrase que le module 25.2 efface - et la notification
    /// part dans la meme transaction que l'affectation, ou pas du tout.
    /// </summary>
    public Task<ApplicationResult<ComplaintResponse>> AssignAsync(
        Guid complaintId,
        AssignComplaintRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            complaintId,
            (complaint, now) => complaint.Assign(request.Assignee, now),
            actor,
            "complaint.assigned",
            ct,
            async (complaint, _) => await notifications.NotifyAsync(
                new NotifyRequest(
                    request.Assignee,
                    $"Réclamation {complaint.Reference} vous est affectée",
                    complaint.IsAwaitingFirstResponse
                        ? $"{complaint.Title} — ce client attend encore une première réponse."
                        : complaint.Title,
                    // SANS PREMIERE REPONSE, C'EST URGENT : un client qui attend qu'on le rappelle
                    // est le seul etat que ce module met en avant.
                    complaint.IsAwaitingFirstResponse ? AlertSeverity.Urgent : AlertSeverity.Attention,
                    AlertSourceKind.Event,
                    complaint.Id,
                    complaint.Reference,
                    complaint.HotelUnitCode),
                actor,
                ct));

    public Task<ApplicationResult<ComplaintResponse>> RespondAsync(
        Guid complaintId,
        RespondComplaintRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            complaintId,
            (complaint, now) => complaint.RecordFirstResponse(request.Note, now, actor.UserName),
            actor,
            "complaint.responded",
            ct);

    public Task<ApplicationResult<ComplaintResponse>> ResolveAsync(
        Guid complaintId,
        ResolveComplaintRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            complaintId,
            (complaint, now) => complaint.Resolve(
                request.Resolution,
                request.RootCause,
                request.RootCauseNote,
                request.GestureAmount,
                request.GestureNote,
                now,
                actor.UserName),
            actor,
            "complaint.resolved",
            ct);

    public Task<ApplicationResult<ComplaintResponse>> CloseAsync(
        Guid complaintId,
        CloseComplaintRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            complaintId,
            (complaint, now) => complaint.Close(request.Note, now, actor.UserName),
            actor,
            "complaint.closed",
            ct);

    public Task<ApplicationResult<ComplaintResponse>> DismissAsync(
        Guid complaintId,
        DismissComplaintRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            complaintId,
            (complaint, now) => complaint.Dismiss(request.Reason, now, actor.UserName),
            actor,
            "complaint.dismissed",
            ct);

    /// <summary>
    /// Ouvre une anomalie depuis la reclamation et l'y rattache.
    ///
    /// L'ANOMALIE EST CREEE PAR LE SERVICE 22.6, jamais en ecrivant <c>AnomalyReport</c> ici : ce
    /// chemin porte la numerotation serialisee et le journal d'audit du registre. Le dupliquer
    /// donnerait deux facons d'inscrire une anomalie, dont une sans numero fiable.
    ///
    /// La description reprend la reclamation TELLE QUELLE : c'est le texte du client, et le
    /// resumer en le recopiant ferait perdre au technicien ce que le client a reellement dit.
    /// </summary>
    public async Task<ApplicationResult<ComplaintResponse>> OpenAnomalyAsync(
        Guid complaintId,
        OpenComplaintAnomalyRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var complaint = await Complaints().SingleOrDefaultAsync(current => current.Id == complaintId, ct);

        if (complaint is null)
        {
            return ApplicationResult<ComplaintResponse>.NotFound("Reclamation inaccessible.");
        }

        if (complaint.AnomalyReference is not null)
        {
            return ApplicationResult<ComplaintResponse>.Conflict(
                $"Une anomalie ({complaint.AnomalyReference}) a deja ete ouverte depuis cette reclamation.");
        }

        var created = await anomalies.CreateAsync(
            new CreateAnomalyRequest(
                complaint.HotelUnitCode,
                complaint.Title,
                complaint.Description,
                AnomalySource.Client,
                request.Severity,
                request.Location,
                request.DueOn,
                // L'anomalie porte le numero de la reclamation d'ou elle vient : c'est ce qui
                // permet, en lisant le registre des anomalies seul, de savoir qu'un client
                // attend derriere.
                complaint.Reference),
            actor,
            ct);

        if (!created.Succeeded || created.Value is null)
        {
            // LA NATURE DE L'ECHEC EST CONSERVEE. Le registre des anomalies rend un conflit quand
            // deux postes numerotent au meme instant ; le retourner en erreur de saisie ferait
            // repondre « corrigez votre demande » a quelqu'un dont la demande etait bonne.
            var message = created.Error ?? "L'anomalie n'a pas pu etre ouverte.";

            return created.ErrorType switch
            {
                ApplicationErrorType.NotFound => ApplicationResult<ComplaintResponse>.NotFound(message),
                ApplicationErrorType.Conflict => ApplicationResult<ComplaintResponse>.Conflict(message),
                _ => ApplicationResult<ComplaintResponse>.Validation(message)
            };
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            complaint.LinkAnomaly(created.Value.Reference);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ComplaintResponse>.Validation(exception.Message);
        }

        complaint.MarkUpdated(actor.UserName, now);

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "complaint.anomaly_opened", Entity,
                complaint.Id.ToString(), actor.IpAddress, created.Value.Reference),
            ct);
        await db.SaveChangesAsync(ct);

        return ApplicationResult<ComplaintResponse>.Success(Map(complaint, now));
    }

    private IQueryable<Reservation> Reservations() => currentScope.Scope.IsGlobal
        ? db.Set<Reservation>()
        : db.Set<Reservation>()
            .Where(reservation => currentScope.Scope.AllowedUnitCodes.Contains(reservation.HotelUnitCode));

    /// <summary>
    /// Prochain numero de l'annee civile. Compte sur la table ENTIERE et non sur le perimetre du
    /// jeton : le numero est unique pour tout le groupe, et le calculer sur une vue restreinte
    /// donnerait le meme a deux unites differentes.
    ///
    /// Le comptage vaut sequence parce qu'une reclamation ne se supprime jamais - « sans suite »
    /// existe precisement pour ne pas avoir a en effacer une.
    /// </summary>
    private async Task<string> NextReferenceAsync(CancellationToken ct)
    {
        var prefix = $"REC-{DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)}-";
        var count = await db.Set<CustomerComplaint>()
            .CountAsync(complaint => complaint.Reference.StartsWith(prefix), ct);

        return prefix + (count + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    /// <param name="after">
    /// Ce qui doit partir AVEC le changement, dans la meme transaction : aujourd'hui la
    /// notification du nouveau porteur. Le faire apres la validation laisserait une fenetre ou
    /// l'affectation a eu lieu sans que personne l'apprenne.
    /// </param>
    private async Task<ApplicationResult<ComplaintResponse>> MutateAsync(
        Guid complaintId,
        Action<CustomerComplaint, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct,
        Func<CustomerComplaint, DateTimeOffset, Task>? after = null)
    {
        var complaint = await Complaints().SingleOrDefaultAsync(current => current.Id == complaintId, ct);

        if (complaint is null)
        {
            return ApplicationResult<ComplaintResponse>.NotFound("Reclamation inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            change(complaint, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<ComplaintResponse>.Validation(exception.Message);
        }

        complaint.MarkUpdated(actor.UserName, now);

        if (after is not null)
        {
            await after(complaint, now);
        }

        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, complaint.Id.ToString(),
                actor.IpAddress, null),
            ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return ApplicationResult<ComplaintResponse>.Success(Map(complaint, now));
    }

    private static ComplaintResponse Map(CustomerComplaint complaint, DateTimeOffset now) => new(
        complaint.Id,
        complaint.Reference,
        complaint.HotelUnitCode,
        complaint.Title,
        complaint.Description,
        complaint.Source,
        complaint.Category,
        complaint.Status,
        complaint.CustomerCode,
        complaint.ReservationId,
        complaint.ReservationNumber,
        complaint.ReceivedAt,
        complaint.ReceivedBy,
        complaint.Assignee,
        complaint.AssignedAt,
        complaint.FirstRespondedAt,
        complaint.FirstResponseBy,
        complaint.FirstResponseNote,
        complaint.ResolvedAt,
        complaint.ResolvedBy,
        complaint.Resolution,
        complaint.RootCause,
        complaint.RootCauseNote,
        complaint.GestureAmount,
        complaint.GestureNote,
        complaint.ClosedAt,
        complaint.ClosedBy,
        complaint.ClosureNote,
        complaint.AnomalyReference,
        complaint.IsAwaitingFirstResponse,
        complaint.HoursToFirstResponse(now),
        complaint.HoursToResolution(now));
}
