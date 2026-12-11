using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Module "Mon compte": what an authenticated user does to their own account, as opposed to
/// <see cref="SecurityEndpoints"/>, which is what an administrator does to someone else's.
///
/// The password change is protected by a bare <c>RequireAuthorization()</c> - no permission key
/// (the « Ma securite » routes below are the exception, see <see cref="MapSecurityRoutes"/>).
/// A permission is the wrong tool for the password change: it would have to
/// be granted to every role to be usable, at which point it grants nothing, and forgetting it on one
/// role would leave that role's users unable to ever leave the temporary password an administrator
/// handed them. Holding a valid token for the account IS the authorization, because the account
/// acted upon is not chosen by the caller.
/// </summary>
internal static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        var account = api.MapGroup("/account")
            .WithTags("Account");

        // POST, not PUT: this is not an idempotent overwrite of a resource. It re-authenticates the
        // caller and, as a side effect, closes their other sessions - replaying it is not a no-op.
        account.MapPost("/change-password", async (
            ChangePasswordRequest request,
            IAccountService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var context = httpContext.ToOperationContext();

            // The target account is read from the token, never from the body. An authenticated
            // principal whose token carries no usable subject claim cannot identify itself, so
            // there is no account to act on - and guessing one from the body is exactly what this
            // endpoint must never do.
            if (context.UserId is null)
            {
                return Results.Unauthorized();
            }

            if (string.IsNullOrEmpty(request.CurrentPassword))
            {
                return Results.BadRequest(new ErrorResponse("The currentPassword field is required."));
            }

            if (string.IsNullOrEmpty(request.NewPassword))
            {
                return Results.BadRequest(new ErrorResponse("The newPassword field is required."));
            }

            // Every rule - current password correct, length, difference, session revocation - is
            // the service's; the endpoint only proves who is asking.
            var result = await service.ChangePasswordAsync(
                context.UserId.Value,
                request.CurrentPassword,
                request.NewPassword,
                context,
                cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization();

        MapSecurityRoutes(account);
        MapPreferencesRoutes(account);
        MapFavoritesRoutes(account);

        return api;
    }

    /// <summary>
    /// « Mes favoris » (domaine 01) : même clé que les préférences. Le PUT porte la liste ordonnée
    /// entière des favoris visibles ; les favoris masqués (droit retiré) ne sont pas touchés.
    /// </summary>
    private static void MapFavoritesRoutes(RouteGroupBuilder account)
    {
        account.MapGet("/favorites", async (
            IAccountFavoritesService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(httpContext.ToOperationContext(), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);

        account.MapPut("/favorites", async (
            UpdateAccountFavoritesRequest request,
            IAccountFavoritesService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);
    }

    /// <summary>
    /// « Mes préférences » (domaine 01) : même clé que « Ma sécurité » (workspace.self.read),
    /// pour la même raison. Le compte visé vient du jeton ; le corps ne porte que les choix.
    /// </summary>
    private static void MapPreferencesRoutes(RouteGroupBuilder account)
    {
        account.MapGet("/preferences", async (
            IAccountPreferencesService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(httpContext.ToOperationContext(), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);

        // PUT : remplacement complet et idempotent - rejouer la même requête ne change rien.
        account.MapPut("/preferences", async (
            UpdateAccountPreferencesRequest request,
            IAccountPreferencesService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);
    }

    /// <summary>
    /// « Ma securite » (domaine 01) : connexions, postes connectes, deconnexion d'un poste.
    ///
    /// CES ROUTES-CI EXIGENT LA CLE DE MON ESPACE (workspace.self.read), au contraire du
    /// changement de mot de passe. Ce dernier doit rester ouvert a tout compte connecte parce que
    /// la fenetre obligatoire de premiere connexion l'appelle avant tout ecran ; « Ma securite »
    /// est un ecran du domaine Mon espace, et ses routes suivent la cle qui ouvre ce domaine -
    /// semee dans tous les profils. Le compte et la session vises viennent du jeton, jamais de la
    /// requete, sauf l'identifiant de la session a fermer, que le service cherche PARMI celles de
    /// l'appelant.
    /// </summary>
    private static void MapSecurityRoutes(RouteGroupBuilder account)
    {
        account.MapGet("/security", async (
            IAccountSecurityService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (httpContext.ToOperationContext().UserId is not { } userId)
            {
                return Results.Unauthorized();
            }

            var result = await service.GetOverviewAsync(userId, CurrentSessionId(httpContext), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);

        account.MapGet("/sessions", async (
            IAccountSecurityService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (httpContext.ToOperationContext().UserId is not { } userId)
            {
                return Results.Unauthorized();
            }

            var result = await service.GetSessionsAsync(userId, CurrentSessionId(httpContext), cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);

        account.MapPost("/sessions/{sessionId:guid}/revoke", async (
            Guid sessionId,
            IAccountSecurityService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var context = httpContext.ToOperationContext();

            if (context.UserId is not { } userId)
            {
                return Results.Unauthorized();
            }

            var result = await service.RevokeSessionAsync(userId, sessionId, context, cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);

        // LA DECONNEXION. Fermer sa propre session courante ne demande AUCUNE cle, comme le
        // changement de mot de passe : un compte doit toujours pouvoir se deconnecter. Sans cette
        // route, quitter un poste laissait son jeton de renouvellement valable quatorze jours.
        // Un jeton anterieur a « Ma securite » (sans session) repond 404 ; le client l'ignore et
        // ferme sa session locale de toute facon.
        account.MapPost("/sessions/current/revoke", async (
            IAccountSecurityService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var context = httpContext.ToOperationContext();

            if (context.UserId is not { } userId)
            {
                return Results.Unauthorized();
            }

            if (CurrentSessionId(httpContext) is not { } sessionId)
            {
                return Results.NotFound(new ErrorResponse("Session courante inconnue."));
            }

            var result = await service.RevokeSessionAsync(userId, sessionId, context, cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization();

        account.MapPost("/sessions/revoke-others", async (
            IAccountSecurityService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var context = httpContext.ToOperationContext();

            if (context.UserId is not { } userId)
            {
                return Results.Unauthorized();
            }

            var result = await service.RevokeOtherSessionsAsync(
                userId, CurrentSessionId(httpContext), context, cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.WorkspaceRead);
    }

    /// <summary>Session du jeton presente, ou null pour un jeton emis avant « Ma securite ».</summary>
    private static Guid? CurrentSessionId(HttpContext httpContext) =>
        Guid.TryParse(httpContext.User.FindFirst(SecurityClaimTypes.Session)?.Value, out var sessionId)
            ? sessionId
            : null;
}
