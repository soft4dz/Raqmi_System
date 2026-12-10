using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Revenue;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Cote EF du tableau de bord directionnel : charge les faits des fenetres dont le calculateur a
/// besoin et les lui remet. Aucune regle ici : les faits du moteur KPI passent par
/// <see cref="KpiFactLoader"/> (memes requetes, memes traductions que la bibliotheque KPI), et
/// tout le reste est un filtre de dates et de statut. Aucune ecriture, aucune table propre.
///
/// PERIMETRE (lot A6b pour cet ecran) : la liste des unites lues est restreinte au perimetre de
/// l'appelant AVANT le calcul ; un filtre d'unite hors perimetre rend « introuvable », comme une
/// unite inconnue - le filtre de route a deja repondu 403 en amont, ceci est la seconde ligne.
///
/// PostgreSQL : seules des colonnes date (DateOnly) et des statuts sont compares en SQL ; aucun
/// horodatage n'est ecrit ni filtre ici.
/// </summary>
public sealed class DirectionalDashboardService(
    RaqmiDbContext dbContext,
    KpiFactLoader factLoader,
    IDailyRevenueService dailyRevenueService) : IDirectionalDashboardService
{
    private const string OutOfScope = "Unité hôtelière introuvable ou hors de votre périmètre.";

    public async Task<ApplicationResult<DirectionalDashboardResponse>> GetDashboardAsync(
        DateOnly date,
        DirectionalPeriod period,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var recentWindow = DirectionalWindows.RecentLoad(date, period);
        var previousYearWindow = DirectionalWindows.PreviousYearLoad(date, period);
        var current = DirectionalWindows.Current(date, period);

        var entries = await dbContext.Set<DailyRevenue>()
            .AsNoTracking()
            .Where(revenue => revenue.BusinessDate >= recentWindow.From && revenue.BusinessDate <= recentWindow.To)
            .Select(revenue => new DirectionalEntryFact(
                revenue.HotelUnitCode,
                revenue.BusinessDate,
                revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other,
                revenue.Status))
            .ToArrayAsync(cancellationToken);

        var roster = await LoadRosterAsync(entries.Select(entry => entry.HotelUnitCode), cancellationToken);
        var units = roster.Where(unit => scope.Allows(unit.Code)).ToArray();

        var filter = string.IsNullOrWhiteSpace(hotelUnitCode) ? null : hotelUnitCode.Trim().ToUpperInvariant();

        if (filter is not null)
        {
            units = units.Where(unit => string.Equals(unit.Code, filter, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (units.Length == 0)
            {
                return ApplicationResult<DirectionalDashboardResponse>.NotFound(OutOfScope);
            }
        }

        var codes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rejected = await dbContext.Set<DailyRevenue>()
            .AsNoTracking()
            .Where(revenue => revenue.Status == DailyRevenueStatus.Rejected && revenue.BusinessDate <= date)
            .Select(revenue => new DirectionalEntryFact(
                revenue.HotelUnitCode,
                revenue.BusinessDate,
                revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other,
                revenue.Status))
            .ToArrayAsync(cancellationToken);

        var closedDays = await dbContext.Set<DailyClosing>()
            .AsNoTracking()
            .Where(closing => closing.BusinessDate >= current.From && closing.BusinessDate <= current.To)
            .Select(closing => new GroupClosedDayFact(closing.HotelUnitCode, closing.BusinessDate, closing.Status))
            .ToArrayAsync(cancellationToken);

        var recent = await factLoader.LoadOperatingAsync(recentWindow.From, recentWindow.To, cancellationToken);
        var previousYear = await factLoader.LoadOperatingAsync(previousYearWindow.From, previousYearWindow.To, cancellationToken);

        var facts = new DirectionalDashboardFacts(
            units,
            recent,
            previousYear,
            entries.Where(entry => codes.Contains(entry.HotelUnitCode)).ToArray(),
            rejected.Where(entry => codes.Contains(entry.HotelUnitCode)).ToArray(),
            closedDays.Where(closing => codes.Contains(closing.HotelUnitCode)).ToArray());

        var response = new DirectionalDashboardCalculator().Calculate(
            date,
            period,
            BusinessClock.Today(),
            filter is null ? null : units[0].Code,
            facts);

        return ApplicationResult<DirectionalDashboardResponse>.Success(response);
    }

    public async Task<ApplicationResult<DirectionalUnitDetailResponse>> GetUnitDetailAsync(
        DateOnly date,
        string hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var code = (hotelUnitCode ?? string.Empty).Trim().ToUpperInvariant();

        if (code.Length == 0 || !scope.Allows(code))
        {
            return ApplicationResult<DirectionalUnitDetailResponse>.NotFound(OutOfScope);
        }

        var unit = await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .Where(candidate => candidate.Code == code)
            .Select(candidate => new DirectionalUnitInfo(candidate.Code, candidate.Name, candidate.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

        if (unit is null)
        {
            return ApplicationResult<DirectionalUnitDetailResponse>.NotFound(OutOfScope);
        }

        var series = DirectionalWindows.Series(date);

        var entries = await dbContext.Set<DailyRevenue>()
            .AsNoTracking()
            .Where(revenue => revenue.HotelUnitCode == code
                && revenue.BusinessDate >= series.From
                && revenue.BusinessDate <= series.To)
            .Select(revenue => new DirectionalEntryFact(
                revenue.HotelUnitCode,
                revenue.BusinessDate,
                revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other,
                revenue.Status))
            .ToArrayAsync(cancellationToken);

        var rejectionReason = await dbContext.Set<DailyRevenue>()
            .AsNoTracking()
            .Where(revenue => revenue.HotelUnitCode == code && revenue.BusinessDate == date)
            .Select(revenue => revenue.RejectionReason)
            .FirstOrDefaultAsync(cancellationToken);

        // La ventilation par categorie est celle de la synthese des recettes (GET revenue/daily/summary) :
        // memes libelles, meme ordre d'affichage, aucun regroupement propre a cet ecran.
        var summary = await dailyRevenueService.GetSummaryAsync(date, date, code, null, cancellationToken);
        var categories = summary.Succeeded && summary.Value is not null
            ? summary.Value.Categories
                .Select(category => new DirectionalCategoryAmount(category.CategoryCode, category.CategoryLabel, category.Amount))
                .ToArray()
            : [];

        var recent = await factLoader.LoadOperatingAsync(series.From, series.To, cancellationToken);

        var detail = new DirectionalDashboardCalculator().CalculateUnitDetail(
            date,
            BusinessClock.Today(),
            unit,
            recent,
            entries,
            rejectionReason,
            categories);

        return ApplicationResult<DirectionalUnitDetailResponse>.Success(detail);
    }

    /// <summary>
    /// Les unites actives, elargies aux unites desactivees qui portent une recette dans la fenetre
    /// (meme elargissement que le tableau historique et le PDG : une recette enregistree avant la
    /// desactivation ne doit pas disparaitre), dans l'ordre d'affichage du parametrage.
    /// </summary>
    private async Task<DirectionalUnitInfo[]> LoadRosterAsync(
        IEnumerable<string> unitCodesWithEntries,
        CancellationToken cancellationToken)
    {
        var withEntries = unitCodesWithEntries.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var units = await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .Where(unit => unit.IsActive || withEntries.Contains(unit.Code))
            .ToArrayAsync(cancellationToken);

        return units
            .OrderBy(unit => unit.DisplayOrder)
            .ThenBy(unit => unit.Name)
            .Select(unit => new DirectionalUnitInfo(unit.Code, unit.Name, unit.IsActive))
            .ToArray();
    }
}
