using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Audit;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Housekeeping;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Workspace;

/// <summary>
/// Mon espace : ce qui m'attend, regroupe par destinataire.
///
/// AUCUNE TABLE, AUCUNE MIGRATION. Ce service ne fait que LIRE six modules et rassembler par
/// personne ce qu'ils rangent par objet. C'est sa valeur et sa limite : il ne peut rien montrer que
/// les autres modules ne savent pas deja.
///
/// LE NOM EST LA CLE DE REGROUPEMENT. Tout le depot nomme son porteur par la chaine d'acteur
/// (<c>OperationContext.UserName</c>) - anomalies, reclamations, housekeeping, pieces reservees.
/// Inventer ici une resolution vers un identifiant de compte ferait diverger cet ecran de ceux
/// d'origine, et une tache affectee « a Karim » n'apparaitrait pas dans l'espace de Karim.
///
/// TOUT EST BORNE PAR LE PERIMETRE D'UNITE EN PLUS DU NOM. Une tache m'est affectee dans une unite
/// que je ne peux plus voir : elle ne s'affiche pas. Le nom seul ne suffit pas - une affectation
/// survit a un changement de perimetre.
/// </summary>
public sealed class WorkspaceService(
    RaqmiDbContext db,
    ICurrentUnitScope scope,
    ICurrentPermissions permissions,
    IApprovalService approvals) : IWorkspaceService
{
    /// <summary>Ce qu'on garde de l'historique : au-dela, ce n'est plus « mon activite », c'est un journal.</summary>
    private const int ActivityDepth = 30;

    /// <summary>Profondeur de la fenetre lue : ce que j'ai fait CES DERNIERS JOURS.</summary>
    private const int ActivityWindowDays = 30;

    public async Task<ApplicationResult<MyWorkspaceResponse>> GetAsync(
        OperationContext actor,
        CancellationToken ct)
    {
        var me = actor.UserName;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var tasks = new List<WorkspaceTask>();

        // ---------------------------------------------------------------- Anomalies
        if (permissions.Has(PermissionCatalog.AnomalyRead))
        {
            var anomalies = await db.Set<AnomalyReport>().AsNoTracking()
                .Where(anomaly => anomaly.Assignee == me
                    && anomaly.Status != AnomalyStatus.Cloturee
                    && anomaly.Status != AnomalyStatus.SansSuite
                    && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(anomaly.HotelUnitCode)))
                .OrderBy(anomaly => anomaly.DueOn ?? DateOnly.MaxValue)
                .Take(100)
                .ToListAsync(ct);

            tasks.AddRange(anomalies.Select(anomaly => new WorkspaceTask(
                WorkspaceTaskKind.Anomaly,
                anomaly.Id,
                anomaly.Reference,
                anomaly.Title,
                anomaly.Status == AnomalyStatus.Corrigee
                    ? "Corrigée — en attente de constat"
                    : anomaly.Location ?? "À traiter",
                anomaly.DueOn,
                anomaly.IsLate(today),
                anomaly.HotelUnitCode,
                TabIndex: 40)));
        }

        // ------------------------------------------------------------- Reclamations
        if (permissions.Has(PermissionCatalog.ComplaintRead))
        {
            var complaints = await db.Set<CustomerComplaint>().AsNoTracking()
                .Where(complaint => complaint.Assignee == me
                    && complaint.Status != ComplaintStatus.Cloturee
                    && complaint.Status != ComplaintStatus.SansSuite
                    && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(complaint.HotelUnitCode)))
                .OrderBy(complaint => complaint.ReceivedAt)
                .Take(100)
                .ToListAsync(ct);

            tasks.AddRange(complaints.Select(complaint => new WorkspaceTask(
                WorkspaceTaskKind.Complaint,
                complaint.Id,
                complaint.Reference,
                complaint.Title,
                // UN CLIENT SANS REPONSE EST « EN RETARD » MEME SANS ECHEANCE. Ce module n'a pas de
                // date d'echeance ; l'attente d'une premiere reponse EST l'urgence, et la masquer
                // ici contredirait l'ecran des reclamations qui la met en avant.
                complaint.IsAwaitingFirstResponse
                    ? "Ce client attend encore une première réponse"
                    : "Traitement en cours",
                DueOn: null,
                complaint.IsAwaitingFirstResponse,
                complaint.HotelUnitCode,
                TabIndex: 46)));
        }

        // ------------------------------------------------------------ Housekeeping
        if (permissions.Has(PermissionCatalog.HousekeepingRead))
        {
            var rooms = await db.Set<HousekeepingTask>().AsNoTracking()
                .Where(task => task.AssignedTo == me
                    && (task.Status == HousekeepingTaskStatus.Pending
                        || task.Status == HousekeepingTaskStatus.InProgress)
                    && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(task.HotelUnitCode)))
                .OrderBy(task => task.ServiceDate)
                .Take(100)
                .ToListAsync(ct);

            tasks.AddRange(rooms.Select(task => new WorkspaceTask(
                WorkspaceTaskKind.Housekeeping,
                task.Id,
                task.RoomNumber,
                "Chambre " + task.RoomNumber,
                task.Status == HousekeepingTaskStatus.InProgress ? "Commencée" : "À faire",
                task.ServiceDate,
                task.ServiceDate < today,
                task.HotelUnitCode,
                TabIndex: 21)));
        }

        // ------------------------------------------------- Pieces documentaires reservees
        if (permissions.Has(PermissionCatalog.DocumentRead))
        {
            var held = await db.Set<StoredDocument>().AsNoTracking()
                .Where(document => document.CheckedOutBy == me
                    && document.Status == DocumentStatus.Active
                    && (scope.Scope.IsGlobal
                        || document.HotelUnitCode == null
                        || scope.Scope.AllowedUnitCodes.Contains(document.HotelUnitCode)))
                .OrderBy(document => document.CheckedOutAt)
                .Take(50)
                .ToListAsync(ct);

            // UNE PIECE RESERVEE EST UNE TACHE, pas une possession. Tant que je la detiens,
            // personne d'autre ne peut y verser de version - l'oublier bloque un collegue sans que
            // personne sache pourquoi.
            tasks.AddRange(held.Select(document => new WorkspaceTask(
                WorkspaceTaskKind.DocumentCheckedOut,
                document.Id,
                document.Reference,
                document.Title,
                $"Réservée par vous depuis le {document.CheckedOutAt?.ToLocalTime():dd/MM/yyyy} — personne d'autre ne peut y verser",
                DueOn: null,
                IsLate: false,
                document.HotelUnitCode,
                TabIndex: 47)));
        }

        // ------------------------------------------------------------------ Roles
        //
        // Lus AVANT les demandes : « ce qui attend MA decision » se determine par les ROLES de
        // l'appelant - c'est l'etape courante d'un circuit qui exige un role, pas une personne.
        var roleNames = actor.UserId is { } linkedUserId
            ? await db.Set<UserRole>().AsNoTracking()
                .Where(link => link.UserId == linkedUserId)
                .Join(db.Set<Role>().AsNoTracking(), link => link.RoleId, role => role.Id,
                    (_, role) => new { role.Name, role.DisplayName })
                .ToListAsync(ct)
            : [];

        // ---------------------------------------------------------------- Demandes
        var requests = new List<WorkspaceRequest>();

        if (permissions.Has(PermissionCatalog.ApprovalsRead))
        {
            var mine = await approvals.ListInstancesAsync(null, null, null, null, null, ct);
            var pending = await approvals.ListPendingAsync(
                roleNames.Select(role => role.Name).ToList(), ct);
            var pendingIds = pending.Select(instance => instance.Id).ToHashSet();

            requests.AddRange(mine
                .Where(instance => string.Equals(instance.CreatedBy, me, StringComparison.OrdinalIgnoreCase)
                    || pendingIds.Contains(instance.Id))
                .OrderByDescending(instance => instance.CreatedAt)
                .Take(50)
                .Select(instance => new WorkspaceRequest(
                    instance.Id,
                    instance.CircuitLabel,
                    instance.SubjectReference,
                    instance.Status.ToString(),
                    instance.CurrentStepLabel,
                    instance.CreatedAt,
                    instance.CreatedBy,
                    string.Equals(instance.CreatedBy, me, StringComparison.OrdinalIgnoreCase),
                    pendingIds.Contains(instance.Id))));
        }

        // --------------------------------------------------------------- Mes pieces
        var documents = new List<WorkspaceDocument>();

        if (permissions.Has(PermissionCatalog.DocumentRead))
        {
            var deposited = await db.Set<StoredDocument>().AsNoTracking()
                .Where(document => document.CreatedByActor == me
                    && (scope.Scope.IsGlobal
                        || document.HotelUnitCode == null
                        || scope.Scope.AllowedUnitCodes.Contains(document.HotelUnitCode)))
                .OrderByDescending(document => document.DepositedAt)
                .Take(25)
                .Select(document => new
                {
                    document.Id,
                    document.Reference,
                    document.Title,
                    document.DepositedAt,
                    document.CheckedOutBy,
                    document.CurrentVersionNumber
                })
                .ToListAsync(ct);

            var ids = deposited.Select(document => document.Id).ToList();

            // Le nom de fichier vit sur la VERSION : une requete de plus, jamais une par ligne.
            var fileNames = await db.Set<DocumentVersion>().AsNoTracking()
                .Where(version => ids.Contains(version.DocumentId))
                .Select(version => new { version.DocumentId, version.VersionNumber, version.FileName })
                .ToListAsync(ct);

            documents.AddRange(deposited.Select(document => new WorkspaceDocument(
                document.Id,
                document.Reference,
                document.Title,
                fileNames
                    .Where(version => version.DocumentId == document.Id
                        && version.VersionNumber == document.CurrentVersionNumber)
                    .Select(version => version.FileName)
                    .FirstOrDefault(),
                document.DepositedAt,
                string.Equals(document.CheckedOutBy, me, StringComparison.OrdinalIgnoreCase))));
        }

        // -------------------------------------------------------------- Mon activite
        //
        // PAS DE CLE D'AUDIT EXIGEE ICI, et c'est delibere : lire SES PROPRES actions n'est pas
        // lire le journal d'audit. Exiger audit.read - que presque personne n'a - viderait la
        // section pour tout le monde, alors que chacun a le droit de savoir ce qu'il a fait.
        // Le filtre porte sur l'identifiant de compte, jamais sur le nom : deux comptes peuvent
        // porter le meme nom d'affichage, un identifiant non.
        //
        // FENETRE DE TRENTE JOURS, TRIEE PAR LA BASE. Elle a un sens propre : « mon activite » est
        // recente par definition, et remonter a six mois n'est plus une activite mais un journal -
        // lequel a son propre ecran, avec sa propre cle.
        //
        // Ce tri n'a ete possible qu'apres avoir donne a audit_logs.occurred_at le convertisseur
        // UtcInstant que TOUT le reste du depot portait deja : c'etait le seul DateTimeOffset a en
        // etre prive, et SQLite refuse de trier - ou meme de comparer - sur ce type. La migration
        // correspondante est vide : cote PostgreSQL, rien ne change.
        var since = DateTimeOffset.UtcNow.AddDays(-ActivityWindowDays);

        var activity = actor.UserId is { } userId
            ? await db.Set<AuditLog>().AsNoTracking()
                .Where(entry => entry.UserId == userId && entry.OccurredAt >= since)
                .OrderByDescending(entry => entry.OccurredAt)
                .Take(ActivityDepth)
                .Select(entry => new WorkspaceActivity(
                    entry.Action, entry.EntityName, entry.EntityId, entry.OccurredAt))
                .ToListAsync(ct)
            : [];

        // ----------------------------------------------------------------- Profil
        var user = actor.UserId is { } id
            ? await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(current => current.Id == id, ct)
            : null;

        var roles = roleNames
            .Select(role => role.DisplayName)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToList();

        var profile = new WorkspaceProfile(
            user?.UserName ?? me,
            user?.DisplayName ?? me,
            user?.Email ?? string.Empty,
            user?.MustChangePassword ?? false,
            roles,
            scope.Scope.IsGlobal
                ? "Tout le groupe"
                : scope.Scope.AllowedUnitCodes.Count == 0
                    ? "Aucune unité"
                    : string.Join(", ", scope.Scope.AllowedUnitCodes.Order(StringComparer.Ordinal)));

        // LE RETARD D'ABORD, puis l'echeance la plus proche : c'est l'ordre dans lequel on attaque
        // une journee, pas l'ordre des modules.
        var ordered = tasks
            .OrderByDescending(task => task.IsLate)
            .ThenBy(task => task.DueOn ?? DateOnly.MaxValue)
            .ThenBy(task => task.Reference, StringComparer.CurrentCulture)
            .ToList();

        return ApplicationResult<MyWorkspaceResponse>.Success(new MyWorkspaceResponse(
            profile,
            ordered,
            requests,
            documents,
            activity,
            ordered.Count(task => task.IsLate),
            requests.Count(request => request.AwaitsMyDecision)));
    }
}
