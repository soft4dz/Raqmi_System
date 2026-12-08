using System.Net.Http;
using RaqmiSystem.Application.Workspace;

namespace RaqmiSystem.Desktop.Api;

/// <summary>
/// Mon espace : une seule route, sans paramètre.
///
/// Elle ne prend ni nom ni identifiant, et c'est voulu : l'espace est celui du jeton. Un client qui
/// pourrait demander l'espace d'un autre transformerait un ecran personnel en outil de surveillance.
/// </summary>
public sealed partial class RaqmiApiClient
{
    public async Task<MyWorkspaceResponse> GetMyWorkspaceAsync(string url)
    {
        EnsureAuthenticated();

        var response = await SendAsync(
            url, HttpMethod.Get, "/api/v1/workspace/me", null, true, CancellationToken.None);

        return await ReadResponseAsync<MyWorkspaceResponse>(response, CancellationToken.None);
    }
}
