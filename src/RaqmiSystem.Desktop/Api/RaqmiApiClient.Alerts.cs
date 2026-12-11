using System.Net.Http;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Domain.Alerts;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Alertes et notifications : appels du groupe /api/v1/alerts.
///
/// TOUTES CES ROUTES SONT PERSONNELLES : aucune ne prend de destinataire. Le client n'a donc rien
/// a passer - le serveur sait qui appelle, et c'est la seule boite qu'il rendra.
/// </summary>
public sealed partial class RaqmiApiClient
{
    private const string AlertsPath = "/api/v1/alerts";

    public Task<AlertInboxResponse> GetAlertInboxAsync(string url, bool includeDismissed, bool includeRead) =>
        AlertCall<AlertInboxResponse>(
            url,
            $"?includeDismissed={includeDismissed.ToString().ToLowerInvariant()}"
            + $"&includeRead={includeRead.ToString().ToLowerInvariant()}");

    public Task<AlertInboxResponse> DismissAlertAsync(string url, string alertKey, DateOnly? snoozedUntil) =>
        AlertCall<AlertInboxResponse>(url, "/dismissals", new DismissAlertRequest(alertKey, snoozedUntil));

    public Task<AlertInboxResponse> RestoreAlertAsync(string url, string alertKey) =>
        AlertCall<AlertInboxResponse>(url, "/restorations", new DismissAlertRequest(alertKey));

    public Task<NotificationResponse> MarkNotificationReadAsync(string url, Guid notificationId) =>
        AlertCall<NotificationResponse>(url, $"/notifications/{notificationId}/read", new { });

    public Task<int> MarkAllNotificationsReadAsync(string url) =>
        AlertCall<int>(url, "/notifications/read-all", new { });

    public Task<IReadOnlyList<AlertPreferenceResponse>> GetAlertPreferencesAsync(string url) =>
        AlertCall<IReadOnlyList<AlertPreferenceResponse>>(url, "/preferences");

    public Task<AlertPreferenceResponse> UpdateAlertPreferenceAsync(
        string url, AlertSourceKind sourceKind, bool isEnabled, int leadDays) =>
        AlertCall<AlertPreferenceResponse>(
            url, $"/preferences/{sourceKind}", new UpdateAlertPreferenceRequest(isEnabled, leadDays));

    private async Task<T> AlertCall<T>(string url, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            body is null ? HttpMethod.Get : HttpMethod.Post,
            AlertsPath + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }
}
