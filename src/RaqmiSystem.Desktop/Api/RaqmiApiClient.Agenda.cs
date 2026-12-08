using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Workspace;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Mon agenda (module 1.11). Toutes les routes portent sur l'agenda du jeton : aucune ne prend un
/// autre compte en paramètre.
/// </summary>
public sealed partial class RaqmiApiClient
{
    private const string AgendaPath = "/api/v1/workspace/agenda";

    /// <summary>L'agenda du jour <paramref name="from"/> au jour <paramref name="to"/>, inclus.</summary>
    public async Task<AgendaResponse> GetAgendaAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"{AgendaPath}?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, path, null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<AgendaResponse>(response, cancellationToken);
    }

    public async Task<CalendarEventResponse> CreateCalendarEventAsync(
        string apiBaseUrl,
        CalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{AgendaPath}/events", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CalendarEventResponse>(response, cancellationToken);
    }

    public async Task<CalendarEventResponse> UpdateCalendarEventAsync(
        string apiBaseUrl,
        Guid eventId,
        CalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Put, $"{AgendaPath}/events/{eventId}", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CalendarEventResponse>(response, cancellationToken);
    }

    /// <summary>Supprime l'événement ; l'API le rend une dernière fois.</summary>
    public async Task<CalendarEventResponse> DeleteCalendarEventAsync(
        string apiBaseUrl,
        Guid eventId,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Delete, $"{AgendaPath}/events/{eventId}", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CalendarEventResponse>(response, cancellationToken);
    }

    /// <summary>Le compteur des rappels dus, relevé toutes les 60 s (décision 2).</summary>
    public async Task<AgendaReminderCountResponse> GetAgendaDueReminderCountAsync(
        string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{AgendaPath}/reminders/due-count", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<AgendaReminderCountResponse>(response, cancellationToken);
    }
}
