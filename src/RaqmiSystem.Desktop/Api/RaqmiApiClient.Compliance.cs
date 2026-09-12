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

    public Task<IReadOnlyList<NationalityFrequencyRow>> GetNationalityFrequencyAsync(
        string url, DateOnly from, DateOnly to) =>
        ComplianceCall<IReadOnlyList<NationalityFrequencyRow>>(
            url, $"/frequency/nationalities?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
}
