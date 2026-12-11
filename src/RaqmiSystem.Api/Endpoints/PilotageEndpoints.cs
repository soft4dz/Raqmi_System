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
            var result = await service.GetGroupDashboardAsync(from, to, user.GetUnitScope(), cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            return Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        // Cockpit DEC. La date est optionnelle et vaut alors le jour metier a l'heure d'Alger
        // (BusinessClock, P1-12). Une date illisible est un 400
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

        MapDirectionalDashboardEndpoints(pilotage);
        MapGroupOverviewEndpoints(pilotage);
        MapGroupCockpitEndpoints(pilotage);
        MapDailyPilotageEndpoints(pilotage);

        return api;
    }

    /// <summary>
    /// Tableau de bord du PDG, version complete (module 24.2). Trois routes de lecture sous
    /// dashboard.read, RESTREINTES AU PERIMETRE D'UNITES de l'appelant (le filtre de route refuse
    /// en 403 un hotelUnitCode hors perimetre ; le service ne lit que les unites autorisees) et
    /// filtrees par droits de lecture des modules sources (tresorerie, creances, comptabilite, RH,
    /// stocks, CRM : voir <see cref="PilotageFigureAccess"/>).
    ///
    /// - GET /pilotage/group-dashboard/v2?from=&amp;to=&amp;hotelUnitCode=
    /// - GET /pilotage/group-dashboard/v2/units/{hotelUnitCode}?from=&amp;to=
    /// - GET /pilotage/group-dashboard/v2/export?format=xlsx|pdf&amp;from=&amp;to=&amp;hotelUnitCode=
    ///
    /// Les deux bornes sont obligatoires et lisibles (yyyy-MM-dd), sinon 400 ; l'ordre et la taille
    /// de la fenetre (366 jours) sont controles par le service (400 aussi).
    /// </summary>
    private static void MapGroupOverviewEndpoints(RouteGroupBuilder pilotage)
    {
        pilotage.MapGet("/group-dashboard/v2", async (
            string? from,
            string? to,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IGroupOverviewService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParsePeriod(from, to, out var periodFrom, out var periodTo, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetOverviewAsync(periodFrom, periodTo, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            return !result.Succeeded || result.Value is null
                ? result.ToHttpResult()
                : Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/group-dashboard/v2/units/{hotelUnitCode}", async (
            string hotelUnitCode,
            string? from,
            string? to,
            ClaimsPrincipal user,
            IGroupOverviewService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParsePeriod(from, to, out var periodFrom, out var periodTo, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetOverviewAsync(periodFrom, periodTo, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            return !result.Succeeded || result.Value is null
                ? result.ToHttpResult()
                : Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/group-dashboard/v2/export", async (
            string? format,
            string? from,
            string? to,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IGroupOverviewService service,
            IGroupOverviewExporter exporter,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseExportFormat(format, out var exportFormat))
            {
                return Results.BadRequest(new ErrorResponse("The export format must be 'xlsx' or 'pdf'."));
            }

            if (!TryParsePeriod(from, to, out var periodFrom, out var periodTo, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetOverviewAsync(periodFrom, periodTo, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            // Le fichier est rendu a partir du modele DEJA filtre par droits et par perimetre.
            var file = exporter.Export(BuildFigureAccess(user).Apply(result.Value), exportFormat, DateTimeOffset.UtcNow);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);
    }

    private static bool TryParsePeriod(string? from, string? to, out DateOnly periodFrom, out DateOnly periodTo, out string error)
    {
        error = string.Empty;
        periodTo = default;

        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        {
            periodFrom = default;
            error = "Both 'from' and 'to' are required (yyyy-MM-dd).";
            return false;
        }

        if (!DateOnly.TryParse(from.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out periodFrom)
            || !DateOnly.TryParse(to.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out periodTo))
        {
            error = "'from' and 'to' must be valid calendar dates (yyyy-MM-dd).";
            return false;
        }

        return true;
    }

    private static bool TryParseExportFormat(string? format, out DirectionalExportFormat exportFormat)
    {
        switch ((format ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "xlsx":
            case "excel":
                exportFormat = DirectionalExportFormat.Xlsx;
                return true;
            case "pdf":
                exportFormat = DirectionalExportFormat.Pdf;
                return true;
            default:
                exportFormat = DirectionalExportFormat.Xlsx;
                return false;
        }
    }

    /// <summary>
    /// Tableau de bord directionnel (module 24). Trois routes de lecture sous dashboard.read, et
    /// toutes RESTREINTES AU PERIMETRE D'UNITES de l'appelant : le filtre de route refuse en 403
    /// un hotelUnitCode hors perimetre (requete ou route), et le service ne lit de toute facon que
    /// les unites du perimetre - un compte restreint qui n'en precise aucune voit les siennes,
    /// jamais celles des autres.
    ///
    /// - GET /pilotage/directional-dashboard?date=&amp;period=day|mtd|ytd&amp;hotelUnitCode=
    /// - GET /pilotage/directional-dashboard/units/{hotelUnitCode}?date=
    /// - GET /pilotage/directional-dashboard/export?format=xlsx|pdf&amp;date=&amp;period=&amp;hotelUnitCode=
    ///
    /// Date par defaut : la veille du jour metier d'Alger, la journee que les unites saisissent.
    /// </summary>
    private static void MapDirectionalDashboardEndpoints(RouteGroupBuilder pilotage)
    {
        pilotage.MapGet("/directional-dashboard", async (
            string? date,
            string? period,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IDirectionalDashboardService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseDirectionalQuery(date, period, out var businessDate, out var parsedPeriod, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetDashboardAsync(
                businessDate,
                parsedPeriod,
                hotelUnitCode,
                user.GetUnitScope(),
                cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            return Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/directional-dashboard/units/{hotelUnitCode}", async (
            string hotelUnitCode,
            string? date,
            ClaimsPrincipal user,
            IDirectionalDashboardService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseDirectionalQuery(date, null, out var businessDate, out _, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetUnitDetailAsync(
                businessDate,
                hotelUnitCode,
                user.GetUnitScope(),
                cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/directional-dashboard/export", async (
            string? format,
            string? date,
            string? period,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IDirectionalDashboardService service,
            IDirectionalDashboardExporter exporter,
            CancellationToken cancellationToken) =>
        {
            DirectionalExportFormat exportFormat;

            switch ((format ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "xlsx":
                case "excel":
                    exportFormat = DirectionalExportFormat.Xlsx;
                    break;
                case "pdf":
                    exportFormat = DirectionalExportFormat.Pdf;
                    break;
                default:
                    return Results.BadRequest(new ErrorResponse("The export format must be 'xlsx' or 'pdf'."));
            }

            if (!TryParseDirectionalQuery(date, period, out var businessDate, out var parsedPeriod, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetDashboardAsync(
                businessDate,
                parsedPeriod,
                hotelUnitCode,
                user.GetUnitScope(),
                cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            // Le fichier est rendu a partir du modele DEJA filtre par droits : un export ne montre
            // jamais ce que l'ecran retient.
            var file = exporter.Export(BuildFigureAccess(user).Apply(result.Value), exportFormat, DateTimeOffset.UtcNow);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);
    }

    /// <summary>
    /// Les deux documents quotidiens portes de Hotel Metrics, sous dashboard.read et restreints au
    /// perimetre d'unites (filtre de route : 403 pour un hotelUnitCode hors perimetre) :
    /// - GET /pilotage/daily-matrix/export?format=xlsx|pdf&amp;from=&amp;to=&amp;hotelUnitCode=
    ///   matrice jour x unite ; periode par defaut : du 1er du mois de la veille a la veille
    ///   (jour metier d'Alger) ; 400 au-dela de 366 jours ;
    /// - GET /pilotage/daily-report?date=&amp;hotelUnitCode= : rapport J-1 (PDF d'une page), date
    ///   par defaut la veille. Compose de trois lectures du tableau directionnel (jour, mois a
    ///   date, annee a date), chacune filtree par droits AVANT la composition.
    /// Encaissements et taux d'encaissement retenus sans treasury.read.
    /// </summary>
    private static void MapDailyPilotageEndpoints(RouteGroupBuilder pilotage)
    {
        pilotage.MapGet("/daily-matrix/export", async (
            string? format,
            string? from,
            string? to,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IDailyMatrixService service,
            IDailyPilotageExporter exporter,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseExportFormat(format, out var exportFormat))
            {
                return Results.BadRequest(new ErrorResponse("The export format must be 'xlsx' or 'pdf'."));
            }

            var window = DailyMatrixWindows.Default(BusinessClock.Today());
            var periodFrom = window.From;
            var periodTo = window.To;

            if (!string.IsNullOrWhiteSpace(from) || !string.IsNullOrWhiteSpace(to))
            {
                if (!TryParsePeriod(from, to, out periodFrom, out periodTo, out var error))
                {
                    return Results.BadRequest(new ErrorResponse(error));
                }
            }

            var result = await service.GetMatrixAsync(periodFrom, periodTo, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            var file = exporter.ExportMatrix(BuildFigureAccess(user).Apply(result.Value), exportFormat, DateTimeOffset.UtcNow);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/daily-report", async (
            string? date,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IDirectionalDashboardService service,
            IDailyPilotageExporter exporter,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseDirectionalQuery(date, null, out var businessDate, out _, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var access = BuildFigureAccess(user);
            var scope = user.GetUnitScope();
            var readings = new List<DirectionalDashboardResponse>(3);

            foreach (var period in new[] { DirectionalPeriod.Day, DirectionalPeriod.MonthToDate, DirectionalPeriod.YearToDate })
            {
                var result = await service.GetDashboardAsync(businessDate, period, hotelUnitCode, scope, cancellationToken);

                if (!result.Succeeded || result.Value is null)
                {
                    return result.ToHttpResult();
                }

                readings.Add(access.Apply(result.Value));
            }

            var report = DailyReportBuilder.Build(readings[0], readings[1], readings[2]);
            var file = exporter.RenderDailyReport(report, DateTimeOffset.UtcNow);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);
    }

    private static bool TryParseDirectionalQuery(
        string? date,
        string? period,
        out DateOnly businessDate,
        out DirectionalPeriod parsedPeriod,
        out string error)
    {
        error = string.Empty;
        parsedPeriod = DirectionalPeriod.Day;

        if (string.IsNullOrWhiteSpace(date))
        {
            businessDate = BusinessClock.Today().AddDays(-1);
        }
        else if (!DateOnly.TryParse(date.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out businessDate))
        {
            error = "The date must be a valid calendar date (yyyy-MM-dd).";
            return false;
        }

        if (!DirectionalWindows.TryParsePeriod(period, out parsedPeriod))
        {
            error = "The period must be 'day', 'mtd' or 'ytd'.";
            return false;
        }

        return true;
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
            CanReadReceivables: user.HasPermission(PermissionCatalog.FinanceReceivableRead),
            CanReadAccounting: user.HasPermission(PermissionCatalog.FinanceAccountingRead),
            CanReadHumanResources: user.HasPermission(PermissionCatalog.HrEmployeeRead),
            CanReadInventory: user.HasPermission(PermissionCatalog.InventoryStockRead),
            CanReadCrm: user.HasPermission(PermissionCatalog.CrmGuestRead),
            CanReadBudget: user.HasPermission(PermissionCatalog.FinanceBudgetRead),
            CanReadApprovals: user.HasPermission(PermissionCatalog.ApprovalsRead));
    }

    /// <summary>
    /// Cockpit du PDG (haut de l'ecran 24.2) et sa note du comite. Memes regles que les routes v2 :
    /// dashboard.read, PERIMETRE D'UNITES (filtre hors perimetre refuse en 403 par le filtre de
    /// route, « introuvable » cote service), chiffres retenus selon les droits des modules sources.
    ///
    /// - GET /pilotage/group-dashboard/v2/cockpit?period=month|quarter|year&amp;date=&amp;hotelUnitCode=
    /// - GET /pilotage/group-dashboard/v2/cockpit/note?period=&amp;date=&amp;hotelUnitCode= (PDF d'une page)
    ///
    /// period vaut month par defaut ; date (yyyy-MM-dd) est une date quelconque de la periode, la
    /// veille par defaut. Une valeur illisible est un 400 explicite.
    /// </summary>
    private static void MapGroupCockpitEndpoints(RouteGroupBuilder pilotage)
    {
        pilotage.MapGet("/group-dashboard/v2/cockpit", async (
            string? period,
            string? date,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IGroupCockpitService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseCockpitQuery(period, date, out var kind, out var reference, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetCockpitAsync(kind, reference, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            return !result.Succeeded || result.Value is null
                ? result.ToHttpResult()
                : Results.Ok(BuildFigureAccess(user).Apply(result.Value));
        }).RequireAuthorization(PermissionCatalog.DashboardRead);

        pilotage.MapGet("/group-dashboard/v2/cockpit/note", async (
            string? period,
            string? date,
            string? hotelUnitCode,
            ClaimsPrincipal user,
            IGroupCockpitService service,
            IGroupCockpitNoteExporter exporter,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseCockpitQuery(period, date, out var kind, out var reference, out var error))
            {
                return Results.BadRequest(new ErrorResponse(error));
            }

            var result = await service.GetCockpitAsync(kind, reference, hotelUnitCode, user.GetUnitScope(), cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return result.ToHttpResult();
            }

            // La note est rendue a partir du modele DEJA filtre par droits et par perimetre.
            var file = exporter.Render(BuildFigureAccess(user).Apply(result.Value), DateTimeOffset.UtcNow);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).RequireAuthorization(PermissionCatalog.DashboardRead);
    }

    private static bool TryParseCockpitQuery(
        string? period,
        string? date,
        out CockpitPeriodKind kind,
        out DateOnly? reference,
        out string error)
    {
        error = string.Empty;
        reference = null;

        switch ((period ?? "month").Trim().ToLowerInvariant())
        {
            case "month":
            case "mois":
                kind = CockpitPeriodKind.Month;
                break;
            case "quarter":
            case "trimestre":
                kind = CockpitPeriodKind.Quarter;
                break;
            case "year":
            case "annee":
                kind = CockpitPeriodKind.Year;
                break;
            default:
                kind = CockpitPeriodKind.Month;
                error = "The period must be 'month', 'quarter' or 'year'.";
                return false;
        }

        if (string.IsNullOrWhiteSpace(date))
        {
            return true;
        }

        if (!DateOnly.TryParse(date.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            error = "The date must be a valid calendar date (yyyy-MM-dd).";
            return false;
        }

        reference = parsed;
        return true;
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
