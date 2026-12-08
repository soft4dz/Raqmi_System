using System.Net.Http;
using RaqmiSystem.Application.Identity;

namespace RaqmiSystem.Desktop.Api;

// Module 1.2 : gestion des roles. Appels du groupe /api/v1/security/roles.
//
// DEUX CLEFS, PAS UNE : la lecture exige roles.read et l'ecriture roles.write, la ou
// l'administration des comptes vit sous users.read / users.write. C'est le serveur qui
// l'applique ; l'ecran ne fait que griser ce qui sera de toute facon refuse.
//
// Un role est adresse par sa CLEF, jamais par son identifiant : c'est ce que porte l'index
// unique, ce que parle deja l'affectation de roles, et ce qu'une trace d'audit reste lisible
// avec des annees plus tard.
public sealed partial class RaqmiApiClient
{
    private const string SecurityRolesPath = "/api/v1/security/roles";

    private async Task<T> RoleCall<T>(string url, HttpMethod method, string path, object? body = null)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url, method, SecurityRolesPath + path, body, includeAuthorization: true, CancellationToken.None);

        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }

    /// <summary>
    /// Les roles definis, avec le nombre de permissions accordees et le nombre de comptes ACTIFS
    /// porteurs. Les roles retires du service ne remontent que s'ils sont demandes.
    /// </summary>
    public Task<IReadOnlyList<RoleAdministrationResponse>> GetRoleAdministrationAsync(
        string url, bool includeInactive) =>
        RoleCall<IReadOnlyList<RoleAdministrationResponse>>(
            url, HttpMethod.Get, $"?includeInactive={includeInactive.ToString().ToLowerInvariant()}");

    /// <summary>Un role et les clefs de permission qu'il accorde.</summary>
    public Task<RoleDetailResponse> GetRoleAsync(string url, string name) =>
        RoleCall<RoleDetailResponse>(url, HttpMethod.Get, $"/{Uri.EscapeDataString(name)}");

    /// <summary>
    /// Cree un role PERSONNALISE. Sa clef est definitive : elle figure dans chaque trace d'audit
    /// et dans les circuits de validation deja ouverts.
    /// </summary>
    public Task<RoleDetailResponse> CreateRoleAsync(string url, CreateRoleRequest request) =>
        RoleCall<RoleDetailResponse>(url, HttpMethod.Post, string.Empty, request);

    /// <summary>Deplace le libelle et la description. La clef, elle, ne se deplace jamais.</summary>
    public Task<RoleDetailResponse> UpdateRoleAsync(string url, string name, UpdateRoleRequest request) =>
        RoleCall<RoleDetailResponse>(url, HttpMethod.Put, $"/{Uri.EscapeDataString(name)}", request);

    /// <summary>
    /// REMPLACE l'ensemble des permissions du role : ce qui ne figure pas dans
    /// <paramref name="permissions"/> est retire. Une collection vide est legitime et retire tout.
    /// </summary>
    public Task<RoleDetailResponse> SetRolePermissionsAsync(
        string url, string name, IReadOnlyCollection<string> permissions) =>
        RoleCall<RoleDetailResponse>(
            url,
            HttpMethod.Put,
            $"/{Uri.EscapeDataString(name)}/permissions",
            new SetRolePermissionsRequest(permissions));

    /// <summary>
    /// Met le role en service ou l'en retire. Aucun role n'est jamais supprime : les comptes
    /// gardent leur affectation historique et la piste d'audit garde son sens.
    /// </summary>
    public Task<RoleDetailResponse> SetRoleActiveAsync(string url, string name, bool isActive) =>
        RoleCall<RoleDetailResponse>(
            url,
            HttpMethod.Post,
            $"/{Uri.EscapeDataString(name)}/{(isActive ? "activate" : "deactivate")}");
}
