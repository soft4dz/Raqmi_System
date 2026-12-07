using RaqmiSystem.Application.Common;
using System.Globalization;
using System.Security.Claims;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Module Pilotage : les deux ecrans de direction, reunis derriere UN SEUL groupe de routes
/// "/pilotage" et UNE SEULE methode d'extension - deux MapGroup("/pilotage") concurrents
/// produiraient deux groupes distincts sur le meme prefixe, chacun avec ses propres tags et
/// filtres, pour un unique module fonctionnel.
///
/// - GET /pilotage/group-dashboard : Dashboard PDG (24.2), vision groupe sur une periode avec
///   comparaison N/N-1.
/// - GET /pilotage/dec-cockpit : Cockpit DEC (24.4), files de travail du jour et sante des
///   unites.
///
/// LECTURE PURE : aucune de ces routes n'ecrit quoi que ce soit, et les deux modules ne
/// possedent aucune table - ils agregent les donnees des modules existants. La permission est
/// donc la cle DEJA existante <see cref="PermissionCatalog.DashboardRead"/> (semee pour
/// direction, exploitation.control, unit.manager et reader) : aucune cle nouvelle n'est creee
/// pour ce module.
///
/// dashboard.read OUVRE les ecrans, il n'ouvre pas les modules sources : les chiffres de
/// tresorerie (encaissements, ordres de paiement) et de creances (encours, factures impayees
/// de plus de 60 jours) sont retires de la reponse quand l'appelant ne detient pas
/// finance.treasury.read / finance.receivable.read (ou leurs cles historiques treasury.read /
/// receivables.read) - voir <see cref="PilotageFigureAccess"/>.
/// </summary>
internal static class PilotageEndpoints
{
    public static RouteGroupBuilder MapPilotageEndpoints(this RouteGroupBuilder api)
    {
        var pilotage = api.MapGroup("/pilotage")
            .WithTags("Pilotage");

        // Dashboard PDG. Les deux bornes sont obligatoires (le binding minimal-API repond 400
        // si l'une manque) ; l'ordre des bornes et la taille de la fenetre sont controles par
        // le service, qui repond alors en validation.
        pilotage.MapGet("/group-dashboard", async (
            DateOnly from,
            DateOnly to,
            ClaimsPrincipal user,
            IGroupDashboardService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetGroupDashboardAsync(from, to, cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            return Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        // Cockpit DEC. La date est optionnelle et vaut alors le jour metier UTC - convention
        // du depot pour toute decision fondee sur UtcNow. Une date illisible est un 400
        // explicite plutot qu'un repli silencieux sur aujourd'hui, qui ferait lire au
        // controleur un cockpit qu'il n'a pas demande.
        pilotage.MapGet("/dec-cockpit", async (
            string? date,
            ClaimsPrincipal user,
            IDecCockpitService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseCockpitDate(date, out var cockpitDate, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetCockpitAsync(cockpitDate, cancellationToken);
            return Results.Ok(BuildFigureAccess(user).Apply(result));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        return api;
    }

    /// <summary>
    /// Les droits de lecture des modules sources, evalues avec la regle des politiques
    /// d'autorisation (SecurityContextExtensions.HasPermission) : la cle cible accepte aussi la
    /// cle historique qui la couvre.
    /// </summary>
    private static PilotageFigureAccess BuildFigureAccess(ClaimsPrincipal user)
    {
        return new PilotageFigureAccess(
            CanReadTreasury: user.HasPermission(PermissionCatalog.FinanceTreasuryRead),
            CanReadReceivables: user.HasPermission(PermissionCatalog.FinanceReceivableRead));
    }

    private static bool TryParseCockpitDate(string? date, out DateOnly cockpitDate, out string error)
    {
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(date))
        {
            cockpitDate = BusinessClock.Today();
            return true;
        }

        if (DateOnly.TryParse(date.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out cockpitDate))
        {
            return true;
        }

        error = "The date must be a valid calendar date (yyyy-MM-dd).";
        return false;
    }
}
