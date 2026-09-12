using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.TimeClock;

namespace RaqmiSystem.Application.TimeClock;

public sealed record TimeClockDeviceResponse(
    Guid Id,
    string HotelUnitCode,
    string Code,
    string Label,
    string? Location,
    DateTimeOffset? LastImportAt,
    bool IsActive,
    bool IsSilent);

public sealed record ClockingImportResponse(
    Guid Id,
    string DeviceCode,
    string HotelUnitCode,
    string Source,
    DateTimeOffset ImportedAt,
    string ImportedBy,
    int TotalRows,
    int MatchedRows,
    int RejectedRows,
    int DuplicateRows);

public sealed record ClockingRecordResponse(
    Guid Id,
    string DeviceCode,
    string BadgeNumber,
    DateTimeOffset StampedAt,
    DateOnly BusinessDate,
    ClockingDirection Direction,
    string? EmployeeNumber,
    ClockingRejection Rejection,
    bool IsMatched);

public sealed record CreateTimeClockDeviceRequest(string HotelUnitCode, string Code, string Label, string? Location = null);

/// <summary>Une ligne du fichier de badgeuse, telle qu'elle est lue.</summary>
public sealed record ClockingLine(string BadgeNumber, DateTimeOffset StampedAt, ClockingDirection Direction);

public sealed record ImportClockingsRequest(string DeviceCode, string Source, IReadOnlyList<ClockingLine> Lines);

/// <summary>
/// Pointeuses et badgeuses : import des passages et rapprochement avec les collaborateurs.
///
/// L'IDEMPOTENCE EST LA RAISON D'ETRE DU MODULE. Un fichier de badgeuse se reimporte sans cesse -
/// reseau coupe, operateur qui recommence, boitier qui renvoie la journee entiere. Le triplet
/// (badgeuse, badge, instant) identifie donc UN passage et un seul, garanti par un index unique
/// en base. Sans lui, chaque reimport doublerait les heures du mois, et la paie avec.
///
/// UN POINTAGE NON RATTACHE N'EST JAMAIS JETE. Badge inconnu, collaborateur inactif, mauvaise
/// unite : la ligne est conservee avec son motif. La supprimer effacerait une presence reelle
/// parce que le referentiel RH avait du retard.
///
/// LIMITE DITE : ce module N'ALIMENTE PAS la paie. Il constitue et fiabilise la matiere ; le
/// report vers les temps et absences est un lot distinct, et le pretendre ici ferait croire a un
/// exploitant que ses heures sont payees.
/// </summary>
public interface ITimeClockService
{
    Task<ApplicationResult<IReadOnlyList<TimeClockDeviceResponse>>> GetDevicesAsync(bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<TimeClockDeviceResponse>> CreateDeviceAsync(
        CreateTimeClockDeviceRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<ClockingImportResponse>>> GetImportsAsync(CancellationToken ct);

    /// <summary>
    /// Importe un lot de pointages. Rend le compte rendu de l'import : total lu, rattaches,
    /// rejetes avec motif, et doublons ecartes sans effet.
    /// </summary>
    Task<ApplicationResult<ClockingImportResponse>> ImportAsync(
        ImportClockingsRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<ClockingRecordResponse>>> GetRecordsAsync(
        DateOnly businessDate, string? deviceCode, bool onlyRejected, CancellationToken ct);

    /// <summary>
    /// Rejoue le rapprochement sur les pointages rejetes d'une journee : c'est le geste qui suit
    /// la creation du badge manquant dans le referentiel RH. Rend le nombre de lignes rattachees.
    /// </summary>
    Task<ApplicationResult<int>> ReconcileAsync(DateOnly businessDate, OperationContext actor, CancellationToken ct);
}
