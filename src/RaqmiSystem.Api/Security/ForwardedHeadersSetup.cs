using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace RaqmiSystem.Api.Security;

/// <summary>
/// Proxys dont l'API accepte l'adresse cliente transmise (<c>X-Forwarded-For</c>) et le schema
/// (<c>X-Forwarded-Proto</c>), lus dans <c>Security:ForwardedHeaders</c> (ou les variables
/// <c>RAQMI_Security__ForwardedHeaders__KnownProxies__0</c>, <c>..__KnownNetworks__0</c>...).
///
/// Ces listes S'AJOUTENT a celles d'ASP.NET Core, qui font deja confiance au bouclage local
/// (<c>127.0.0.0/8</c> et <c>::1</c>) : un proxy installe sur le serveur lui-meme fonctionne sans
/// reglage. Une entree illisible arrete le demarrage plutot que d'etre ignoree en silence.
/// </summary>
public sealed class ForwardedHeadersSettings
{
    public const string SectionName = "Security:ForwardedHeaders";

    /// <summary>Adresses exactes de proxys de confiance (ex. <c>10.0.0.5</c>).</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Reseaux de proxys de confiance en notation CIDR (ex. <c>172.30.80.0/24</c>).</summary>
    public string[] KnownNetworks { get; set; } = [];
}

/// <summary>
/// Adresse cliente reelle derriere le proxy (P1-14). Sans ce reglage, derriere Caddy, le journal
/// d'audit, l'historique des connexions et la limite de tentatives de connexion (par adresse)
/// voyaient tous l'adresse du proxy.
///
/// L'en-tete n'est lu QUE si la connexion vient d'un proxy declare : un poste qui joint l'API
/// directement et envoie lui-meme <c>X-Forwarded-For</c> garde son adresse reelle, il ne peut ni
/// se faire passer pour un autre poste dans l'audit, ni changer d'adresse a chaque essai pour
/// echapper a la limite de connexion. <c>ForwardLimit = 1</c> : seule la derniere adresse de la
/// chaine, celle que le proxy de confiance a lui-meme ajoutee, est retenue ; ce qu'un client a
/// glisse avant elle est ignore. <c>X-Forwarded-Host</c> n'est pas traite : le nom d'hote reste
/// celui que le filtrage <c>AllowedHosts</c> controle.
/// </summary>
internal static class ForwardedHeadersSetup
{
    public static IServiceCollection AddRaqmiForwardedHeaders(this IServiceCollection services)
    {
        services
            .AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                var settings = configuration.GetSection(ForwardedHeadersSettings.SectionName).Get<ForwardedHeadersSettings>()
                    ?? new ForwardedHeadersSettings();

                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;

                foreach (var proxy in settings.KnownProxies.Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    if (!IPAddress.TryParse(proxy.Trim(), out var address))
                    {
                        throw new InvalidOperationException(
                            $"{ForwardedHeadersSettings.SectionName}:KnownProxies : '{proxy}' n'est pas une adresse IP.");
                    }

                    options.KnownProxies.Add(address);
                }

                foreach (var network in settings.KnownNetworks.Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    if (!System.Net.IPNetwork.TryParse(network.Trim(), out var parsed))
                    {
                        throw new InvalidOperationException(
                            $"{ForwardedHeadersSettings.SectionName}:KnownNetworks : '{network}' n'est pas un reseau CIDR (ex. 172.30.80.0/24).");
                    }

                    options.KnownIPNetworks.Add(parsed);
                }
            })
            .ValidateOnStart();

        return services;
    }
}
