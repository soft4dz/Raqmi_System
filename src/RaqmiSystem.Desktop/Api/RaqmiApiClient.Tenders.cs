using System.Net.Http;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Desktop.Api;

// Appels d'offres (module 12.5).
//
// LE CLIENT NE DECIDE RIEN DU SECRET DES PLIS. Les montants arrivent a null tant que la
// consultation n'a pas ete ouverte - c'est le serveur qui les retient, pas l'ecran qui les masque.
// La vue se contente de lire BidsAreReadable pour choisir entre « scelle » et un montant.
public sealed partial class RaqmiApiClient
{
    private const string TendersPath = "/api/v1/tenders";

    private async Task<T> TenderCall<T>(string url, HttpMethod method, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(url, method, TendersPath + path, body, true, CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    public Task<IReadOnlyList<TenderResponse>> GetTendersAsync(
        string url, string? hotelUnitCode, TenderStatus? status, bool includeClosed)
    {
        var query = $"?includeClosed={includeClosed.ToString().ToLowerInvariant()}";

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            query += "&hotelUnitCode=" + Uri.EscapeDataString(hotelUnitCode.Trim());
        }

        if (status is { } wanted)
        {
            query += $"&status={wanted}";
        }

        return TenderCall<IReadOnlyList<TenderResponse>>(url, HttpMethod.Get, query);
    }

    public Task<TenderDetailResponse> GetTenderAsync(string url, Guid id) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Get, $"/{id}");

    public Task<TenderDetailResponse> CreateTenderAsync(string url, CreateTenderRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, string.Empty, request);

    public Task<TenderDetailResponse> AmendTenderAsync(string url, Guid id, AmendTenderRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Put, $"/{id}", request);

    public Task<TenderDetailResponse> AddTenderLotAsync(string url, Guid id, AddTenderLotRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/lots", request);

    public Task<TenderDetailResponse> RemoveTenderLotAsync(string url, Guid id, Guid lotId) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Delete, $"/{id}/lots/{lotId}");

    public Task<TenderDetailResponse> PublishTenderAsync(string url, Guid id) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/publish");

    public Task<TenderDetailResponse> SubmitTenderBidAsync(string url, Guid id, SubmitTenderBidRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/bids", request);

    public Task<TenderDetailResponse> WithdrawTenderBidAsync(string url, Guid id, Guid bidId) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Delete, $"/{id}/bids/{bidId}");

    /// <summary>Ouvre les plis. Acte unique et date : apres lui, les montants sont lisibles.</summary>
    public Task<TenderDetailResponse> OpenTenderAsync(string url, Guid id) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/open");

    public Task<TenderDetailResponse> AwardTenderLotAsync(
        string url, Guid id, Guid lotId, AwardTenderLotRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/lots/{lotId}/award", request);

    public Task<TenderDetailResponse> DeclareTenderLotUnsuccessfulAsync(
        string url, Guid id, Guid lotId, DeclareLotUnsuccessfulRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/lots/{lotId}/unsuccessful", request);

    public Task<TenderDetailResponse> CancelTenderAsync(string url, Guid id, CancelTenderRequest request) =>
        TenderCall<TenderDetailResponse>(url, HttpMethod.Post, $"/{id}/cancel", request);
}
