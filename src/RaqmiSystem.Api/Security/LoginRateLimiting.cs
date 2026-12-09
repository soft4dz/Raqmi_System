using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace RaqmiSystem.Api.Security;

/// <summary>
/// Settings of the sign-in rate limit, bound from <c>Security:LoginRateLimit</c> (or the
/// <c>RAQMI_Security__LoginRateLimit__*</c> environment variables).
/// </summary>
public sealed class LoginRateLimitOptions
{
    public const string SectionName = "Security:LoginRateLimit";

    public const string PolicyName = "auth-login";

    /// <summary>Sign-in attempts accepted per client address and per window.</summary>
    public int PermitLimit { get; set; } = 20;

    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// Caps the sign-in attempts a single client address can make. The per-account lockout
/// (<c>User.RegisterFailedLogin</c>: 5 failures, 15 minutes) stops guessing ONE password; it does
/// nothing against trying one common password on every account, nor against unknown user names,
/// which never reach a lockout. This limit covers both.
///
/// The partition key is the connection's remote address, as rewritten by UseForwardedHeaders:
/// behind a declared proxy (ForwardedHeadersSetup) it is the workstation's address, and a client
/// that is not a declared proxy cannot change it by sending X-Forwarded-For itself. Behind a proxy
/// that is NOT declared, every request shares the proxy's address and the limit becomes global to
/// the site: the default (20 per minute) is sized so that a whole shift signing in at
/// once is not refused, and it can be raised through configuration.
/// </summary>
internal static class LoginRateLimiting
{
    public static IServiceCollection AddRaqmiLoginRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LoginRateLimitOptions>(configuration.GetSection(LoginRateLimitOptions.SectionName));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (context, cancellationToken) =>
            {
                var message = "Trop de tentatives de connexion depuis ce poste. Réessayez dans une minute.";

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                    message = $"Trop de tentatives de connexion depuis ce poste. Réessayez dans {seconds} secondes.";
                }

                await context.HttpContext.Response.WriteAsJsonAsync(new { message }, cancellationToken);
            };

            options.AddPolicy(LoginRateLimitOptions.PolicyName, httpContext =>
            {
                // Lu a la requete, pas au demarrage : une valeur changee dans la configuration
                // s'applique aux nouvelles fenetres sans redemarrer le service.
                var settings = httpContext.RequestServices
                    .GetRequiredService<IOptionsMonitor<LoginRateLimitOptions>>()
                    .CurrentValue;

                var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, settings.PermitLimit),
                    Window = TimeSpan.FromSeconds(Math.Max(1, settings.WindowSeconds)),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        return services;
    }
}
