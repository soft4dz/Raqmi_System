using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Alerts;

/// <summary>
/// Alertes et notifications (module 25.2).
///
/// LA BOITE SE CALCULE QUAND ON L'OUVRE. Rien ne tourne en tache de fond - il n'y a pas un
/// <c>IHostedService</c> dans tout le produit - et c'est ce qui donne aux alertes leur propriete la
/// plus utile : elles sont TOUJOURS justes. Une anomalie cloturee ce matin n'alerte plus cet
/// apres-midi, sans qu'aucun menage n'ait eu lieu.
///
/// CHAQUE SOURCE EST FILTREE PAR LA PERMISSION DE SON MODULE. Sept sources agregees derriere UNE
/// route : sans ce filtre, la boite contournerait sept politiques d'autorisation d'un coup et
/// deviendrait une fenetre sur tout le produit pour qui detient la seule cle « alertes ».
///
/// UNE SOURCE QUI ECHOUE N'EMPORTE PAS LA BOITE. Un module en panne doit priver de SON alerte, pas
/// des six autres : l'exception est consignee et la source rendue vide.
/// </summary>
public sealed class AlertService(
    RaqmiDbContext db,
    IEnumerable<IAlertSource> sources,
    IAgendaReminderSource reminders,
    ICurrentPermissions permissions,
    ILogger<AlertService> logger) : IAlertService
{
    public async Task<ApplicationResult<AlertInboxResponse>> GetInboxAsync(
        bool includeDismissed,
        bool includeRead,
        OperationContext actor,
        CancellationToken ct) =>
        ApplicationResult<AlertInboxResponse>.Success(
            await BuildAsync(includeDismissed, includeRead, actor, ct));

    public async Task<ApplicationResult<AlertInboxResponse>> DismissAsync(
        DismissAlertRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var key = request.AlertKey?.Trim();

        if (string.IsNullOrEmpty(key))
        {
            return ApplicationResult<AlertInboxResponse>.Validation("Aucune alerte désignée.");
        }

        if (request.SnoozedUntil is { } until && until <= Today)
        {
            return ApplicationResult<AlertInboxResponse>.Validation(
                "Un report doit porter sur une date à venir : sinon l'alerte revient aussitôt.");
        }

        var now = DateTimeOffset.UtcNow;

        var existing = await db.Set<AlertDismissal>()
            .SingleOrDefaultAsync(
                dismissal => dismissal.UserName == actor.UserName && dismissal.AlertKey == key, ct);

        if (existing is null)
        {
            var dismissal = new AlertDismissal(actor.UserName, key, request.SnoozedUntil, now);
            dismissal.MarkCreated(actor.UserName, now);
            db.Add(dismissal);
        }
        else
        {
            // ECARTER DEUX FOIS LA MEME ALERTE N'EST PAS UNE ERREUR : c'est ce qui arrive quand un
            // report arrive a terme et qu'on le repousse. On renouvelle plutot que de refuser.
            existing.Renew(request.SnoozedUntil, now);
            existing.MarkUpdated(actor.UserName, now);
        }

        await db.SaveChangesAsync(ct);

        return ApplicationResult<AlertInboxResponse>.Success(await BuildAsync(false, true, actor, ct));
    }

    public async Task<ApplicationResult<AlertInboxResponse>> RestoreAsync(
        string alertKey,
        OperationContext actor,
        CancellationToken ct)
    {
        var key = alertKey?.Trim();

        var dismissal = await db.Set<AlertDismissal>()
            .SingleOrDefaultAsync(
                current => current.UserName == actor.UserName && current.AlertKey == key, ct);

        if (dismissal is null)
        {
            return ApplicationResult<AlertInboxResponse>.NotFound("Cette alerte n'est pas écartée.");
        }

        // ICI, ET ICI SEULEMENT, une ligne se supprime : un ecartement n'est pas un fait metier,
        // c'est une preference d'affichage. La garder barree encombrerait la table sans rien
        // apprendre a personne.
        db.Remove(dismissal);
        await db.SaveChangesAsync(ct);

        return ApplicationResult<AlertInboxResponse>.Success(await BuildAsync(false, true, actor, ct));
    }

    public async Task<ApplicationResult<NotificationResponse>> MarkReadAsync(
        Guid notificationId,
        OperationContext actor,
        CancellationToken ct)
    {
        var notification = await db.Set<Notification>()
            .SingleOrDefaultAsync(current => current.Id == notificationId, ct);

        // ON NE MARQUE LUE QUE SA PROPRE NOTIFICATION. Sans ce controle, un identifiant devine
        // permettrait de faire disparaitre une alerte de la boite de quelqu'un d'autre.
        if (notification is null
            || !string.Equals(notification.Recipient, actor.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return ApplicationResult<NotificationResponse>.NotFound("Notification introuvable.");
        }

        var now = DateTimeOffset.UtcNow;
        notification.MarkRead(now);
        notification.MarkUpdated(actor.UserName, now);
        await db.SaveChangesAsync(ct);

        return ApplicationResult<NotificationResponse>.Success(Map(notification));
    }

    public async Task<ApplicationResult<int>> MarkAllReadAsync(OperationContext actor, CancellationToken ct)
    {
        var pending = await db.Set<Notification>()
            .Where(notification => notification.Recipient == actor.UserName && notification.ReadAt == null)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;

        foreach (var notification in pending)
        {
            notification.MarkRead(now);
            notification.MarkUpdated(actor.UserName, now);
        }

        await db.SaveChangesAsync(ct);

        return ApplicationResult<int>.Success(pending.Count);
    }

    public async Task<ApplicationResult<IReadOnlyList<AlertPreferenceResponse>>> GetPreferencesAsync(
        CancellationToken ct)
    {
        var stored = await db.Set<AlertPreference>().AsNoTracking().ToListAsync(ct);

        // LES DEFAUTS SONT RENDUS COMME S'ILS ETAIENT ENREGISTRES. Rendre une liste vide tant que
        // personne n'a regle obligerait l'ecran a connaitre les defauts lui aussi - deux verites
        // pour un seul reglage.
        var preferences = Enum.GetValues<AlertSourceKind>()
            .Where(kind => kind is not AlertSourceKind.Event and not AlertSourceKind.Agenda)
            .Select(kind =>
            {
                var match = stored.SingleOrDefault(preference => preference.SourceKind == kind);

                return new AlertPreferenceResponse(
                    kind,
                    match?.IsEnabled ?? true,
                    match?.LeadDays ?? AlertPreference.DefaultLeadDays(kind));
            })
            .ToList();

        return ApplicationResult<IReadOnlyList<AlertPreferenceResponse>>.Success(preferences);
    }

    public async Task<ApplicationResult<AlertPreferenceResponse>> UpdatePreferenceAsync(
        AlertSourceKind sourceKind,
        UpdateAlertPreferenceRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (sourceKind == AlertSourceKind.Event)
        {
            return ApplicationResult<AlertPreferenceResponse>.Validation(
                "Les notifications d'événement ne se règlent pas : elles signalent un fait qui a eu lieu.");
        }

        if (sourceKind == AlertSourceKind.Agenda)
        {
            return ApplicationResult<AlertPreferenceResponse>.Validation(
                "Les rappels d'agenda ne se règlent pas pour le groupe : chacun choisit le sien, événement par événement.");
        }

        var now = DateTimeOffset.UtcNow;

        var preference = await db.Set<AlertPreference>()
            .SingleOrDefaultAsync(current => current.SourceKind == sourceKind, ct);

        try
        {
            if (preference is null)
            {
                preference = new AlertPreference(sourceKind, request.IsEnabled, request.LeadDays, now, actor.UserName);
                db.Add(preference);
            }
            else
            {
                preference.Update(request.IsEnabled, request.LeadDays, now, actor.UserName);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AlertPreferenceResponse>.Validation(exception.Message);
        }

        await db.SaveChangesAsync(ct);

        return ApplicationResult<AlertPreferenceResponse>.Success(
            new AlertPreferenceResponse(preference.SourceKind, preference.IsEnabled, preference.LeadDays));
    }

    private static DateOnly Today => BusinessClock.Today();

    private async Task<AlertInboxResponse> BuildAsync(
        bool includeDismissed,
        bool includeRead,
        OperationContext actor,
        CancellationToken ct)
    {
        var today = Today;
        var preferences = await db.Set<AlertPreference>().AsNoTracking().ToListAsync(ct);

        var dismissals = await db.Set<AlertDismissal>().AsNoTracking()
            .Where(dismissal => dismissal.UserName == actor.UserName)
            .ToListAsync(ct);

        var hidden = dismissals
            .Where(dismissal => dismissal.HidesOn(today))
            .Select(dismissal => dismissal.AlertKey)
            .ToHashSet(StringComparer.Ordinal);

        var alerts = new List<Alert>();

        foreach (var source in sources)
        {
            // FILTRE DE DROIT, source par source.
            if (!permissions.Has(source.ReadPermission))
            {
                continue;
            }

            var preference = preferences.SingleOrDefault(current => current.SourceKind == source.Kind);

            if (preference is { IsEnabled: false })
            {
                continue;
            }

            var leadDays = preference?.LeadDays ?? AlertPreference.DefaultLeadDays(source.Kind);

            try
            {
                alerts.AddRange(await source.ScanAsync(today, leadDays, ct));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Un module en panne prive de SON alerte, pas des six autres.
                logger.LogWarning(
                    exception, "La source d'alertes {Source} a échoué : elle est ignorée pour cette boîte.", source.Kind);
            }
        }

        // RAPPELS D'AGENDA (module 1.11) : calculés ICI, à l'ouverture de la boîte, comme les
        // échéances - aucune tâche de fond ne les « déclenche ». Ils sont à UNE personne, d'où un
        // port à part qui reçoit le compte. La clé de l'agenda les ouvre ; aucune préférence de
        // groupe ne les coupe (le délai est choisi événement par événement).
        if (actor.UserId is { } reminderUserId && permissions.Has(PermissionCatalog.AgendaUse))
        {
            try
            {
                alerts.AddRange(await reminders.ScanDueRemindersAsync(reminderUserId, DateTimeOffset.UtcNow, ct));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Les rappels d'agenda ont échoué : ils sont ignorés pour cette boîte.");
            }
        }

        // NATURES COUPEES PAR LE COMPTE (« Mes préférences ») : traitées comme un écartement
        // permanent de toute la nature - « Afficher les écartées » les rend donc visibles. Une
        // alerte URGENTE n'est jamais tue : couper le bruit ne doit pas cacher un retard.
        var muted = actor.UserId is { } userId
            ? await db.Set<UserPreferences>().AsNoTracking()
                .Where(preferences => preferences.UserId == userId)
                .SingleOrDefaultAsync(ct)
            : null;

        var visible = includeDismissed
            ? alerts
            : alerts
                .Where(alert => !hidden.Contains(alert.Key))
                .Where(alert => muted is null || !muted.Mutes(alert.SourceKind, alert.Severity))
                .ToList();

        // LE PLUS URGENT D'ABORD, puis le plus proche : c'est l'ordre dans lequel on traite une
        // file, pas l'ordre des modules.
        var ordered = visible
            .OrderByDescending(alert => alert.Severity)
            .ThenBy(alert => alert.DaysRemaining ?? int.MinValue)
            .ThenBy(alert => alert.Title, StringComparer.CurrentCulture)
            .Take(300)
            .ToList();

        var notificationQuery = db.Set<Notification>().AsNoTracking()
            .Where(notification => notification.Recipient == actor.UserName);

        if (!includeRead)
        {
            notificationQuery = notificationQuery.Where(notification => notification.ReadAt == null);
        }

        var notifications = await notificationQuery
            .OrderByDescending(notification => notification.RaisedAt)
            .Take(200)
            .ToListAsync(ct);

        var unread = await db.Set<Notification>()
            .CountAsync(notification => notification.Recipient == actor.UserName && notification.ReadAt == null, ct);

        return new AlertInboxResponse(
            ordered,
            notifications.Select(Map).ToList(),
            ordered.Count(alert => alert.Severity == AlertSeverity.Urgent),
            unread);
    }

    private static NotificationResponse Map(Notification notification) => new(
        notification.Id,
        notification.Recipient,
        notification.Title,
        notification.Body,
        notification.Severity,
        notification.SourceKind,
        notification.SourceId,
        notification.SourceReference,
        notification.HotelUnitCode,
        notification.RaisedAt,
        notification.RaisedBy,
        notification.ReadAt);
}

/// <summary>
/// Depose une notification dans la boite de quelqu'un, a la demande d'un autre module.
///
/// IL NE LEVE JAMAIS, ET C'EST LA REGLE QUI COMPTE. Une notification qui echoue ne doit pas faire
/// echouer l'affectation qu'elle annonce : le geste metier passe d'abord, le signalement est un
/// confort. Un appelant qui verrait son affectation refusee parce que la boite d'un collegue est
/// pleine ne comprendrait pas - et aurait raison.
///
/// IL N'ENREGISTRE PAS L'EXPEDITEUR COMME DESTINATAIRE. Se notifier soi-meme de sa propre action
/// remplirait la boite de celui qui travaille, et de lui seul.
/// </summary>
public sealed class NotificationDispatcher(
    RaqmiDbContext db,
    ILogger<NotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task NotifyAsync(NotifyRequest request, OperationContext actor, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Recipient))
            {
                return;
            }

            if (string.Equals(request.Recipient.Trim(), actor.UserName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;

            var notification = new Notification(
                request.Recipient,
                request.Title,
                request.Body,
                request.Severity,
                request.SourceKind,
                request.SourceId,
                request.SourceReference,
                request.HotelUnitCode,
                now,
                actor.UserName);

            notification.MarkCreated(actor.UserName, now);
            db.Add(notification);

            // PAS DE SaveChanges ICI : l'appelant est au milieu de sa propre transaction, et
            // enregistrer maintenant validerait son travail a moitie. La notification part avec le
            // geste qu'elle annonce - ou ne part pas du tout, ce qui est la bonne reponse.
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception, "Notification vers {Recipient} abandonnée : le geste métier n'est pas affecté.",
                request.Recipient);
        }

        await Task.CompletedTask;
    }
}
