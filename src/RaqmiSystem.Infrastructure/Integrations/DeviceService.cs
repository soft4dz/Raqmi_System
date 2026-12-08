using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Integrations;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Integrations;
using RaqmiSystem.Infrastructure.Persistence;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace RaqmiSystem.Infrastructure.Integrations;

/// <summary>
/// Serveur du module 13.5. Registre, essais de joignabilité, main courante — aucun pilote.
/// </summary>
public sealed class DeviceService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter) : IDeviceService
{
    private const string AuditEntityName = "integration.devices";

    /// <summary>
    /// Au-delà, on ne saura pas dire si le matériel est lent ou absent — et l'exploitant qui teste
    /// attend devant son écran. Trois secondes suffisent sur un réseau d'hôtel ; un équipement qui
    /// met plus longtemps à accepter une connexion est de toute façon inutilisable au comptoir.
    /// </summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private const string CodeTakenRefused =
        "Un matériel porte déjà ce code dans cette unité. Le code est ce qui le désigne dans la main "
        + "courante : choisissez-en un autre.";

    public async Task<IReadOnlyCollection<DeviceResponse>> ListAsync(
        string? hotelUnitCode,
        DeviceKind? kind,
        bool includeRetired,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Devices.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            var code = hotelUnitCode.Trim().ToUpperInvariant();
            query = query.Where(device => device.HotelUnitCode == code);
        }

        if (kind is { } wanted)
        {
            query = query.Where(device => device.Kind == wanted);
        }

        if (!includeRetired)
        {
            query = query.Where(device => device.State != DeviceState.Retire);
        }

        var rows = await query
            .OrderBy(device => device.HotelUnitCode)
            .ThenBy(device => device.Kind)
            .ThenBy(device => device.Code)
            .ToArrayAsync(cancellationToken);

        return rows.Select(Map).ToArray();
    }

    public async Task<ApplicationResult<DeviceDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await dbContext.Devices.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return device is null
            ? ApplicationResult<DeviceDetailResponse>.NotFound("Matériel introuvable.")
            : ApplicationResult<DeviceDetailResponse>.Success(await ProjectAsync(device, cancellationToken));
    }

    public async Task<ApplicationResult<DeviceDetailResponse>> DeclareAsync(
        DeclareDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var unit = (request.HotelUnitCode ?? string.Empty).Trim().ToUpperInvariant();

        if (await dbContext.Devices.AnyAsync(
                device => device.Code == code && device.HotelUnitCode == unit, cancellationToken))
        {
            return ApplicationResult<DeviceDetailResponse>.Conflict(CodeTakenRefused);
        }

        Device declared;
        var now = DateTimeOffset.UtcNow;

        try
        {
            declared = new Device(
                request.Code ?? string.Empty,
                request.HotelUnitCode ?? string.Empty,
                request.Kind,
                request.Label ?? string.Empty,
                request.Vendor,
                request.Location,
                request.Link,
                request.Endpoint ?? string.Empty,
                now,
                context.UserName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<DeviceDetailResponse>.Validation(exception.Message);
        }

        dbContext.Devices.Add(declared);
        dbContext.DeviceEvents.Add(new DeviceEvent(
            declared.Id,
            DeviceEventKind.Declaration,
            success: true,
            $"Déclaré : {declared.Label} ({declared.Kind}) sur {declared.Endpoint}.",
            now,
            context.UserName));

        return await SaveAsync(declared, context, "device.declared",
            new { declared.Code, declared.HotelUnitCode, Kind = declared.Kind.ToString(), declared.Endpoint },
            cancellationToken);
    }

    public Task<ApplicationResult<DeviceDetailResponse>> AmendAsync(
        Guid id,
        AmendDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateAsync(
            id,
            (device, now) => device.Amend(
                request.Label, request.Vendor, request.Location, request.Link, request.Endpoint, now, context.UserName),
            context,
            "device.amended",
            device => new { device.Code, device.Label, device.Endpoint },
            cancellationToken);

    /// <summary>
    /// Éprouve la joignabilité. UN ESSAI RÉSEAU EST UNE VRAIE CONNEXION TCP — pas un ping, qui
    /// répondrait pour un hôte allumé dont le service est mort. Ce qui intéresse l'exploitant,
    /// c'est « est-ce que ça accepte une connexion », et c'est exactement ce qu'on teste.
    ///
    /// Un port série ou USB est branché sur le POSTE, pas sur le serveur : celui-ci n'a aucun moyen
    /// de l'atteindre. L'essai est donc REFUSÉ plutôt que simulé — un « joignable » inventé sur un
    /// COM3 qu'on n'a pas ouvert serait pire que pas d'essai du tout.
    /// </summary>
    public async Task<ApplicationResult<DeviceDetailResponse>> ProbeAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var device = await dbContext.Devices.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (device is null)
        {
            return ApplicationResult<DeviceDetailResponse>.NotFound("Matériel introuvable.");
        }

        if (device.Link is not DeviceLink.Reseau)
        {
            return ApplicationResult<DeviceDetailResponse>.Validation(
                $"Un matériel en liaison {device.Link} est branché sur le poste, pas sur le serveur : celui-ci ne "
                + "peut pas l'atteindre. Constatez-le sur place et enregistrez une observation.");
        }

        var (reachable, message) = await TryReachAsync(device.Endpoint, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        device.RecordProbe(reachable, message, now, context.UserName);
        dbContext.DeviceEvents.Add(new DeviceEvent(
            device.Id, DeviceEventKind.Essai, reachable, message, now, context.UserName));

        return await SaveAsync(device, context, "device.probed",
            new { device.Code, device.Endpoint, Reachable = reachable, Message = message },
            cancellationToken);
    }

    public Task<ApplicationResult<DeviceDetailResponse>> RecordObservationAsync(
        Guid id,
        RecordDeviceObservationRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateAsync(
            id,
            (device, now) => dbContext.DeviceEvents.Add(new DeviceEvent(
                device.Id, DeviceEventKind.Observation, request.Success, request.Message, now, context.UserName)),
            context,
            "device.observed",
            device => new { device.Code, request.Success },
            cancellationToken);

    public Task<ApplicationResult<DeviceDetailResponse>> RetireAsync(
        Guid id,
        RetireDeviceRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateAsync(
            id,
            (device, now) =>
            {
                device.Retire(request.Reason, now, context.UserName);
                dbContext.DeviceEvents.Add(new DeviceEvent(
                    device.Id, DeviceEventKind.Service, success: true,
                    $"Retiré du service : {request.Reason}", now, context.UserName));
            },
            context,
            "device.retired",
            device => new { device.Code, device.RetirementReason },
            cancellationToken);

    public Task<ApplicationResult<DeviceDetailResponse>> RestoreAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateAsync(
            id,
            (device, now) =>
            {
                device.Restore(now, context.UserName);
                dbContext.DeviceEvents.Add(new DeviceEvent(
                    device.Id, DeviceEventKind.Service, success: true, "Remis en service.", now, context.UserName));
            },
            context,
            "device.restored",
            device => new { device.Code },
            cancellationToken);

    // ------------------------------------------------------------------ outils

    private static async Task<(bool Reachable, string Message)> TryReachAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        var separator = endpoint.LastIndexOf(':');
        var host = endpoint[..separator];
        var port = int.Parse(endpoint[(separator + 1)..]);

        var clock = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ProbeTimeout);

            await client.ConnectAsync(host, port, timeout.Token);

            return (true, $"Connexion acceptée par {endpoint} en {clock.ElapsedMilliseconds} ms.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (false, $"{endpoint} n'a pas répondu en {ProbeTimeout.TotalSeconds:N0} s.");
        }
        catch (SocketException exception)
        {
            return (false, $"{endpoint} : {exception.SocketErrorCode}.");
        }
    }

    private static DeviceResponse Map(Device device) => new(
        device.Id,
        device.Code,
        device.HotelUnitCode,
        device.Kind,
        device.Label,
        device.Vendor,
        device.Location,
        device.Link,
        device.Endpoint,
        device.State,
        device.LastProbedAt,
        device.LastProbeMessage,
        device.RetiredAt,
        device.RetirementReason);

    private async Task<DeviceDetailResponse> ProjectAsync(Device device, CancellationToken cancellationToken)
    {
        // La main courante est BORNEE a ses 100 dernieres lignes : un materiel eprouve chaque matin
        // pendant deux ans en porte 700, et l'ecran n'en lit jamais la fin. Le journal d'audit
        // garde tout, lui.
        var events = await dbContext.DeviceEvents
            .AsNoTracking()
            .Where(entry => entry.DeviceId == device.Id)
            .OrderByDescending(entry => entry.OccurredAt)
            .Take(100)
            .ToArrayAsync(cancellationToken);

        return new DeviceDetailResponse(
            Map(device),
            events.Select(entry => new DeviceEventResponse(
                entry.Id, entry.Kind, entry.Success, entry.Message, entry.OccurredAt, entry.RecordedBy)).ToArray());
    }

    private async Task<ApplicationResult<DeviceDetailResponse>> MutateAsync(
        Guid id,
        Action<Device, DateTimeOffset> mutate,
        OperationContext context,
        string action,
        Func<Device, object> details,
        CancellationToken cancellationToken)
    {
        var device = await dbContext.Devices.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (device is null)
        {
            return ApplicationResult<DeviceDetailResponse>.NotFound("Matériel introuvable.");
        }

        try
        {
            mutate(device, DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<DeviceDetailResponse>.Validation(exception.Message);
        }

        return await SaveAsync(device, context, action, details(device), cancellationToken);
    }

    private async Task<ApplicationResult<DeviceDetailResponse>> SaveAsync(
        Device device,
        OperationContext context,
        string action,
        object details,
        CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<DeviceDetailResponse>.Conflict(CodeTakenRefused);
        }

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                AuditEntityName,
                device.Id.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);

        return ApplicationResult<DeviceDetailResponse>.Success(await ProjectAsync(device, cancellationToken));
    }
}
