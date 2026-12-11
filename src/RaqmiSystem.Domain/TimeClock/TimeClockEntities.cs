using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.TimeClock;

/// <summary>Sens du passage devant la badgeuse.</summary>
public enum ClockingDirection
{
    In = 1,
    Out = 2
}

/// <summary>
/// Pourquoi un pointage n'a pas ete rattache a un collaborateur. Conserve sur la ligne : un
/// pointage rejete ne disparait JAMAIS, sinon l'heure travaillee disparait avec lui.
/// </summary>
public enum ClockingRejection
{
    None = 0,
    UnknownBadge = 1,
    InactiveEmployee = 2,
    OtherUnit = 3,
    Duplicate = 4
}

/// <summary>
/// Une badgeuse declaree : le boitier physique pose a une entree de service.
///
/// <see cref="LastImportAt"/> est le seul signe de vie dont dispose l'exploitant. Une badgeuse
/// qui n'a rien remonte depuis trois jours est une badgeuse en panne ou debranchee, et le
/// dire vaut mieux que de decouvrir le trou en fin de mois sur la paie.
/// </summary>
public sealed class TimeClockDevice : AuditableEntity
{
    public const int CodeMaxLength = 40;

    public const int LabelMaxLength = 160;

    private TimeClockDevice()
    {
    }

    public TimeClockDevice(string hotelUnitCode, string code, string label, string? location)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Code = DomainText.RequireCode(code, nameof(code), CodeMaxLength);
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Location = DomainText.Optional(location, nameof(location), LabelMaxLength);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Label { get; private set; } = string.Empty;

    public string? Location { get; private set; }

    public DateTimeOffset? LastImportAt { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Silencieuse depuis plus de <paramref name="days"/> jours, ou jamais vue.</summary>
    public bool IsSilent(DateTimeOffset now, int days = 3)
    {
        return IsActive && (LastImportAt is null || LastImportAt.Value.AddDays(days) < now);
    }

    public void NoteImport(DateTimeOffset now) => LastImportAt = now;

    public void Update(string label, string? location)
    {
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Location = DomainText.Optional(location, nameof(location), LabelMaxLength);
    }

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;
}

/// <summary>
/// Un import de pointages : le lot remonte d'une badgeuse a un instant donne.
///
/// L'IMPORT EST UN OBJET, PAS UNE ACTION. Il porte son compte d'acceptes et de rejetes, son
/// auteur et son horodatage. Sans lui, un exploitant qui constate un trou dans la paie ne peut
/// pas savoir si le fichier a ete importe, quand, par qui, et combien de lignes sont tombees.
/// </summary>
public sealed class ClockingImport : AuditableEntity
{
    public const int SourceMaxLength = 260;

    private ClockingImport()
    {
    }

    public ClockingImport(string deviceCode, string hotelUnitCode, string source, DateTimeOffset importedAt, string importedBy)
    {
        DeviceCode = DomainText.RequireCode(deviceCode, nameof(deviceCode), TimeClockDevice.CodeMaxLength);
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Source = DomainText.Require(source, nameof(source), SourceMaxLength);
        ImportedAt = importedAt;
        ImportedBy = DomainText.Require(importedBy, nameof(importedBy), 160);
    }

    public string DeviceCode { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Nom du fichier, ou libelle de la source quand la remontee n'est pas un fichier.</summary>
    public string Source { get; private set; } = string.Empty;

    public DateTimeOffset ImportedAt { get; private set; }

    public string ImportedBy { get; private set; } = string.Empty;

    public int TotalRows { get; private set; }

    public int MatchedRows { get; private set; }

    public int RejectedRows { get; private set; }

    /// <summary>Lignes ecartees parce qu'elles etaient deja presentes : le rejeu est sans effet.</summary>
    public int DuplicateRows { get; private set; }

    public void Summarise(int total, int matched, int rejected, int duplicates)
    {
        TotalRows = total;
        MatchedRows = matched;
        RejectedRows = rejected;
        DuplicateRows = duplicates;
    }
}

/// <summary>
/// Un pointage : un badge devant une badgeuse, a un instant, dans un sens.
///
/// L'IDEMPOTENCE EST LA REGLE CENTRALE DU MODULE. Un fichier de badgeuse se reimporte sans cesse
/// - le reseau coupe, l'operateur recommence, le boitier renvoie la journee entiere. Le triplet
/// (badgeuse, badge, instant) identifie donc UN passage et un seul, et l'unicite est garantie en
/// BASE, pas par une lecture prealable. Sans elle, chaque reimport doublerait les heures
/// travaillees du mois.
///
/// UN POINTAGE NON RATTACHE EST CONSERVE. Badge inconnu, collaborateur inactif, mauvaise unite :
/// la ligne reste avec son motif. La supprimer effacerait une heure de presence reelle parce que
/// le referentiel RH etait en retard.
///
/// LA JOURNEE EST CELLE D'ALGER, FOURNIE PAR L'APPELANT. Le domaine ne connait pas le fuseau
/// d'exploitation (BusinessClock vit dans la couche application) : prise en UTC, la journee d'un
/// passage a 0 h 30 retombait sur la veille, et le releve du jour le perdait.
/// </summary>
public sealed class ClockingRecord
{
    public const int BadgeMaxLength = 60;

    private ClockingRecord()
    {
    }

    public ClockingRecord(
        Guid importId,
        string deviceCode,
        string hotelUnitCode,
        string badgeNumber,
        DateTimeOffset stampedAt,
        DateOnly businessDate,
        ClockingDirection direction)
    {
        // Garde-fou contre une date d'une autre provenance : la journee d'exploitation d'un instant
        // ne s'ecarte jamais de plus d'un jour de sa date UTC, quel que soit le fuseau.
        if (Math.Abs(businessDate.DayNumber - DateOnly.FromDateTime(stampedAt.UtcDateTime).DayNumber) > 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(businessDate),
                businessDate,
                "La journee du pointage doit etre celle de son instant.");
        }

        ImportId = importId;
        DeviceCode = DomainText.RequireCode(deviceCode, nameof(deviceCode), TimeClockDevice.CodeMaxLength);
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        BadgeNumber = DomainText.RequireCode(badgeNumber, nameof(badgeNumber), BadgeMaxLength);
        StampedAt = stampedAt;
        Direction = DomainText.RequireDefined(direction, nameof(direction));
        BusinessDate = businessDate;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ImportId { get; private set; }

    public string DeviceCode { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string BadgeNumber { get; private set; } = string.Empty;

    public DateTimeOffset StampedAt { get; private set; }

    /// <summary>Journee du pointage a Alger, pour lister une journee sans balayer des intervalles horaires.</summary>
    public DateOnly BusinessDate { get; private set; }

    public ClockingDirection Direction { get; private set; }

    public Guid? EmployeeId { get; private set; }

    public string? EmployeeNumber { get; private set; }

    public ClockingRejection Rejection { get; private set; } = ClockingRejection.None;

    public bool IsMatched => EmployeeId is not null;

    /// <summary>Rattache le pointage a un collaborateur : le rejet eventuel est efface.</summary>
    public void MatchTo(Guid employeeId, string employeeNumber)
    {
        EmployeeId = employeeId;
        EmployeeNumber = DomainText.Require(employeeNumber, nameof(employeeNumber), 60);
        Rejection = ClockingRejection.None;
    }

    /// <summary>Marque le pointage comme non rattachable, avec le motif exact.</summary>
    public void Reject(ClockingRejection rejection)
    {
        if (rejection == ClockingRejection.None)
        {
            throw new ArgumentException("Un rejet porte toujours un motif.", nameof(rejection));
        }

        EmployeeId = null;
        EmployeeNumber = null;
        Rejection = DomainText.RequireDefined(rejection, nameof(rejection));
    }
}
