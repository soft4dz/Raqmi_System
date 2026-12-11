using System.Net.Http;
using RaqmiSystem.Application.Integrations;
using RaqmiSystem.Domain.Integrations;

namespace RaqmiSystem.Desktop.Api;

// Materiels declares (module 13.5). Registre, essais de joignabilite, main courante - aucun pilote.
public sealed partial class RaqmiApiClient
{
    private const string DevicesPath = "/api/v1/devices";

    private async Task<T> DeviceCall<T>(string url, HttpMethod method, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(url, method, DevicesPath + path, body, true, CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<DeviceResponse>> GetDevicesAsync(
        string url, string? hotelUnitCode, DeviceKind? kind, bool includeRetired)
    {
        var query = $"?includeRetired={includeRetired.ToString().ToLowerInvariant()}";

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            query += "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode.Trim());
        }

        if (kind is { } wanted)
        {
            query += $"&kind={wanted}";
        }

        return DeviceCall<IReadOnlyList<DeviceResponse>>(url, HttpMethod.Get, query);
    }

    public Task<DeviceDetailResponse> GetDeviceAsync(string url, Guid id) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Get, $"/{id}");

    public Task<DeviceDetailResponse> DeclareDeviceAsync(string url, DeclareDeviceRequest request) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Post, string.Empty, request);

    public Task<DeviceDetailResponse> AmendDeviceAsync(string url, Guid id, AmendDeviceRequest request) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Put, $"/{id}", request);

    /// <summary>
    /// Vraie tentative de connexion TCP, cote SERVEUR. Un materiel en liaison serie ou USB est
    /// branche sur le poste : le serveur ne peut pas l'atteindre et l'essai est refuse, pas simule.
    /// </summary>
    public Task<DeviceDetailResponse> ProbeDeviceAsync(string url, Guid id) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Post, $"/{id}/probe");

    public Task<DeviceDetailResponse> RecordDeviceObservationAsync(
        string url, Guid id, RecordDeviceObservationRequest request) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Post, $"/{id}/observations", request);

    public Task<DeviceDetailResponse> RetireDeviceAsync(string url, Guid id, RetireDeviceRequest request) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Post, $"/{id}/retire", request);

    public Task<DeviceDetailResponse> RestoreDeviceAsync(string url, Guid id) =>
        DeviceCall<DeviceDetailResponse>(url, HttpMethod.Post, $"/{id}/restore");
}
