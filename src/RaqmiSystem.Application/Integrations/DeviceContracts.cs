using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Integrations;

namespace RaqmiSystem.Application.Integrations;

public sealed record DeviceResponse(
    Guid Id,
    string Code,
    string HotelUnitCode,
    DeviceKind Kind,
    string Label,
    string? Vendor,
    string? Location,
    DeviceLink Link,
    string Endpoint,
    DeviceState State,
    DateTimeOffset? LastProbedAt,
    string? LastProbeMessage,
    DateTimeOffset? RetiredAt,
    string? RetirementReason);

public sealed record DeviceEventResponse(
    Guid Id,
    DeviceEventKind Kind,
    bool Success,
    string Message,
    DateTimeOffset OccurredAt,
    string RecordedBy);

public sealed record DeviceDetailResponse(
    DeviceResponse Device,
    IReadOnlyCollection<DeviceEventResponse> Events);

public sealed record DeclareDeviceRequest(
    string Code,
    string HotelUnitCode,
    DeviceKind Kind,
    string Label,
    string? Vendor,
    string? Location,
    DeviceLink Link,
    string Endpoint);

public sealed record AmendDeviceRequest(
    string Label,
    string? Vendor,
    string? Location,
    DeviceLink Link,
    string Endpoint);

public sealed record RecordDeviceObservationRequest(string Message, bool Success);

public sealed record RetireDeviceRequest(string Reason);

/// <summary>
/// Matériels déclarés (module 13.5).
///
/// CE SERVICE NE PILOTE AUCUN ÉQUIPEMENT. Il tient un registre, éprouve la joignabilité réseau et
/// garde la main courante des essais. Aucun pilote de serrure, aucun protocole PBX, aucun ordre
/// d'impression : voir <see cref="Device"/> pour pourquoi, et ce que cela change.
/// </summary>
public interface IDeviceService
{
    Task<IReadOnlyCollection<DeviceResponse>> ListAsync(
        string? hotelUnitCode,
        DeviceKind? kind,
        bool includeRetired,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> DeclareAsync(
        DeclareDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> AmendAsync(
        Guid id,
        AmendDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Éprouve la joignabilité. Pour un matériel <see cref="DeviceLink.Reseau"/>, c'est une vraie
    /// tentative de connexion TCP ; pour un port série ou USB, le produit ne peut rien tenter
    /// depuis le serveur et l'essai est refusé plutôt que simulé.
    /// </summary>
    Task<ApplicationResult<DeviceDetailResponse>> ProbeAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> RecordObservationAsync(
        Guid id,
        RecordDeviceObservationRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> RetireAsync(
        Guid id,
        RetireDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    Task<ApplicationResult<DeviceDetailResponse>> RestoreAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken);
}
