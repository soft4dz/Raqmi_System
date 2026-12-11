using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Workspace;

/// <summary>
/// « Mon agenda » (module 1.11, docs/reorganisation/14 § 7) : un événement personnel - un
/// rendez-vous, une réunion, un rappel à soi-même.
///
/// UN ÉVÉNEMENT N'APPARTIENT QU'À SON AUTEUR (<see cref="OwnerUserId"/>). En v1, personne d'autre
/// ne le lit, administrateur compris : l'agenda partagé (salles, équipes, invitations) est hors
/// périmètre (décision 8).
///
/// LES BORNES SONT DES INSTANTS. Le service les reçoit à l'heure d'Alger et les range en UTC,
/// comme tout le dépôt. Une journée entière va de minuit (heure d'Alger) de son premier jour à
/// minuit du lendemain de son dernier jour : la fin est EXCLUE, ce qui fait qu'un événement d'une
/// journée dure exactement vingt-quatre heures. Le domaine ne connaît pas le fuseau
/// (<c>BusinessClock</c> vit dans la couche Application) : c'est le service qui pose ces minuits.
///
/// LE RAPPEL EST UN DÉCALAGE, PAS UNE DATE. « Quinze minutes avant » suit l'événement quand on le
/// déplace ; une date de rappel recopiée resterait à l'ancienne heure. Rien ne le déclenche : il
/// est calculé à la lecture (l'API n'a aucune tâche de fond) et apparaît dans « Mes alertes ».
/// </summary>
public sealed class CalendarEvent : AuditableEntity
{
    public const int TitleMaxLength = 200;

    public const int LocationMaxLength = 200;

    public const int NoteMaxLength = 2000;

    /// <summary>Un rappel au plus quatorze jours avant : au-delà, c'est une échéance, pas un rappel.</summary>
    public const int MaxReminderMinutes = 14 * 24 * 60;

    /// <summary>
    /// Trente et un jours au plus. Un événement plus long n'est plus un rendez-vous mais une
    /// période (une saison, un chantier) ; il encombrerait chaque jour du mois sans rien apprendre.
    /// </summary>
    public const int MaxDurationDays = 31;

    private CalendarEvent()
    {
    }

    public CalendarEvent(
        Guid ownerUserId,
        string title,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        bool isAllDay,
        string? location,
        string? note,
        int? reminderMinutesBefore)
    {
        if (ownerUserId == Guid.Empty)
        {
            throw new ArgumentException("Un événement appartient à un compte.", nameof(ownerUserId));
        }

        OwnerUserId = ownerUserId;
        Apply(title, startsAt, endsAt, isAllDay, location, note, reminderMinutesBefore);
    }

    public Guid OwnerUserId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    /// <summary>Début, instant UTC.</summary>
    public DateTimeOffset StartsAt { get; private set; }

    /// <summary>Fin, instant UTC ; exclue pour une journée entière.</summary>
    public DateTimeOffset EndsAt { get; private set; }

    public bool IsAllDay { get; private set; }

    public string? Location { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Minutes avant le début ; nul quand aucun rappel n'est demandé.</summary>
    public int? ReminderMinutesBefore { get; private set; }

    /// <summary>L'instant où le rappel devient dû, ou nul sans rappel.</summary>
    public DateTimeOffset? ReminderAt =>
        ReminderMinutesBefore is { } minutes ? StartsAt.AddMinutes(-minutes) : null;

    /// <summary>
    /// Jusqu'à quand le rappel reste affiché : la fin de l'événement, et au moins une heure après
    /// son début - un événement sans durée (« appeler le fournisseur à 10 h ») ne doit pas faire
    /// disparaître son rappel à l'instant même où il commence.
    /// </summary>
    public DateTimeOffset ReminderVisibleUntil =>
        EndsAt > StartsAt.AddHours(1) ? EndsAt : StartsAt.AddHours(1);

    /// <summary>Le rappel est-il dû à cet instant ?</summary>
    public bool IsReminderDue(DateTimeOffset utcNow) =>
        ReminderAt is { } at && utcNow >= at && utcNow < ReminderVisibleUntil;

    /// <summary>L'événement chevauche-t-il l'intervalle [from, to[ ?</summary>
    public bool Overlaps(DateTimeOffset from, DateTimeOffset to) =>
        StartsAt < to && (EndsAt > from || (EndsAt == StartsAt && StartsAt >= from));

    public void Update(
        string title,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        bool isAllDay,
        string? location,
        string? note,
        int? reminderMinutesBefore) =>
        Apply(title, startsAt, endsAt, isAllDay, location, note, reminderMinutesBefore);

    private void Apply(
        string title,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        bool isAllDay,
        string? location,
        string? note,
        int? reminderMinutesBefore)
    {
        var normalizedTitle = DomainText.Require(title, nameof(title), TitleMaxLength);
        var normalizedLocation = DomainText.Optional(location, nameof(location), LocationMaxLength);
        var normalizedNote = DomainText.Optional(note, nameof(note), NoteMaxLength);

        // Un événement sans durée est permis (un appel, une échéance personnelle) ; une fin avant
        // le début, jamais.
        if (endsAt < startsAt)
        {
            throw new ArgumentException("La fin d'un événement ne peut pas précéder son début.", nameof(endsAt));
        }

        // Une journée entière couvre au moins une journée : sa fin est le minuit qui suit.
        if (isAllDay && endsAt == startsAt)
        {
            throw new ArgumentException("Une journée entière dure au moins une journée.", nameof(endsAt));
        }

        if (endsAt - startsAt > TimeSpan.FromDays(MaxDurationDays))
        {
            throw new ArgumentException(
                $"Un événement dure {MaxDurationDays} jours au plus.", nameof(endsAt));
        }

        if (reminderMinutesBefore is { } minutes && (minutes < 0 || minutes > MaxReminderMinutes))
        {
            throw new ArgumentException(
                "Un rappel se pose entre l'heure de l'événement et quatorze jours avant.", nameof(reminderMinutesBefore));
        }

        Title = normalizedTitle;
        StartsAt = startsAt.ToUniversalTime();
        EndsAt = endsAt.ToUniversalTime();
        IsAllDay = isAllDay;
        Location = normalizedLocation;
        Note = normalizedNote;
        ReminderMinutesBefore = reminderMinutesBefore;
    }
}
