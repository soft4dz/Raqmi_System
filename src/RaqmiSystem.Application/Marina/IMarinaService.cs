using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Marina;

namespace RaqmiSystem.Application.Marina;

public sealed record BerthResponse(
    Guid Id,
    string HotelUnitCode,
    string Code,
    string Label,
    decimal MaxLengthMeters,
    decimal MaxBeamMeters,
    decimal MaxDraftMeters,
    decimal MonthlyRate,
    bool IsActive,
    bool IsOccupied,
    string? OccupiedByVessel);

public sealed record VesselResponse(
    Guid Id,
    string HotelUnitCode,
    string Registration,
    string Name,
    string OwnerName,
    string? OwnerPhone,
    decimal LengthMeters,
    decimal BeamMeters,
    decimal DraftMeters);

public sealed record BerthAssignmentResponse(
    Guid Id,
    string HotelUnitCode,
    Guid BerthId,
    string BerthCode,
    Guid VesselId,
    string VesselRegistration,
    string VesselName,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal MonthlyRate,
    BerthAssignmentStatus Status,
    DateOnly? EndedOn,
    string? ClosureReason,
    string? Notes);

public sealed record CreateBerthRequest(
    string HotelUnitCode,
    string Code,
    string Label,
    decimal MaxLengthMeters,
    decimal MaxBeamMeters,
    decimal MaxDraftMeters,
    decimal MonthlyRate);

public sealed record CreateVesselRequest(
    string HotelUnitCode,
    string Registration,
    string Name,
    string OwnerName,
    decimal LengthMeters,
    decimal BeamMeters,
    decimal DraftMeters,
    string? OwnerPhone = null);

public sealed record CreateBerthAssignmentRequest(
    Guid BerthId,
    Guid VesselId,
    DateOnly FromDate,
    DateOnly ToDate,
    string? Notes = null);

public sealed record EndBerthAssignmentRequest(DateOnly EndedOn, string Reason);

public sealed record CancelBerthAssignmentRequest(string Reason);

/// <summary>
/// PortMaster : emplacements, bateaux et contrats d'amarrage d'un port de plaisance.
///
/// LA REGLE QUI PORTE LE MODULE N'EST PAS COMMERCIALE, ELLE EST PHYSIQUE : un bateau doit tenir
/// dans son emplacement - longueur, largeur ET tirant d'eau. Le refus vient du domaine
/// (<c>Berth.Accepts</c>) et nomme le cote qui bloque ; l'ecran ne le recalcule pas.
///
/// Le second garde est le chevauchement : deux contrats actifs sur le meme emplacement aux memes
/// dates, c'est deux bateaux a la meme place. Il est verifie au service ET garanti par un index
/// unique filtre, parce que deux saisies simultanees lisent toutes deux « libre ».
/// </summary>
public interface IMarinaService
{
    Task<ApplicationResult<IReadOnlyList<BerthResponse>>> GetBerthsAsync(bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<BerthResponse>> CreateBerthAsync(CreateBerthRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<VesselResponse>>> GetVesselsAsync(CancellationToken ct);

    Task<ApplicationResult<VesselResponse>> CreateVesselAsync(CreateVesselRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<BerthAssignmentResponse>>> GetAssignmentsAsync(bool onlyActive, CancellationToken ct);

    Task<ApplicationResult<BerthAssignmentResponse>> CreateAssignmentAsync(
        CreateBerthAssignmentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<BerthAssignmentResponse>> EndAssignmentAsync(
        Guid assignmentId, EndBerthAssignmentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<BerthAssignmentResponse>> CancelAssignmentAsync(
        Guid assignmentId, CancelBerthAssignmentRequest request, OperationContext actor, CancellationToken ct);
}
