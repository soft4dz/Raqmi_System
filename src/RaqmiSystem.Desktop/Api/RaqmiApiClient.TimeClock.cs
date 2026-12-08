using System.Net.Http;
using RaqmiSystem.Application.TimeClock;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> TimeClockCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            "/api/v1/timeclock/" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<TimeClockDeviceResponse>> GetTimeClockDevicesAsync(string url, bool includeInactive) =>
        TimeClockCall<IReadOnlyList<TimeClockDeviceResponse>>(
            url, $"devices?includeInactive={includeInactive.ToString().ToLowerInvariant()}");

    public Task<TimeClockDeviceResponse> CreateTimeClockDeviceAsync(string url, CreateTimeClockDeviceRequest request) =>
        TimeClockCall<TimeClockDeviceResponse>(url, "devices", request);

    public Task<IReadOnlyList<ClockingImportResponse>> GetClockingImportsAsync(string url) =>
        TimeClockCall<IReadOnlyList<ClockingImportResponse>>(url, "imports");

    public Task<ClockingImportResponse> ImportClockingsAsync(string url, ImportClockingsRequest request) =>
        TimeClockCall<ClockingImportResponse>(url, "imports", request);

    public Task<IReadOnlyList<ClockingRecordResponse>> GetClockingRecordsAsync(
        string url, DateOnly businessDate, string? deviceCode, bool onlyRejected) =>
        TimeClockCall<IReadOnlyList<ClockingRecordResponse>>(
            url,
            $"records?businessDate={businessDate:yyyy-MM-dd}"
            + (string.IsNullOrWhiteSpace(deviceCode) ? string.Empty : $"&deviceCode={Uri.EscapeDataString(deviceCode)}")
            + $"&onlyRejected={onlyRejected.ToString().ToLowerInvariant()}");

    public Task<int> ReconcileClockingsAsync(string url, DateOnly businessDate) =>
        TimeClockCall<int>(url, $"records/{businessDate:yyyy-MM-dd}/reconcile", new { });
}
