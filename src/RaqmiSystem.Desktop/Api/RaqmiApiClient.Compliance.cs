using System.Net.Http;
using RaqmiSystem.Application.Compliance;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> ComplianceCall<T>(string url, string path, object? body = null, HttpMethod? method = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post),
            "/api/v1/compliance" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<ReservationRegisterStatus>> GetRegisterStatusAsync(
        string url, string unit, DateOnly businessDate, bool onlyIncomplete) =>
        ComplianceCall<IReadOnlyList<ReservationRegisterStatus>>(
            url,
            $"/register/{Uri.EscapeDataString(unit)}/{businessDate:yyyy-MM-dd}"
            + $"?onlyIncomplete={onlyIncomplete.ToString().ToLowerInvariant()}");

    public Task<IReadOnlyList<PoliceRecordResponse>> GetPoliceRecordsAsync(string url, Guid reservationId) =>
        ComplianceCall<IReadOnlyList<PoliceRecordResponse>>(url, $"/reservations/{reservationId}/records");

    public Task<PoliceRecordResponse> CreatePoliceRecordAsync(string url, CreatePoliceRecordRequest request) =>
        ComplianceCall<PoliceRecordResponse>(url, "/records", request);

    public Task<PoliceRecordResponse> AmendPoliceRecordAsync(string url, Guid id, AmendPoliceRecordRequest request) =>
        ComplianceCall<PoliceRecordResponse>(url, $"/records/{id}", request, HttpMethod.Put);

    public Task<PoliceRecordResponse> CancelPoliceRecordAsync(string url, Guid id, CancelPoliceRecordRequest request) =>
        ComplianceCall<PoliceRecordResponse>(url, $"/records/{id}/cancellation", request);

    public Task<IReadOnlyList<TouristTaxTariffResponse>> GetTouristTaxTariffsAsync(string url, bool includeInactive) =>
        ComplianceCall<IReadOnlyList<TouristTaxTariffResponse>>(
            url, $"/tourist-tax/tariffs?includeInactive={includeInactive.ToString().ToLowerInvariant()}");

    public Task<TouristTaxTariffResponse> CreateTouristTaxTariffAsync(
        string url, CreateTouristTaxTariffRequest request) =>
        ComplianceCall<TouristTaxTariffResponse>(url, "/tourist-tax/tariffs", request);

    public Task<TouristTaxAssessmentResponse> AssessTouristTaxAsync(string url, Guid reservationId) =>
        ComplianceCall<TouristTaxAssessmentResponse>(url, $"/tourist-tax/reservations/{reservationId}", new { });

    public Task<IReadOnlyList<TouristTaxAssessmentResponse>> GetTouristTaxAssessmentsAsync(
        string url, DateOnly from, DateOnly to) =>
        ComplianceCall<IReadOnlyList<TouristTaxAssessmentResponse>>(
            url, $"/tourist-tax/assessments?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    public Task<TouristTaxTariffResponse> CreateLegalTouristTaxTariffAsync(
        string url, CreateLegalTouristTaxTariffRequest request) =>
        ComplianceCall<TouristTaxTariffResponse>(url, "/tourist-tax/tariffs/legal", request);

    public Task<TouristTaxDeclarationResponse> GetTouristTaxDeclarationAsync(
        string url, DateOnly from, DateOnly to, string? unit) =>
        ComplianceCall<TouristTaxDeclarationResponse>(
            url, $"/tourist-tax/declaration?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{UnitQuery(unit)}");

    public Task<DownloadedDocument> DownloadTouristTaxDeclarationAsync(
        string url, DateOnly from, DateOnly to, string? unit) =>
        ComplianceDownload(
            url, $"/tourist-tax/declaration/export?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{UnitQuery(unit)}",
            "taxe-sejour.csv");

    /// <summary>La fiche individuelle de police, en PDF. Sortie tracee par le serveur.</summary>
    public Task<DownloadedDocument> DownloadPoliceFormAsync(string url, Guid recordId) =>
        ComplianceDownload(url, $"/records/{recordId}/form", "fiche-police.pdf");

    /// <summary>Le registre des voyageurs arrives un jour donne, en PDF ou en CSV.</summary>
    public Task<DownloadedDocument> DownloadDailyRegisterAsync(string url, string unit, DateOnly day, bool csv) =>
        ComplianceDownload(
            url,
            $"/register/{Uri.EscapeDataString(unit)}/{day:yyyy-MM-dd}/export?format={(csv ? "csv" : "pdf")}",
            csv ? "registre-voyageurs.csv" : "registre-voyageurs.pdf");

    private static string UnitQuery(string? unit) =>
        string.IsNullOrWhiteSpace(unit) ? string.Empty : "&hotelUnitCode=" + Uri.EscapeDataString(unit.Trim());

    private async Task<DownloadedDocument> ComplianceDownload(string url, string path, string fallbackName)
    {
        EnsureAuthenticated();

        using var response = await SendAsync(
            url, HttpMethod.Get, "/api/v1/compliance" + path, null, true, CancellationToken.None);

        var content = await response.Content.ReadAsByteArrayAsync(CancellationToken.None);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');

        return new DownloadedDocument(
            string.IsNullOrWhiteSpace(fileName) ? fallbackName : fileName,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            content,
            null);
    }

    public Task<IReadOnlyList<NationalityFrequencyRow>> GetNationalityFrequencyAsync(
        string url, DateOnly from, DateOnly to) =>
        ComplianceCall<IReadOnlyList<NationalityFrequencyRow>>(
            url, $"/frequency/nationalities?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
}
