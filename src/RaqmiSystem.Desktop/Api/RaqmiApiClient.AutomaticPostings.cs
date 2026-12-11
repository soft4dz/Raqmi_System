using System.Net.Http;
using RaqmiSystem.Application.Accounting;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> AccountingCall<T>(string url, string path, object? body = null, HttpMethod? method = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post),
            "/api/v1/accounting" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    private static string UnitQuery(string? unit, char separator) =>
        string.IsNullOrWhiteSpace(unit) ? string.Empty : $"{separator}hotelUnitCode={Uri.EscapeDataString(unit.Trim())}";

    public Task<IReadOnlyList<AutomaticPostingSettingsResponse>> GetAutomaticPostingSettingsAsync(string url) =>
        AccountingCall<IReadOnlyList<AutomaticPostingSettingsResponse>>(url, "/automatic/settings");

    public Task<AutomaticPostingSettingsResponse> SaveAutomaticPostingSettingsAsync(string url, SaveAutomaticPostingSettingsRequest request) =>
        AccountingCall<AutomaticPostingSettingsResponse>(url, "/automatic/settings", request, HttpMethod.Put);

    /// <summary>Pieces sans ecriture, avec ce qui les retient. N'ecrit rien.</summary>
    public Task<IReadOnlyList<PendingPostingResponse>> GetPendingPostingsAsync(string url, string? unit) =>
        AccountingCall<IReadOnlyList<PendingPostingResponse>>(url, "/automatic/pending" + UnitQuery(unit, '?'));

    public Task<IReadOnlyList<AutomaticPostingResponse>> GetAutomaticPostingsAsync(string url, DateOnly from, DateOnly to, string? unit) =>
        AccountingCall<IReadOnlyList<AutomaticPostingResponse>>(
            url, $"/automatic/postings?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}" + UnitQuery(unit, '&'));

    public Task<AutomaticPostingRunResponse> RunAutomaticPostingsAsync(string url, string? unit) =>
        AccountingCall<AutomaticPostingRunResponse>(url, "/automatic/run" + UnitQuery(unit, '?'), new { });

    public Task<BalanceSheetResponse> GetBalanceSheetAsync(string url, DateOnly asOf) =>
        AccountingCall<BalanceSheetResponse>(url, $"/statements/balance-sheet?asOf={asOf:yyyy-MM-dd}");

    public Task<IncomeStatementResponse> GetIncomeStatementAsync(string url, DateOnly? from, DateOnly to) =>
        AccountingCall<IncomeStatementResponse>(
            url, $"/statements/income-statement?to={to:yyyy-MM-dd}" + (from is DateOnly start ? $"&from={start:yyyy-MM-dd}" : string.Empty));
}
