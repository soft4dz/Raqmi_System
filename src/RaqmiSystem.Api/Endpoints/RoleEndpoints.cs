using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Gestion des roles (module 1.2).
///
/// DEUX CLEFS, PAS UNE : l'ecriture exige <c>roles.write</c> quand l'administration des comptes
/// vit sous <c>users.write</c>. C'est volontaire et c'est tout l'interet du module : confier a un
/// responsable d'unite le droit d'AFFECTER des roles existants NE lui donne pas celui d'en
/// FABRIQUER un qui contourne ses propres limites. Les deux clefs existaient deja au catalogue
/// sans qu'aucune route ne les porte ; elles trouvent ici leur emploi.
///
/// La lecture se partage en deux : le CATALOGUE (nom, libelle, compteurs) s'ouvre sous
/// <c>users.read</c> OU <c>roles.read</c> - c'est la meme collection que le selecteur de roles de
/// l'administration des comptes, et deux representations concurrentes de la meme route seraient
/// une ambiguite de routage autant qu'une incoherence de modele. Le DETAIL d'un role, lui - les
/// permissions qu'il accorde - reste sous <c>roles.read</c> seul.
///
/// Un role est adresse par sa CLEF, pas par son identifiant : c'est ce que l'index unique porte,
/// ce que l'affectation de roles parle deja, et ce qu'une trace d'audit reste lisible avec des
/// annees plus tard. Les routes sont donc <c>/security/roles/{name}</c>.
///
/// Aucune suppression. Un role se DESACTIVE : les comptes gardent leur affectation historique et
/// la piste d'audit garde son sens. Un role inactif n'accorde rien et n'est plus propose.
/// </summary>
internal static class RoleEndpoints
{
    /// <summary>
    /// Politique du CATALOGUE des roles (nom, libelle, description, compteurs). Elle sert deux
    /// ecrans : le selecteur de roles de l'administration des comptes, ouvert sous
    /// <c>users.read</c>, et la gestion des roles elle-meme, ouverte sous <c>roles.read</c>. Une
    /// seule collection, donc une seule route - et une politique que L'UNE OU L'AUTRE clef
    /// satisfait, ce que fait <c>RequireClaim</c> qui accepte une liste.
    ///
    /// Le DETAIL d'un role - les permissions qu'il accorde - reste sous <c>roles.read</c> seul :
    /// c'est la partie sensible, et affecter un role ne demande pas de savoir ce qu'il ouvre.
    /// </summary>
    public const string ReadRoleCatalogPolicy = "roles.catalog.read";

    public static RouteGroupBuilder MapRoleEndpoints(this RouteGroupBuilder api)
    {
        var roles = api.MapGroup("/security/roles").WithTags("Roles");

        roles.MapGet("", async (
            bool? includeInactive,
            IRoleAdministrationService service,
            CancellationToken cancellationToken) =>
        {
            var rows = await service.ListAsync(includeInactive ?? false, cancellationToken);
            return Results.Ok(rows);
        }).RequireAuthorization(ReadRoleCatalogPolicy);

        roles.MapGet("/{name}", async (
            string name,
            IRoleAdministrationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAsync(name, cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesRead);

        roles.MapPost("", async (
            CreateRoleRequest request,
            IRoleAdministrationService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(request, httpContext.ToOperationContext(), cancellationToken);

            return result.Succeeded && result.Value is not null
                ? Results.Created($"/api/v1/security/roles/{result.Value.Role.Name}", result.Value)
                : result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesWrite);

        roles.MapPut("/{name}", async (
            string name,
            UpdateRoleRequest request,
            IRoleAdministrationService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAsync(name, request, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesWrite);

        roles.MapPut("/{name}/permissions", async (
            string name,
            SetRolePermissionsRequest request,
            IRoleAdministrationService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            // Cette route REMPLACE l'ensemble des permissions : un champ absent se lirait sinon
            // « retire-les toutes », ce qui est une lecture bien trop destructrice d'un corps mal
            // forme. Tout retirer reste possible, mais en le demandant - par un tableau vide.
            if (request.Permissions is null)
            {
                return Results.BadRequest(new ErrorResponse(
                    "Le champ permissions est obligatoire. Envoyez un tableau vide pour retirer "
                    + "toutes les permissions du rôle."));
            }

            var result = await service.SetPermissionsAsync(
                name,
                request.Permissions,
                httpContext.ToOperationContext(),
                cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesWrite);

        roles.MapPost("/{name}/activate", async (
            string name,
            IRoleAdministrationService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetActiveAsync(name, true, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesWrite);

        roles.MapPost("/{name}/deactivate", async (
            string name,
            IRoleAdministrationService service,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetActiveAsync(name, false, httpContext.ToOperationContext(), cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.RolesWrite);

        return api;
    }
}
