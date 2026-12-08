using System.Globalization;
using System.Net.Http;
using RaqmiSystem.Application.Treasury;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Sessions de caisse (P1-13) : caisses, ouverture, cloture avec comptage, validation et etat
/// de caisse. La session « courante » est celle du compte connecte : aucune route ne prend un
/// autre caissier en parametre.
/// </summary>
public sealed partial class RaqmiApiClient
{
    private const string CashRegistersPath = "/api/v1/treasury/cash-registers";
    private const string CashSessionsPath = "/api/v1/treasury/cash-sessions";

    public async Task<IReadOnlyList<CashRegisterResponse>> GetCashRegistersAsync(
        string apiBaseUrl,
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = includeInactive ? $"{CashRegistersPath}?includeInactive=true" : CashRegistersPath;
        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, path, null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<IReadOnlyList<CashRegisterResponse>>(response, cancellationToken);
    }

    public async Task<CashRegisterResponse> CreateCashRegisterAsync(
        string apiBaseUrl,
        CreateCashRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, CashRegistersPath, request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashRegisterResponse>(response, cancellationToken);
    }

    public async Task<CashRegisterResponse> UpdateCashRegisterAsync(
        string apiBaseUrl,
        Guid id,
        UpdateCashRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Put, $"{CashRegistersPath}/{id}", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashRegisterResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<CashSessionResponse>> GetCashSessionsAsync(
        string apiBaseUrl,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var path = string.Create(CultureInfo.InvariantCulture, $"{CashSessionsPath}?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, path, null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<IReadOnlyList<CashSessionResponse>>(response, cancellationToken);
    }

    /// <summary>Ma session ouverte, ou null : ne pas avoir de caisse ouverte est un etat normal.</summary>
    public async Task<CashSessionDetailResponse?> GetCurrentCashSessionAsync(
        string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{CashSessionsPath}/current", null, includeAuthorization: true, cancellationToken);

        return await ReadOptionalResponseAsync<CashSessionDetailResponse>(response, cancellationToken);
    }

    public async Task<CashSessionDetailResponse> GetCashSessionAsync(
        string apiBaseUrl,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Get, $"{CashSessionsPath}/{id}", null, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashSessionDetailResponse>(response, cancellationToken);
    }

    public async Task<CashSessionDetailResponse> OpenCashSessionAsync(
        string apiBaseUrl,
        OpenCashSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, CashSessionsPath, request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashSessionDetailResponse>(response, cancellationToken);
    }

    public async Task<CashSessionDetailResponse> CloseCashSessionAsync(
        string apiBaseUrl,
        Guid id,
        CloseCashSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{CashSessionsPath}/{id}/close", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashSessionDetailResponse>(response, cancellationToken);
    }

    public async Task<CashSessionDetailResponse> ValidateCashSessionAsync(
        string apiBaseUrl,
        Guid id,
        ValidateCashSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(apiBaseUrl, HttpMethod.Post, $"{CashSessionsPath}/{id}/validate", request, includeAuthorization: true, cancellationToken);

        return await ReadResponseAsync<CashSessionDetailResponse>(response, cancellationToken);
    }
}
