using System.Net.Http;
using RaqmiSystem.Application.Pos;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> PosCall<T>(string url, string path, object? body = null, HttpMethod? method = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post),
            "/api/v1/pos/" + path,
            body,
            true,
            CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<PosOutletResponse>> GetPosOutletsAsync(string url) =>
        PosCall<IReadOnlyList<PosOutletResponse>>(url, "outlets");

    public Task<PosOutletResponse> CreatePosOutletAsync(string url, CreatePosOutletRequest request) =>
        PosCall<PosOutletResponse>(url, "outlets", request);

    public Task<IReadOnlyList<PosTableResponse>> GetPosTablesAsync(string url, Guid outlet) =>
        PosCall<IReadOnlyList<PosTableResponse>>(url, $"outlets/{outlet}/tables");

    public Task<PosTableResponse> SavePosTableAsync(string url, Guid outlet, UpsertPosTableRequest request) =>
        PosCall<PosTableResponse>(url, $"outlets/{outlet}/tables", request, HttpMethod.Put);

    public Task<IReadOnlyList<PosProductResponse>> GetPosProductsAsync(string url, Guid outlet) =>
        PosCall<IReadOnlyList<PosProductResponse>>(url, $"outlets/{outlet}/products");

    public Task<PosProductResponse> CreatePosProductAsync(string url, Guid outlet, CreatePosProductRequest request) =>
        PosCall<PosProductResponse>(url, $"outlets/{outlet}/products", request);

    public Task<IReadOnlyList<PosOrderResponse>> GetPosOrdersAsync(string url, Guid outlet) =>
        PosCall<IReadOnlyList<PosOrderResponse>>(url, $"outlets/{outlet}/orders");

    public Task<PosOrderResponse> OpenPosOrderAsync(string url, Guid outlet, OpenPosOrderRequest request) =>
        PosCall<PosOrderResponse>(url, $"outlets/{outlet}/orders", request);

    public Task<PosOrderResponse> AddPosLineAsync(string url, Guid order, AddPosLineRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/lines", request);

    public Task<PosOrderResponse> SendPosLinesAsync(string url, Guid order, ServePosOrderRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/send", request);

    public Task<PosOrderResponse> AdvancePosLineAsync(string url, Guid order, Guid line, PosLineTransitionRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/lines/{line}/status", request);

    public Task<PosOrderResponse> ServePosOrderAsync(string url, Guid order, ServePosOrderRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/serve", request);

    public Task<PosOrderResponse> SettlePosOrderAsync(string url, Guid order, SettlePosOrderRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/settle", request);

    public Task<PosOrderResponse> CancelPosOrderAsync(string url, Guid order, CancelPosOrderRequest request) =>
        PosCall<PosOrderResponse>(url, $"orders/{order}/cancel", request);

    /// <summary>
    /// La session de caisse ouverte, ou null quand la caisse est fermee : c'est un etat normal,
    /// pas une erreur, et l'ecran doit pouvoir l'afficher tel quel.
    /// </summary>
    public async Task<PosCashSessionResponse?> GetPosOpenSessionAsync(string url, Guid outlet)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url,
            HttpMethod.Get,
            $"/api/v1/pos/outlets/{outlet}/cash-session",
            null,
            true,
            CancellationToken.None);

        return await ReadOptionalResponseAsync<PosCashSessionResponse>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<PosCashSessionResponse>> GetPosSessionHistoryAsync(string url, Guid outlet) =>
        PosCall<IReadOnlyList<PosCashSessionResponse>>(url, $"outlets/{outlet}/cash-sessions");

    public Task<PosCashSessionResponse> OpenPosCashSessionAsync(string url, Guid outlet, OpenPosCashSessionRequest request) =>
        PosCall<PosCashSessionResponse>(url, $"outlets/{outlet}/cash-session", request);

    public Task<PosCashSessionResponse> ClosePosCashSessionAsync(string url, Guid outlet, ClosePosCashSessionRequest request) =>
        PosCall<PosCashSessionResponse>(url, $"outlets/{outlet}/cash-session/close", request);
}
