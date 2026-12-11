using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Desktop.Api;

// Tableau de bord directionnel (module 24) : appels du groupe /api/v1/pilotage/directional-dashboard.
// Fichier de classe partielle, comme le PDG et le cockpit DEC.
public sealed partial class RaqmiApiClient
{
    private const string DirectionalDashboardPath = "/api/v1/pilotage/directional-dashboard";

    /// <summary>
    /// Tuiles, alertes, unites et series du tableau directionnel a une date, sur la periode
    /// choisie (jour, mois a date, annee a date), pour une unite ou tout le perimetre du compte.
    /// </summary>
    public async Task<DirectionalDashboardResponse> GetDirectionalDashboardAsync(
        string apiBaseUrl,
        DateOnly date,
        DirectionalPeriod period,
        string? hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            DirectionalDashboardPath + "?" + DirectionalQuery(date, period, hotelUnitCode),
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<DirectionalDashboardResponse>(response, cancellationToken);
    }

    /// <summary>Le detail d'une unite a une date : recette par categorie, indicateurs, 30 jours.</summary>
    public async Task<DirectionalUnitDetailResponse> GetDirectionalUnitDetailAsync(
        string apiBaseUrl,
        DateOnly date,
        string hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            $"{DirectionalDashboardPath}/units/{Uri.EscapeDataString(hotelUnitCode)}?date={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<DirectionalUnitDetailResponse>(response, cancellationToken);
    }

    /// <summary>
    /// L'export Excel (xlsx) ou PDF du tableau, rendu par le serveur avec les memes droits et le
    /// meme perimetre que l'ecran.
    /// </summary>
    public async Task<DownloadedDocument> DownloadDirectionalDashboardExportAsync(
        string apiBaseUrl,
        DateOnly date,
        DirectionalPeriod period,
        string? hotelUnitCode,
        DirectionalExportFormat format,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var extension = format == DirectionalExportFormat.Pdf ? "pdf" : "xlsx";

        using var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            $"{DirectionalDashboardPath}/export?format={extension}&{DirectionalQuery(date, period, hotelUnitCode)}",
            null,
            includeAuthorization: true,
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"tableau-directionnel-{date:yyyy-MM-dd}.{extension}";
        }

        return new DownloadedDocument(
            fileName,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            content,
            null);
    }

    private static string DirectionalQuery(DateOnly date, DirectionalPeriod period, string? hotelUnitCode)
    {
        var query = "date=" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + "&period=" + DirectionalWindows.ToQueryValue(period);

        return string.IsNullOrWhiteSpace(hotelUnitCode)
            ? query
            : query + "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode);
    }
}
