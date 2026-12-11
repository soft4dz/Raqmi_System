using System.Net.Http;
using RaqmiSystem.Application.Identity;

namespace RaqmiSystem.Desktop.Api;

// Module "Mon compte" (/api/v1/account/...) : ce qu'un utilisateur connecte fait a
// SON PROPRE compte, par opposition a l'administration des comptes d'autrui, qui
// vit dans RaqmiApiClient.Users.cs.
//
// Fichier de classe partielle : SendAsync, ReadResponseAsync et EnsureAuthenticated
// sont definis dans RaqmiApiClient.cs.
public sealed partial class RaqmiApiClient
{
    /// <summary>
    /// Change le mot de passe du compte connecte.
    ///
    /// La requete ne porte AUCUN identifiant de compte, et cette absence est
    /// voulue : le serveur agit sur le compte que le jeton authentifie. Le mot de
    /// passe actuel est exige malgre la session ouverte, pour qu'un poste laisse
    /// sans surveillance ne suffise pas a en verrouiller le proprietaire.
    ///
    /// Effet de bord a connaitre : le serveur revoque toutes les sessions du
    /// compte (<see cref="ChangePasswordResponse.RevokedSessionCount"/>), y compris
    /// le jeton de rafraichissement que ce client detient. La session en cours
    /// n'est pas interrompue sur-le-champ - le jeton d'acces reste valide jusqu'a
    /// son expiration - mais son renouvellement sera refuse : au plus tard a cette
    /// echeance, l'operateur verra « Votre session a expiré » et se reconnectera
    /// avec le nouveau mot de passe. C'est voulu : un mot de passe change doit
    /// finir par fermer les sessions ouvertes ailleurs, et celle-ci n'a pas de
    /// raison d'etre traitee autrement.
    /// </summary>
    public async Task<ChangePasswordResponse> ChangePasswordAsync(
        string apiBaseUrl,
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            apiBaseUrl,
            HttpMethod.Post,
            "/api/v1/account/change-password",
            request,
            includeAuthorization: true,
            cancellationToken);

        return await ReadResponseAsync<ChangePasswordResponse>(response, cancellationToken);
    }

    // ----------------------------------------------------------------- Ma securite
    //
    // Aucune de ces requetes ne nomme un compte : le serveur lit le compte ET la session dans le
    // jeton. Seul l'identifiant de la session a fermer voyage, et le serveur le cherche parmi les
    // sessions de l'appelant - celle d'un autre repond « introuvable ».

    private const string AccountSessionsPath = "/api/v1/account/sessions";

    private async Task<T> AccountCall<T>(string url, HttpMethod method, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(url, method, path, body, includeAuthorization: true, CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    /// <summary>Etat d'acces du compte et ses dernieres tentatives de connexion.</summary>
    public Task<AccountSecurityResponse> GetMySecurityAsync(string url) =>
        AccountCall<AccountSecurityResponse>(url, HttpMethod.Get, "/api/v1/account/security");

    /// <summary>Les postes connectes : une ligne par session encore renouvelable.</summary>
    public Task<IReadOnlyList<AccountSessionResponse>> GetMySessionsAsync(string url) =>
        AccountCall<IReadOnlyList<AccountSessionResponse>>(url, HttpMethod.Get, AccountSessionsPath);

    /// <summary>Deconnecte un poste : sa session ne pourra plus se renouveler.</summary>
    public Task<RevokeSessionsResponse> RevokeMySessionAsync(string url, Guid sessionId) =>
        AccountCall<RevokeSessionsResponse>(url, HttpMethod.Post, $"{AccountSessionsPath}/{sessionId}/revoke");

    /// <summary>Deconnecte tous les postes du compte sauf celui-ci.</summary>
    public Task<RevokeSessionsResponse> RevokeMyOtherSessionsAsync(string url) =>
        AccountCall<RevokeSessionsResponse>(url, HttpMethod.Post, $"{AccountSessionsPath}/revoke-others");

    // ------------------------------------------------------------- Mes preferences

    private const string AccountPreferencesPath = "/api/v1/account/preferences";

    /// <summary>Les preferences du compte, ce qui s'applique reellement et les choix permis.</summary>
    public Task<AccountPreferencesResponse> GetMyPreferencesAsync(string url) =>
        AccountCall<AccountPreferencesResponse>(url, HttpMethod.Get, AccountPreferencesPath);

    /// <summary>Remplace toutes les preferences du compte (un champ nul efface la sienne).</summary>
    public Task<AccountPreferencesResponse> UpdateMyPreferencesAsync(string url, UpdateAccountPreferencesRequest request) =>
        AccountCall<AccountPreferencesResponse>(url, HttpMethod.Put, AccountPreferencesPath, request);

    // ------------------------------------------------------------- Mes favoris

    private const string AccountFavoritesPath = "/api/v1/account/favorites";

    /// <summary>Les favoris que le compte peut ouvrir, dans son ordre.</summary>
    public Task<AccountFavoritesResponse> GetMyFavoritesAsync(string url) =>
        AccountCall<AccountFavoritesResponse>(url, HttpMethod.Get, AccountFavoritesPath);

    /// <summary>
    /// Remplace la liste ordonnee des favoris VISIBLES ; les favoris masques (droit retire) ne
    /// sont pas touches par le serveur.
    /// </summary>
    public Task<AccountFavoritesResponse> UpdateMyFavoritesAsync(string url, IReadOnlyList<string> screenIds) =>
        AccountCall<AccountFavoritesResponse>(url, HttpMethod.Put, AccountFavoritesPath, new UpdateAccountFavoritesRequest(screenIds));

    /// <summary>
    /// Ferme cote serveur la session de ce poste, puis l'oublie localement : c'est la vraie
    /// deconnexion. Sans elle, le jeton de renouvellement restait valable quatorze jours et le
    /// poste figurait encore parmi « mes postes connectes » longtemps apres avoir ete quitte.
    ///
    /// AU MIEUX : un serveur injoignable ou une session deja fermee ne doivent jamais empecher de
    /// se deconnecter. L'appel est borne a cinq secondes, son echec est ignore, et la session
    /// locale est fermee dans tous les cas.
    /// </summary>
    public async Task LogoutAsync(string url)
    {
        if (IsAuthenticated)
        {
            try
            {
                using var response = await SendAsync(
                    url,
                    HttpMethod.Post,
                    $"{AccountSessionsPath}/current/revoke",
                    null,
                    includeAuthorization: true,
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None);
            }
            catch (Exception exception) when (exception is ApiRequestFailedException
                or HttpRequestException
                or OperationCanceledException
                or InvalidOperationException
                or UriFormatException)
            {
                // Volontairement ignore : voir le resume.
            }
        }

        Logout();
    }
}
