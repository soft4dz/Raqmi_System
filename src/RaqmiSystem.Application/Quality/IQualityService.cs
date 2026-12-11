using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Application.Quality;

public sealed record ComplaintResponse(
    Guid Id,
    string Reference,
    string HotelUnitCode,
    string Title,
    string Description,
    ComplaintSource Source,
    ComplaintCategory Category,
    ComplaintStatus Status,
    string? CustomerCode,
    Guid? ReservationId,
    string? ReservationNumber,
    DateTimeOffset ReceivedAt,
    string ReceivedBy,
    string? Assignee,
    DateTimeOffset? AssignedAt,
    DateTimeOffset? FirstRespondedAt,
    string? FirstResponseBy,
    string? FirstResponseNote,
    DateTimeOffset? ResolvedAt,
    string? ResolvedBy,
    string? Resolution,
    ComplaintRootCause? RootCause,
    string? RootCauseNote,
    decimal? GestureAmount,
    string? GestureNote,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    string? ClosureNote,
    string? AnomalyReference,
    bool IsAwaitingFirstResponse,
    double HoursToFirstResponse,
    double HoursToResolution);

public sealed record CreateComplaintRequest(
    string HotelUnitCode,
    string Title,
    string Description,
    ComplaintSource Source,
    ComplaintCategory Category,
    string? CustomerCode = null,
    // LE SEJOUR SE DESIGNE PAR SON NUMERO, pas par son identifiant technique. C'est ce qu'un
    // receptionniste a sous les yeux ; exiger un Guid l'obligerait a passer par un selecteur, donc
    // par une route du registre des voyageurs qu'il n'a pas forcement le droit de lire.
    string? ReservationNumber = null);

public sealed record AssignComplaintRequest(string Assignee);

public sealed record RespondComplaintRequest(string Note);

public sealed record ResolveComplaintRequest(
    string Resolution,
    ComplaintRootCause RootCause,
    string? RootCauseNote = null,
    decimal? GestureAmount = null,
    string? GestureNote = null);

public sealed record CloseComplaintRequest(string Note);

public sealed record DismissComplaintRequest(string Reason);

/// <summary>Ce qu'il faut pour ouvrir l'anomalie : le reste est repris de la reclamation.</summary>
public sealed record OpenComplaintAnomalyRequest(
    Domain.Anomalies.AnomalySeverity Severity,
    string? Location = null,
    DateOnly? DueOn = null);

// LES LIGNES D'ANALYSE PORTENT L'ENUMERATION, PAS UN LIBELLE. Rendre « Défaut d'équipement »
// depuis le serveur obligerait a tenir une seconde table de libelles francais a cote de
// ModuleEnumLabels (Desktop), et les deux divergeraient au premier ajout. Deux types plutot qu'un
// type generique a cle textuelle, pour la meme raison : le convertisseur d'affichage existant
// travaille sur des enumerations.

/// <summary>Ce que pese un SUJET de reclamation sur la periode.</summary>
public sealed record ComplaintCategoryLine(ComplaintCategory Category, int Count, decimal GestureTotal);

/// <summary>Ce que pese une CAUSE sur la periode. La ligne qui dit quoi corriger.</summary>
public sealed record ComplaintCauseLine(ComplaintRootCause RootCause, int Count, decimal GestureTotal);

/// <summary>
/// L'analyse de la periode.
///
/// LES MOYENNES NE PORTENT QUE SUR CE QUI A ETE FAIT. Une reclamation encore sans reponse n'entre
/// pas dans le delai moyen de premiere reponse - on ne connait pas encore son delai. C'est
/// exactement pour cela que <see cref="AwaitingFirstResponse"/> est rendu A COTE des moyennes et
/// non ailleurs : « 2 h de delai moyen » a cote de « 5 sans reponse » se lit correctement, seul il
/// mentirait par omission.
/// </summary>
public sealed record ComplaintStatisticsResponse(
    DateOnly From,
    DateOnly To,
    int Received,
    int Open,
    int AwaitingFirstResponse,
    int Resolved,
    int Closed,
    int Dismissed,
    double? AverageHoursToFirstResponse,
    double? AverageHoursToResolution,
    decimal GestureTotal,
    IReadOnlyList<ComplaintCategoryLine> ByCategory,
    IReadOnlyList<ComplaintCauseLine> ByRootCause);

/// <summary>
/// Qualite et reclamations clients (module 18).
///
/// DEUX HORLOGES. Le module mesure le delai de PREMIERE REPONSE separement du delai de RESOLUTION,
/// parce que ce sont deux promesses differentes faites au client et que la seconde masque la
/// premiere. « En attente de premiere reponse » est l'etat que l'ecran met en avant.
///
/// LA CAUSE EST OBLIGATOIRE POUR TRAITER. Sans elle, le registre est une boite de reception : on
/// traite cent fois le meme incident sans voir qu'il est le meme. C'est ce qui separe ce module du
/// journal des anomalies (22.6), qui enregistre un FAIT ; ici on enregistre ce qu'un CLIENT en a
/// subi, et pourquoi c'est arrive.
///
/// IL NE REMPLACE PAS LE JOURNAL DES ANOMALIES, IL L'ALIMENTE. Une reclamation qui revele un
/// defaut ouvre une anomalie - <see cref="OpenAnomalyAsync"/> - au lieu d'ouvrir un second
/// registre de choses a reparer.
/// </summary>
public interface IQualityService
{
    Task<ApplicationResult<IReadOnlyList<ComplaintResponse>>> GetAsync(
        bool includeClosed, ComplaintCategory? category, CancellationToken ct);

    Task<ApplicationResult<ComplaintStatisticsResponse>> GetStatisticsAsync(
        DateOnly from, DateOnly to, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> CreateAsync(
        CreateComplaintRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> AssignAsync(
        Guid complaintId, AssignComplaintRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> RespondAsync(
        Guid complaintId, RespondComplaintRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> ResolveAsync(
        Guid complaintId, ResolveComplaintRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> CloseAsync(
        Guid complaintId, CloseComplaintRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplaintResponse>> DismissAsync(
        Guid complaintId, DismissComplaintRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>
    /// Ouvre une anomalie dans le registre 22.6 depuis cette reclamation, et l'y rattache. Une
    /// seule par reclamation.
    /// </summary>
    Task<ApplicationResult<ComplaintResponse>> OpenAnomalyAsync(
        Guid complaintId, OpenComplaintAnomalyRequest request, OperationContext actor, CancellationToken ct);
}
