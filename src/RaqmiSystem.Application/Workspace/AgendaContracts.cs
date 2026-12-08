using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Workspace;

/// <summary>
/// D'où vient une ligne de l'agenda. <see cref="Personal"/> est la seule qui s'écrit ; toutes les
/// autres sont des ÉCHÉANCES DE L'ERP, lues dans leur module et jamais recopiées.
/// </summary>
public enum AgendaSourceKind
{
    /// <summary>Événement personnel (workspace.calendar_events).</summary>
    Personal = 1,

    /// <summary>Anomalie confiée à la personne (22.6) : échéance de traitement.</summary>
    Anomaly = 2,

    /// <summary>Instruction de direction diffusée dans ses unités et pas encore accusée (22.8).</summary>
    Instruction = 3,

    /// <summary>Ordre de travail de maintenance (13) : date prévue.</summary>
    WorkOrder = 4,

    /// <summary>Échéance de mise en conformité de la veille juridique (23.6).</summary>
    ComplianceDeadline = 5,

    /// <summary>Contrat fournisseur en cours (20) : date de fin.</summary>
    SupplierContract = 6,

    /// <summary>Facture fournisseur à régler (12.2) : échéance.</summary>
    SupplierInvoice = 7,

    /// <summary>Ordre de paiement non réglé (5) : échéance.</summary>
    PaymentOrder = 8,

    /// <summary>Événement MICE (10.6) : date de l'événement.</summary>
    MiceEvent = 9,

    /// <summary>Absence validée (21) : du premier au dernier jour.</summary>
    Absence = 10,

    /// <summary>Fin d'un contrat à durée déterminée (21).</summary>
    FixedTermContractEnd = 11
}

/// <summary>
/// Saisie d'un événement personnel, à l'heure d'Alger.
///
/// JOURNÉE ENTIÈRE : seules les DATES comptent - celle de <paramref name="StartsAt"/> est le
/// premier jour, celle de <paramref name="EndsAt"/> le DERNIER jour, inclus. Les heures sont
/// ignorées. Sinon, les deux instants sont pris tels quels.
/// </summary>
/// <param name="ReminderMinutesBefore">Minutes avant le début ; nul sans rappel.</param>
public sealed record CalendarEventRequest(
    string Title,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsAllDay,
    string? Location = null,
    string? Note = null,
    int? ReminderMinutesBefore = null);

/// <summary>
/// Un événement personnel, rendu à son seul auteur. Les instants sont à l'heure d'Alger ;
/// <see cref="FirstDay"/> et <see cref="LastDay"/> (inclus) disent quels jours il occupe.
/// </summary>
public sealed record CalendarEventResponse(
    Guid Id,
    string Title,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsAllDay,
    DateOnly FirstDay,
    DateOnly LastDay,
    string? Location,
    string? Note,
    int? ReminderMinutesBefore,
    DateTimeOffset? ReminderAt,
    bool IsReminderDue,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>
/// Une échéance de l'ERP, en lecture seule. <see cref="TabIndex"/> est l'écran qui montre
/// l'objet : un clic y mène. <see cref="LastDay"/> n'est différent de <see cref="Day"/> que pour
/// une absence, qui couvre une période.
/// </summary>
public sealed record AgendaDeadlineResponse(
    AgendaSourceKind Source,
    Guid SourceId,
    string? Reference,
    string Title,
    string? Detail,
    DateOnly Day,
    DateOnly LastDay,
    string? HotelUnitCode,
    bool IsLate,
    int TabIndex);

/// <summary>
/// L'agenda d'une période : les deux couches, rendues séparément - l'une s'écrit, l'autre non.
/// <see cref="VisibleSources"/> liste les sources que l'appelant a le droit de lire (la légende
/// de l'écran) ; une source absente n'est pas « vide », elle est hors de ses droits.
/// </summary>
public sealed record AgendaResponse(
    DateOnly From,
    DateOnly To,
    DateOnly Today,
    IReadOnlyList<CalendarEventResponse> Events,
    IReadOnlyList<AgendaDeadlineResponse> Deadlines,
    IReadOnlyList<AgendaSourceKind> VisibleSources);

/// <summary>Les bornes de lecture de l'agenda.</summary>
public static class AgendaLimits
{
    /// <summary>
    /// Plus longue période lue d'un coup : trois mois, de quoi couvrir la vue mois et ses bords.
    /// Au-delà, 400 : l'agenda n'est pas un export.
    /// </summary>
    public const int MaxRangeDays = 93;

    /// <summary>Au plus tant de lignes par source d'échéances sur une période.</summary>
    public const int MaxItemsPerSource = 200;

    /// <summary>Au plus tant d'événements personnels sur une période.</summary>
    public const int MaxEvents = 500;
}

/// <summary>Le compteur interrogé toutes les 60 s (décision 2) : un entier, aucun texte.</summary>
public sealed record AgendaReminderCountResponse(int DueReminders);

/// <summary>
/// Mon agenda (module 1.11, docs/reorganisation/14 § 7).
///
/// Tout passe par l'appelant : aucune méthode ne prend un autre compte en paramètre. Un événement
/// d'un autre compte n'existe pas pour lui (404), administrateur compris.
/// </summary>
public interface IAgendaService
{
    /// <summary>
    /// Les événements de l'appelant et les échéances qu'il a le droit de voir, du jour
    /// <paramref name="from"/> au jour <paramref name="to"/> inclus (heure d'Alger).
    /// </summary>
    Task<ApplicationResult<AgendaResponse>> GetAsync(
        DateOnly? from,
        DateOnly? to,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CalendarEventResponse>> CreateAsync(
        CalendarEventRequest request,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<CalendarEventResponse>> UpdateAsync(
        Guid eventId,
        CalendarEventRequest request,
        OperationContext actor,
        CancellationToken cancellationToken);

    /// <summary>Supprime l'événement et le rend une dernière fois.</summary>
    Task<ApplicationResult<CalendarEventResponse>> DeleteAsync(
        Guid eventId,
        OperationContext actor,
        CancellationToken cancellationToken);

    Task<ApplicationResult<AgendaReminderCountResponse>> GetDueReminderCountAsync(
        OperationContext actor,
        CancellationToken cancellationToken);
}

/// <summary>
/// Les rappels d'agenda dus, sous forme d'alertes de « Mes alertes ».
///
/// UN PORT À PART, ET NON UNE <see cref="IAlertSource"/> DE PLUS. Une source d'alertes balaie un
/// module pour TOUT le périmètre de l'appelant et ignore qui il est ; un rappel est à une seule
/// personne. La boîte appelle donc ce port avec le compte de l'appelant, après ses sources.
/// </summary>
public interface IAgendaReminderSource
{
    Task<IReadOnlyList<Alert>> ScanDueRemindersAsync(
        Guid userId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
