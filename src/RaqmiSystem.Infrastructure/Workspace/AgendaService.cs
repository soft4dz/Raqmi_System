using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Workspace;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.HumanResources;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Mice;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Domain.TechnicalMaintenance;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Domain.Workspace;
using RaqmiSystem.Infrastructure.Alerts;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Workspace;

/// <summary>
/// Serveur de « Mon agenda » (module 1.11, voir <see cref="IAgendaService"/>).
///
/// DEUX COUCHES, DEUX RÈGLES DE LECTURE.
/// <list type="bullet">
///   <item>LES ÉVÉNEMENTS PERSONNELS n'appartiennent qu'à leur auteur. Chaque requête part de
///         <c>owner_user_id = appelant</c> ; un événement d'un autre compte n'existe pas (404),
///         administrateur compris. Aucune permission ne contourne cette règle ;</item>
///   <item>LES ÉCHÉANCES DE L'ERP sont lues dans leur module, en lecture seule, avec le MÊME
///         filtre que « Mes alertes » et « Mon espace » : la permission de lecture du module
///         d'origine (celle de sa route de liste), puis le périmètre d'unités du jeton. Une source
///         sans droit n'est pas interrogée du tout - elle n'apparaît pas dans la légende.</item>
/// </list>
///
/// LE NOM EST LA CLÉ DES AFFECTATIONS, comme dans « Mon espace » : une anomalie « confiée à
/// Karim » porte la chaîne d'acteur, pas un identifiant de compte.
///
/// Le journal d'audit trace chaque création, modification et suppression (actions
/// <c>agenda.event.*</c>), SANS le titre, le lieu ni la note : le journal est lisible par
/// l'administration, l'agenda personnel ne l'est pas.
/// </summary>
public sealed class AgendaService(
    RaqmiDbContext dbContext,
    ICurrentUnitScope scope,
    ICurrentPermissions permissions,
    IAuditLogWriter auditLogWriter) : IAgendaService
{
    private const string AuditEntityName = "workspace.calendar_events";

    private const string AccountRequired = "Compte introuvable.";

    private const string EventNotFound = "Événement introuvable.";

    // Les écrans d'origine (onglets du client Windows), pour qu'un clic mène quelque part. Ce sont
    // les mêmes que ceux des alertes et de « Mon espace ».
    private const int AnomalyTab = 40;
    private const int InstructionTab = 37;
    private const int WorkOrderTab = 33;
    private const int ComplianceTab = 36;
    private const int SupplierContractTab = 42;
    private const int SupplierInvoiceTab = 50;
    private const int PaymentOrderTab = 6;
    private const int MiceTab = 28;
    private const int HumanResourcesTab = 22;

    // ------------------------------------------------------------------ lecture

    public async Task<ApplicationResult<AgendaResponse>> GetAsync(
        DateOnly? from,
        DateOnly? to,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<AgendaResponse>.NotFound(AccountRequired);
        }

        if (from is not { } first || to is not { } last)
        {
            return ApplicationResult<AgendaResponse>.Validation(
                "Précisez la période : from et to, au format AAAA-MM-JJ.");
        }

        if (last < first)
        {
            return ApplicationResult<AgendaResponse>.Validation("La fin de la période précède son début.");
        }

        if (last.DayNumber - first.DayNumber + 1 > AgendaLimits.MaxRangeDays)
        {
            return ApplicationResult<AgendaResponse>.Validation(
                $"L'agenda se lit par périodes de {AgendaLimits.MaxRangeDays} jours au plus.");
        }

        var today = BusinessClock.Today();
        var utcNow = DateTimeOffset.UtcNow;
        var rangeStart = StartOfDay(first);
        var rangeEnd = StartOfDay(last.AddDays(1));

        // ---------------------------------------------------- événements personnels
        var events = await dbContext.Set<CalendarEvent>()
            .AsNoTracking()
            .Where(calendarEvent => calendarEvent.OwnerUserId == userId
                && calendarEvent.StartsAt < rangeEnd
                && (calendarEvent.EndsAt > rangeStart
                    || (calendarEvent.EndsAt == calendarEvent.StartsAt && calendarEvent.StartsAt >= rangeStart)))
            .OrderBy(calendarEvent => calendarEvent.StartsAt)
            .Take(AgendaLimits.MaxEvents)
            .ToListAsync(cancellationToken);

        // ---------------------------------------------------------- échéances ERP
        var deadlines = new List<AgendaDeadlineResponse>();
        var visible = new List<AgendaSourceKind> { AgendaSourceKind.Personal };

        foreach (var source in Sources)
        {
            if (!permissions.Has(source.ReadPermission))
            {
                continue;
            }

            visible.Add(source.Kind);
            deadlines.AddRange(await source.Read(this, actor.UserName, first, last, today, cancellationToken));
        }

        var orderedDeadlines = deadlines
            .OrderBy(deadline => deadline.Day)
            .ThenBy(deadline => deadline.Source)
            .ThenBy(deadline => deadline.Title, StringComparer.CurrentCulture)
            .ToList();

        return ApplicationResult<AgendaResponse>.Success(new AgendaResponse(
            first,
            last,
            today,
            events.Select(calendarEvent => Map(calendarEvent, utcNow)).ToList(),
            orderedDeadlines,
            visible));
    }

    public async Task<ApplicationResult<AgendaReminderCountResponse>> GetDueReminderCountAsync(
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<AgendaReminderCountResponse>.NotFound(AccountRequired);
        }

        var due = await LoadDueRemindersAsync(dbContext, userId, DateTimeOffset.UtcNow, cancellationToken);

        return ApplicationResult<AgendaReminderCountResponse>.Success(new AgendaReminderCountResponse(due.Count));
    }

    // ------------------------------------------------------------------ écriture

    public async Task<ApplicationResult<CalendarEventResponse>> CreateAsync(
        CalendarEventRequest request,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<CalendarEventResponse>.NotFound(AccountRequired);
        }

        if (request is null)
        {
            return ApplicationResult<CalendarEventResponse>.Validation("Aucun événement transmis.");
        }

        CalendarEvent calendarEvent;

        try
        {
            var (startsAt, endsAt) = Normalize(request);
            calendarEvent = new CalendarEvent(
                userId,
                request.Title,
                startsAt,
                endsAt,
                request.IsAllDay,
                request.Location,
                request.Note,
                request.ReminderMinutesBefore);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<CalendarEventResponse>.Validation(StripParameterName(exception));
        }

        var now = DateTimeOffset.UtcNow;
        calendarEvent.MarkCreated(actor.UserName, now);
        dbContext.Add(calendarEvent);

        // L'écrivain d'audit enregistre : l'événement et sa trace partent ensemble.
        await WriteAuditAsync("agenda.event.created", calendarEvent, actor, cancellationToken);

        return ApplicationResult<CalendarEventResponse>.Success(Map(calendarEvent, now));
    }

    public async Task<ApplicationResult<CalendarEventResponse>> UpdateAsync(
        Guid eventId,
        CalendarEventRequest request,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<CalendarEventResponse>.NotFound(AccountRequired);
        }

        var calendarEvent = await FindOwnedAsync(eventId, userId, cancellationToken);

        if (calendarEvent is null)
        {
            return ApplicationResult<CalendarEventResponse>.NotFound(EventNotFound);
        }

        if (request is null)
        {
            return ApplicationResult<CalendarEventResponse>.Validation("Aucun événement transmis.");
        }

        try
        {
            var (startsAt, endsAt) = Normalize(request);
            calendarEvent.Update(
                request.Title,
                startsAt,
                endsAt,
                request.IsAllDay,
                request.Location,
                request.Note,
                request.ReminderMinutesBefore);
        }
        catch (ArgumentException exception)
        {
            dbContext.ChangeTracker.Clear();
            return ApplicationResult<CalendarEventResponse>.Validation(StripParameterName(exception));
        }

        var now = DateTimeOffset.UtcNow;
        calendarEvent.MarkUpdated(actor.UserName, now);

        await WriteAuditAsync("agenda.event.updated", calendarEvent, actor, cancellationToken);

        return ApplicationResult<CalendarEventResponse>.Success(Map(calendarEvent, now));
    }

    public async Task<ApplicationResult<CalendarEventResponse>> DeleteAsync(
        Guid eventId,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<CalendarEventResponse>.NotFound(AccountRequired);
        }

        var calendarEvent = await FindOwnedAsync(eventId, userId, cancellationToken);

        if (calendarEvent is null)
        {
            return ApplicationResult<CalendarEventResponse>.NotFound(EventNotFound);
        }

        var response = Map(calendarEvent, DateTimeOffset.UtcNow);

        // UNE VRAIE SUPPRESSION. Un rendez-vous personnel n'est pas un fait de gestion : le garder
        // barré n'apprendrait rien à personne. La trace d'audit, elle, demeure.
        dbContext.Remove(calendarEvent);

        await WriteAuditAsync("agenda.event.deleted", calendarEvent, actor, cancellationToken);

        return ApplicationResult<CalendarEventResponse>.Success(response);
    }

    // ------------------------------------------------------------------ rappels

    /// <summary>
    /// Les événements de ce compte dont le rappel est dû à cet instant. Partagé avec la boîte
    /// d'alertes (<see cref="AgendaReminderSource"/>) : le compteur de la barre latérale et
    /// « Mes alertes » ne peuvent pas diverger.
    /// </summary>
    internal static async Task<List<CalendarEvent>> LoadDueRemindersAsync(
        RaqmiDbContext dbContext,
        Guid userId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        // Pré-filtre en base, large et sûr : un rappel se pose au plus quatorze jours avant, et
        // reste visible au plus trente et un jours (la durée maximale) après le début.
        var latestStart = utcNow.AddMinutes(CalendarEvent.MaxReminderMinutes);
        var earliestStart = utcNow.AddDays(-CalendarEvent.MaxDurationDays - 1);

        var candidates = await dbContext.Set<CalendarEvent>()
            .AsNoTracking()
            .Where(calendarEvent => calendarEvent.OwnerUserId == userId
                && calendarEvent.ReminderMinutesBefore != null
                && calendarEvent.StartsAt <= latestStart
                && calendarEvent.StartsAt >= earliestStart)
            .ToListAsync(cancellationToken);

        return candidates
            .Where(calendarEvent => calendarEvent.IsReminderDue(utcNow))
            .OrderBy(calendarEvent => calendarEvent.StartsAt)
            .ToList();
    }

    // ------------------------------------------------------------------ outils

    /// <summary>
    /// Minuit à Alger d'un jour donné, en instant. Passe par le fuseau de <see cref="BusinessClock"/>
    /// plutôt que par un décalage recopié.
    /// </summary>
    internal static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, BusinessClock.Zone.GetUtcOffset(local));
    }

    /// <summary>
    /// Une journée entière ne garde que ses dates : du minuit de son premier jour au minuit qui suit
    /// son dernier jour. Un événement horaire garde ses deux instants.
    /// </summary>
    private static (DateTimeOffset StartsAt, DateTimeOffset EndsAt) Normalize(CalendarEventRequest request)
    {
        if (!request.IsAllDay)
        {
            return (request.StartsAt, request.EndsAt);
        }

        var firstDay = BusinessClock.DateOf(request.StartsAt);
        var lastDay = BusinessClock.DateOf(request.EndsAt);

        if (lastDay < firstDay)
        {
            throw new ArgumentException("Le dernier jour précède le premier.", nameof(request.EndsAt));
        }

        return (StartOfDay(firstDay), StartOfDay(lastDay.AddDays(1)));
    }

    private Task<CalendarEvent?> FindOwnedAsync(Guid eventId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<CalendarEvent>()
            .SingleOrDefaultAsync(
                calendarEvent => calendarEvent.Id == eventId && calendarEvent.OwnerUserId == userId,
                cancellationToken);

    private static CalendarEventResponse Map(CalendarEvent calendarEvent, DateTimeOffset utcNow)
    {
        var firstDay = BusinessClock.DateOf(calendarEvent.StartsAt);

        // La fin d'une journée entière est EXCLUE : son dernier jour est la veille du minuit final.
        var lastDay = calendarEvent.IsAllDay
            ? BusinessClock.DateOf(calendarEvent.EndsAt).AddDays(-1)
            : BusinessClock.DateOf(calendarEvent.EndsAt);

        return new CalendarEventResponse(
            calendarEvent.Id,
            calendarEvent.Title,
            BusinessClock.ToBusinessTime(calendarEvent.StartsAt),
            BusinessClock.ToBusinessTime(calendarEvent.EndsAt),
            calendarEvent.IsAllDay,
            firstDay,
            lastDay < firstDay ? firstDay : lastDay,
            calendarEvent.Location,
            calendarEvent.Note,
            calendarEvent.ReminderMinutesBefore,
            calendarEvent.ReminderAt is { } at ? BusinessClock.ToBusinessTime(at) : null,
            calendarEvent.IsReminderDue(utcNow),
            BusinessClock.ToBusinessTime(calendarEvent.CreatedAt),
            calendarEvent.UpdatedAt is { } updated ? BusinessClock.ToBusinessTime(updated) : null);
    }

    // ArgumentException ajoute « (Parameter 'x') » au message : l'utilisateur n'a pas à le lire.
    private static string StripParameterName(ArgumentException exception) =>
        exception.ParamName is null
            ? exception.Message
            : exception.Message.Replace($" (Parameter '{exception.ParamName}')", string.Empty, StringComparison.Ordinal);

    private async Task WriteAuditAsync(
        string action,
        CalendarEvent calendarEvent,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        // NI TITRE, NI LIEU, NI NOTE : seulement la forme de l'événement.
        var details = new
        {
            startsAt = calendarEvent.StartsAt,
            endsAt = calendarEvent.EndsAt,
            isAllDay = calendarEvent.IsAllDay,
            reminderMinutesBefore = calendarEvent.ReminderMinutesBefore
        };

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                actor.UserId,
                actor.UserName,
                action,
                AuditEntityName,
                calendarEvent.Id.ToString(),
                actor.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }

    // ------------------------------------------------------------- sources ERP

    private sealed record DeadlineSource(
        AgendaSourceKind Kind,
        string ReadPermission,
        Func<AgendaService, string, DateOnly, DateOnly, DateOnly, CancellationToken, Task<IReadOnlyList<AgendaDeadlineResponse>>> Read);

    /// <summary>
    /// Les sources d'échéances, chacune avec la clé de lecture de SA route de liste. L'ordre est
    /// celui de la légende.
    /// </summary>
    private static readonly DeadlineSource[] Sources =
    [
        new(AgendaSourceKind.Anomaly, PermissionCatalog.AnomalyRead,
            (service, me, from, to, today, ct) => service.ReadAnomaliesAsync(me, from, to, today, ct)),
        new(AgendaSourceKind.Instruction, PermissionCatalog.InstructionRead,
            (service, me, from, to, today, ct) => service.ReadInstructionsAsync(me, from, to, today, ct)),
        new(AgendaSourceKind.WorkOrder, PermissionCatalog.TechnicalMaintenanceRead,
            (service, _, from, to, today, ct) => service.ReadWorkOrdersAsync(from, to, today, ct)),
        new(AgendaSourceKind.ComplianceDeadline, PermissionCatalog.RegulatoryRead,
            (service, _, from, to, today, ct) => service.ReadComplianceDeadlinesAsync(from, to, today, ct)),
        new(AgendaSourceKind.SupplierContract, PermissionCatalog.SupplierContractRead,
            (service, _, from, to, today, ct) => service.ReadSupplierContractsAsync(from, to, today, ct)),
        new(AgendaSourceKind.SupplierInvoice, PermissionCatalog.SupplierInvoiceRead,
            (service, _, from, to, today, ct) => service.ReadSupplierInvoicesAsync(from, to, today, ct)),
        new(AgendaSourceKind.PaymentOrder, PermissionCatalog.FinanceTreasuryRead,
            (service, _, from, to, today, ct) => service.ReadPaymentOrdersAsync(from, to, today, ct)),
        new(AgendaSourceKind.MiceEvent, PermissionCatalog.MiceRead,
            (service, _, from, to, today, ct) => service.ReadMiceEventsAsync(from, to, ct)),
        new(AgendaSourceKind.Absence, PermissionCatalog.HrEmployeeRead,
            (service, _, from, to, _, ct) => service.ReadAbsencesAsync(from, to, ct)),
        new(AgendaSourceKind.FixedTermContractEnd, PermissionCatalog.HrEmployeeRead,
            (service, _, from, to, _, ct) => service.ReadFixedTermEndsAsync(from, to, ct))
    ];

    /// <summary>Les anomalies CONFIÉES À L'APPELANT, encore ouvertes.</summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadAnomaliesAsync(
        string me, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<AnomalyReport>().AsNoTracking()
            .Where(anomaly => anomaly.Assignee == me
                && anomaly.DueOn != null
                && anomaly.DueOn >= from
                && anomaly.DueOn <= to
                && anomaly.Status != AnomalyStatus.Cloturee
                && anomaly.Status != AnomalyStatus.SansSuite
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(anomaly.HotelUnitCode)))
            .OrderBy(anomaly => anomaly.DueOn)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(anomaly => new AgendaDeadlineResponse(
            AgendaSourceKind.Anomaly,
            anomaly.Id,
            anomaly.Reference,
            $"Anomalie {anomaly.Reference} à traiter",
            anomaly.Title,
            anomaly.DueOn!.Value,
            anomaly.DueOn!.Value,
            anomaly.HotelUnitCode,
            anomaly.IsLate(today),
            AnomalyTab)).ToList();
    }

    /// <summary>
    /// Les instructions de direction diffusées dans les unités de l'appelant (ou à tout le
    /// groupe) qu'il n'a PAS ENCORE ACCUSÉES : une instruction n'est confiée à personne en
    /// particulier, elle attend l'accusé de chacun de ses destinataires.
    /// </summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadInstructionsAsync(
        string me, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<DirectionInstruction>().AsNoTracking()
            .Where(instruction => instruction.Status == InstructionStatus.Issued
                && instruction.DueOn != null
                && instruction.DueOn >= from
                && instruction.DueOn <= to
                && !dbContext.Set<InstructionAcknowledgement>()
                    .Any(acknowledgement => acknowledgement.InstructionId == instruction.Id && acknowledgement.Actor == me)
                && (scope.Scope.IsGlobal
                    || instruction.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(instruction.HotelUnitCode)))
            .OrderBy(instruction => instruction.DueOn)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(instruction => new AgendaDeadlineResponse(
            AgendaSourceKind.Instruction,
            instruction.Id,
            null,
            "Instruction à appliquer",
            instruction.Title,
            instruction.DueOn!.Value,
            instruction.DueOn!.Value,
            instruction.HotelUnitCode,
            instruction.IsLate(today),
            InstructionTab)).ToList();
    }

    /// <summary>Les ordres de travail ouverts des unités de l'appelant, à leur date prévue.</summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadWorkOrdersAsync(
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<WorkOrder>().AsNoTracking()
            .Where(order => order.DueDate >= from
                && order.DueDate <= to
                && order.Status != WorkOrderStatus.Completed
                && order.Status != WorkOrderStatus.Cancelled
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(order.HotelUnitCode)))
            .OrderBy(order => order.DueDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(order => new AgendaDeadlineResponse(
            AgendaSourceKind.WorkOrder,
            order.Id,
            null,
            order.IsPreventive ? "Maintenance préventive" : "Ordre de travail",
            order.Technician is null ? order.Description : $"{order.Description} — {order.Technician}",
            order.DueDate,
            order.DueDate,
            order.HotelUnitCode,
            order.DueDate < today,
            WorkOrderTab)).ToList();
    }

    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadComplianceDeadlinesAsync(
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<ComplianceDeadline>().AsNoTracking()
            .Where(deadline => deadline.Status == ComplianceDeadlineStatus.Open
                && deadline.DueOn >= from
                && deadline.DueOn <= to
                && (scope.Scope.IsGlobal
                    || deadline.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(deadline.HotelUnitCode)))
            .OrderBy(deadline => deadline.DueOn)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(deadline => new AgendaDeadlineResponse(
            AgendaSourceKind.ComplianceDeadline,
            deadline.Id,
            null,
            "Mise en conformité",
            deadline.Label,
            deadline.DueOn,
            deadline.DueOn,
            deadline.HotelUnitCode,
            deadline.IsLate(today),
            ComplianceTab)).ToList();
    }

    /// <summary>Les contrats en cours qui arrivent à leur terme dans la période.</summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadSupplierContractsAsync(
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<SupplierContract>().AsNoTracking()
            .Where(contract => contract.Status == SupplierContractStatus.EnCours
                && contract.EndDate >= from
                && contract.EndDate <= to
                && (scope.Scope.IsGlobal
                    || contract.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(contract.HotelUnitCode)))
            .OrderBy(contract => contract.EndDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(contract => new AgendaDeadlineResponse(
            AgendaSourceKind.SupplierContract,
            contract.Id,
            contract.Reference,
            $"Fin du contrat {contract.Reference}",
            contract.Subject,
            contract.EndDate,
            contract.EndDate,
            contract.HotelUnitCode,
            contract.EndDate < today,
            SupplierContractTab)).ToList();
    }

    /// <summary>Les factures fournisseurs encore à régler : saisies ou approuvées.</summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadSupplierInvoicesAsync(
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<SupplierInvoice>().AsNoTracking()
            .Where(invoice => (invoice.Status == SupplierInvoiceStatus.Saisie
                    || invoice.Status == SupplierInvoiceStatus.Approuvee)
                && invoice.DueDate >= from
                && invoice.DueDate <= to
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(invoice.HotelUnitCode)))
            .OrderBy(invoice => invoice.DueDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(invoice => new AgendaDeadlineResponse(
            AgendaSourceKind.SupplierInvoice,
            invoice.Id,
            invoice.Reference,
            $"Facture {invoice.Reference} à échéance",
            $"{invoice.SupplierCode} — n° {invoice.SupplierNumber}",
            invoice.DueDate,
            invoice.DueDate,
            invoice.HotelUnitCode,
            invoice.DueDate < today,
            SupplierInvoiceTab)).ToList();
    }

    /// <summary>
    /// Les ordres de paiement en brouillon ou approuvés. UN ORDRE N'A PAS D'UNITÉ (il est tiré sur
    /// un compte bancaire du groupe) : il suit la règle de l'écran de trésorerie, qui le montre à
    /// tout détenteur de la clé de lecture.
    /// </summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadPaymentOrdersAsync(
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var rows = await dbContext.Set<PaymentOrder>().AsNoTracking()
            .Where(order => (order.Status == PaymentOrderStatus.Draft || order.Status == PaymentOrderStatus.Approved)
                && order.DueDate >= from
                && order.DueDate <= to)
            .OrderBy(order => order.DueDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(order => new AgendaDeadlineResponse(
            AgendaSourceKind.PaymentOrder,
            order.Id,
            order.Reference,
            order.Status == PaymentOrderStatus.Draft ? "Ordre de paiement à approuver" : "Ordre de paiement à régler",
            $"{order.Beneficiary} — {order.Amount:N2} DA",
            order.DueDate,
            order.DueDate,
            null,
            order.DueDate < today,
            PaymentOrderTab)).ToList();
    }

    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadMiceEventsAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await dbContext.Set<EventBooking>().AsNoTracking()
            .Where(booking => booking.Status != EventBookingStatus.Cancelled
                && booking.EventDate >= from
                && booking.EventDate <= to
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(booking.HotelUnitCode)))
            .OrderBy(booking => booking.EventDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .Select(booking => new
            {
                booking.Id,
                booking.Reference,
                booking.Title,
                booking.EventDate,
                booking.StartTime,
                booking.FunctionSpaceCode,
                booking.HotelUnitCode
            })
            .ToListAsync(ct);

        return rows.Select(booking => new AgendaDeadlineResponse(
            AgendaSourceKind.MiceEvent,
            booking.Id,
            booking.Reference,
            $"{booking.StartTime:HH:mm} {booking.Title}",
            $"Salle {booking.FunctionSpaceCode}",
            booking.EventDate,
            booking.EventDate,
            booking.HotelUnitCode,
            false,
            MiceTab)).ToList();
    }

    /// <summary>
    /// Les absences VALIDÉES qui touchent la période, du premier au dernier jour, des
    /// collaborateurs des unités de l'appelant.
    /// </summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadAbsencesAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await dbContext.Set<AbsenceRequest>().AsNoTracking()
            .Where(absence => absence.Status == AbsenceStatus.Approved
                && absence.StartDate <= to
                && absence.EndDate >= from)
            .Join(
                dbContext.Set<Employee>().AsNoTracking(),
                absence => absence.EmployeeId,
                employee => employee.Id,
                (absence, employee) => new
                {
                    absence.Id,
                    absence.Type,
                    absence.StartDate,
                    absence.EndDate,
                    employee.FirstName,
                    employee.LastName,
                    employee.HotelUnitCode
                })
            .Where(row => scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(row.HotelUnitCode))
            .OrderBy(row => row.StartDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(row => new AgendaDeadlineResponse(
            AgendaSourceKind.Absence,
            row.Id,
            null,
            $"Absence de {row.FirstName} {row.LastName}",
            AbsenceLabel(row.Type),
            row.StartDate,
            row.EndDate,
            row.HotelUnitCode,
            false,
            HumanResourcesTab)).ToList();
    }

    /// <summary>Les contrats à durée déterminée en vigueur qui se terminent dans la période.</summary>
    private async Task<IReadOnlyList<AgendaDeadlineResponse>> ReadFixedTermEndsAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await dbContext.Set<EmploymentContract>().AsNoTracking()
            .Where(contract => contract.Type == ContractType.FixedTerm
                && contract.Status == ContractStatus.Active
                && contract.EndDate != null
                && contract.EndDate >= from
                && contract.EndDate <= to)
            .Join(
                dbContext.Set<Employee>().AsNoTracking(),
                contract => contract.EmployeeId,
                employee => employee.Id,
                (contract, employee) => new
                {
                    contract.Id,
                    contract.EndDate,
                    employee.FirstName,
                    employee.LastName,
                    employee.HotelUnitCode
                })
            .Where(row => scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(row.HotelUnitCode))
            .OrderBy(row => row.EndDate)
            .Take(AgendaLimits.MaxItemsPerSource)
            .ToListAsync(ct);

        return rows.Select(row => new AgendaDeadlineResponse(
            AgendaSourceKind.FixedTermContractEnd,
            row.Id,
            null,
            $"Fin de CDD de {row.FirstName} {row.LastName}",
            "Renouveler, titulariser ou laisser finir : la décision se prépare avant ce jour",
            row.EndDate!.Value,
            row.EndDate!.Value,
            row.HotelUnitCode,
            false,
            HumanResourcesTab)).ToList();
    }

    private static string AbsenceLabel(AbsenceType type) => type switch
    {
        AbsenceType.AnnualLeave => "Congé annuel",
        AbsenceType.SickLeave => "Maladie",
        AbsenceType.UnpaidLeave => "Congé sans solde",
        AbsenceType.Maternity => "Maternité",
        _ => "Absence"
    };
}

/// <summary>
/// Les rappels d'agenda dus, rendus comme des alertes de « Mes alertes » (voir
/// <see cref="IAgendaReminderSource"/>). Même calcul que le compteur de la barre latérale.
/// </summary>
public sealed class AgendaReminderSource(RaqmiDbContext dbContext) : IAgendaReminderSource
{
    /// <summary>L'onglet de « Mon agenda ».</summary>
    public const int AgendaTab = 59;

    public async Task<IReadOnlyList<Alert>> ScanDueRemindersAsync(
        Guid userId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var due = await AgendaService.LoadDueRemindersAsync(dbContext, userId, utcNow, cancellationToken);
        var today = BusinessClock.DateOf(utcNow);

        return due.Select(calendarEvent =>
        {
            var start = BusinessClock.ToBusinessTime(calendarEvent.StartsAt);
            var day = DateOnly.FromDateTime(start.DateTime);
            var remaining = day.DayNumber - today.DayNumber;
            var started = utcNow >= calendarEvent.StartsAt;

            var when = calendarEvent.IsAllDay
                ? $"le {start:dd/MM/yyyy}, journée entière"
                : $"le {start:dd/MM/yyyy} à {start:HH:mm}";

            return new Alert(
                // LA CLÉ PORTE LE DÉBUT : déplacer un événement fait revenir son rappel, même si
                // l'ancien avait été écarté.
                AlertRules.Key(AlertSourceKind.Agenda, calendarEvent.Id, "reminder:" + calendarEvent.StartsAt.UtcTicks),
                AlertSourceKind.Agenda,
                started ? AlertSeverity.Urgent : AlertSeverity.Attention,
                started ? $"En cours : {calendarEvent.Title}" : $"Rappel : {calendarEvent.Title}",
                calendarEvent.Location is { } location ? $"{when} — {location}" : when,
                calendarEvent.Id,
                null,
                null,
                day,
                remaining,
                AgendaTab);
        }).ToList();
    }
}
