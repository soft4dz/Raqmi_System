using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Desktop.Api;

// Module Pilotage (dashboard PDG) : appel du groupe /api/v1/pilotage/group-dashboard.
// Fichier de classe partielle, pour que ce chantier n'entre pas en conflit avec les
// autres modules qui alimentent le meme client API (dont le Cockpit DEC, mene en
// parallele dans son propre fichier partiel).
public sealed partial class RaqmiApiClient
{
    private const string PilotageGroupDashboardPath = "/api/v1/pilotage/group-dashboard";

    /// <summary>
    /// Charge le tableau de bord groupe sur la periode [from, to] : KPI groupe, comparaison
    /// N/N-1, tableau des unites classees par chiffre d'affaires et alertes de direction.
    /// Lecture pure - aucune ecriture derriere cet appel.
    /// </summary>
    public async Task<GroupDashboardResponse> GetGroupDashboardAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = PilotageGroupDashboardPath
            + "?from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + "&to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            path,
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<GroupDashboardResponse>(response, cancellationToken);
    }

    private const string PilotageGroupOverviewPath = "/api/v1/pilotage/group-dashboard/v2";

    /// <summary>
    /// Le tableau du PDG complet (sections, classement des unites, graphes, alertes) sur
    /// [from, to], pour tout le perimetre du compte ou une seule unite. Lecture pure.
    /// </summary>
    public async Task<GroupOverviewResponse> GetGroupOverviewAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            PilotageGroupOverviewPath + "?" + GroupOverviewQuery(from, to, hotelUnitCode),
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<GroupOverviewResponse>(response, cancellationToken);
    }

    /// <summary>Le meme tableau, restreint a une unite (fenetre de detail).</summary>
    public async Task<GroupOverviewResponse> GetGroupOverviewUnitAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        string hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            $"{PilotageGroupOverviewPath}/units/{Uri.EscapeDataString(hotelUnitCode)}?{GroupOverviewQuery(from, to, null)}",
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<GroupOverviewResponse>(response, cancellationToken);
    }

    /// <summary>
    /// L'export Excel (xlsx) ou PDF du tableau du PDG, rendu par le serveur avec les memes
    /// droits et le meme perimetre que l'ecran.
    /// </summary>
    public async Task<DownloadedDocument> DownloadGroupOverviewExportAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        DirectionalExportFormat format,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var extension = format == DirectionalExportFormat.Pdf ? "pdf" : "xlsx";

        using var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            $"{PilotageGroupOverviewPath}/export?format={extension}&{GroupOverviewQuery(from, to, hotelUnitCode)}",
            null,
            includeAuthorization: true,
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"tableau-pdg-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.{extension}";
        }

        return new DownloadedDocument(
            fileName,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            content,
            null);
    }

    private const string PilotageGroupCockpitPath = "/api/v1/pilotage/group-dashboard/v2/cockpit";

    /// <summary>
    /// Le cockpit du PDG (chiffres-cles, atterrissage, carte des unites, faits marquants,
    /// decisions, mix) pour le mois, le trimestre ou l'annee en cours a la date de reference.
    /// </summary>
    public async Task<GroupCockpitResponse> GetGroupCockpitAsync(
        string apiBaseUrl,
        CockpitPeriodKind period,
        DateOnly? reference,
        string? hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            PilotageGroupCockpitPath + "?" + GroupCockpitQuery(period, reference, hotelUnitCode),
            null,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<GroupCockpitResponse>(response, cancellationToken);
    }

    /// <summary>La note du comite (PDF d'une page) rendue par le serveur pour le meme cockpit.</summary>
    public async Task<DownloadedDocument> DownloadGroupCockpitNoteAsync(
        string apiBaseUrl,
        CockpitPeriodKind period,
        DateOnly? reference,
        string? hotelUnitCode,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        using var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Get,
            PilotageGroupCockpitPath + "/note?" + GroupCockpitQuery(period, reference, hotelUnitCode),
            null,
            includeAuthorization: true,
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = "note-comite.pdf";
        }

        return new DownloadedDocument(
            fileName,
            response.Content.Headers.ContentType?.MediaType ?? "application/pdf",
            content,
            null);
    }

    private static string GroupCockpitQuery(CockpitPeriodKind period, DateOnly? reference, string? hotelUnitCode)
    {
        var query = "period=" + period switch
        {
            CockpitPeriodKind.Quarter => "quarter",
            CockpitPeriodKind.Year => "year",
            _ => "month"
        };

        if (reference is not null)
        {
            query += "&date=" + reference.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return string.IsNullOrWhiteSpace(hotelUnitCode)
            ? query
            : query + "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode);
    }

    private static string GroupOverviewQuery(DateOnly from, DateOnly to, string? hotelUnitCode)
    {
        var query = "from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + "&to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        return string.IsNullOrWhiteSpace(hotelUnitCode)
            ? query
            : query + "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode);
    }
}
