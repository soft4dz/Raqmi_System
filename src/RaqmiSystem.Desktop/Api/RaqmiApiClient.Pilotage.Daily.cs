using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Desktop.Api;

// Documents quotidiens du pilotage (portes de Hotel Metrics) : matrice jour x unite et rapport
// J-1, rendus par le serveur avec les droits et le perimetre du compte connecte.
public sealed partial class RaqmiApiClient
{
    /// <summary>La matrice jour x unite (CA valide, encaissements) en Excel ou en PDF, sur une periode.</summary>
    public async Task<DownloadedDocument> DownloadDailyMatrixAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        DirectionalExportFormat format,
        CancellationToken cancellationToken = default)
    {
        var extension = format == DirectionalExportFormat.Pdf ? "pdf" : "xlsx";
        var query = string.Format(
            CultureInfo.InvariantCulture,
            "format={0}&from={1:yyyy-MM-dd}&to={2:yyyy-MM-dd}",
            extension,
            from.ToDateTime(TimeOnly.MinValue),
            to.ToDateTime(TimeOnly.MinValue));

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            query += "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode);
        }

        return await DownloadPilotageFileAsync(
            apiBaseUrl,
            "/api/v1/pilotage/daily-matrix/export?" + query,
            $"matrice-jour-unite-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.{extension}",
            cancellationToken);
    }

    /// <summary>Le rapport quotidien J-1 (PDF d'une page) a une date, pour une unite ou le perimetre.</summary>
    public async Task<DownloadedDocument> DownloadDailyReportAsync(
        string apiBaseUrl,
        DateOnly date,
        string? hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        var query = "date=" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            query += "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode);
        }

        return await DownloadPilotageFileAsync(
            apiBaseUrl,
            "/api/v1/pilotage/daily-report?" + query,
            $"rapport-quotidien-{date:yyyy-MM-dd}.pdf",
            cancellationToken);
    }

    private async Task<DownloadedDocument> DownloadPilotageFileAsync(
        string apiBaseUrl,
        string pathAndQuery,
        string fallbackName,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated();

        using var response = await SendAsync(apiBaseUrl, HttpMethod.Get, pathAndQuery, null, includeAuthorization: true, cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        return new DownloadedDocument(
            string.IsNullOrWhiteSpace(fileName) ? fallbackName : fileName,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            content,
            null);
    }
}
