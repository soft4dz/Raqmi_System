using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Closing;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Cote EF du tableau de bord du PDG : charge les faits des fenetres dont
/// <see cref="GroupOverviewCalculator"/> a besoin et les lui remet. Aucune regle ici : les faits du
/// moteur KPI passent par <see cref="KpiFactLoader"/> (memes requetes, memes traductions que la
/// bibliotheque KPI et le tableau directionnel) ; le reste est un filtre de dates et de statut.
/// Aucune ecriture, aucune table propre.
///
/// PERIMETRE : la liste des unites lues est restreinte au perimetre de l'appelant AVANT le calcul ;
/// un filtre d'unite hors perimetre rend « introuvable » (le filtre de route a deja repondu 403).
/// Les indicateurs du groupe entier (ordres de paiement, ecritures) ne sont calcules que pour un
/// compte global sans filtre.
///
/// PostgreSQL : seules des colonnes date (DateOnly), des statuts et des codes sont compares en SQL ;
/// aucun horodatage n'est ecrit ni filtre ici (SubmittedAt est seulement lu).
/// </summary>
public sealed class GroupOverviewService(RaqmiDbContext dbContext, KpiFactLoader factLoader) : IGroupOverviewService
{
    private const string OutOfScope = "Unité hôtelière introuvable ou hors de votre périmètre.";

    public async Task<ApplicationResult<GroupOverviewResponse>> GetOverviewAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (to < from)
        {
            return ApplicationResult<GroupOverviewResponse>.Validation("The from date cannot be after the to date.");
        }

        if (to.DayNumber - from.DayNumber + 1 > GroupOverviewWindows.MaxWindowDays)
        {
            return ApplicationResult<GroupOverviewResponse>.Validation(
                $"The dashboard window cannot exceed {GroupOverviewWindows.MaxWindowDays} days.");
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var today = BusinessClock.DateOf(nowUtc);
        var analysis = GroupOverviewWindows.Analysis(from, to, today);
        var previousYear = GroupOverviewWindows.PreviousYear(analysis);

        var current = await factLoader.LoadAsync(analysis.From, analysis.To, cancellationToken);

        var units = current.Units
            .Where(unit => scope.Allows(unit.Code))
            .Select(unit => new DirectionalUnitInfo(unit.Code, unit.Name, unit.IsActive))
            .ToArray();

        var filter = string.IsNullOrWhiteSpace(hotelUnitCode) ? null : hotelUnitCode.Trim().ToUpperInvariant();

        if (filter is not null)
        {
            units = units.Where(unit => string.Equals(unit.Code, filter, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (units.Length == 0)
            {
                return ApplicationResult<GroupOverviewResponse>.NotFound(OutOfScope);
            }
        }

        var previous = await factLoader.LoadAsync(previousYear.From, previousYear.To, cancellationToken);
        var yearWindow = GroupOverviewWindows.ChartYear(to.Year);
        var year = await factLoader.LoadOperatingAsync(yearWindow.From, yearWindow.To, cancellationToken);
        var previousYearSeries = await factLoader.LoadOperatingAsync(
            yearWindow.From.AddYears(-1),
            yearWindow.To.AddYears(-1),
            cancellationToken);

        var codes = units.Select(unit => unit.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var submitted = (await dbContext.Set<DailyRevenue>()
                .AsNoTracking()
                .Where(revenue => revenue.Status == DailyRevenueStatus.Submitted
                    && revenue.BusinessDate >= from
                    && revenue.BusinessDate <= to)
                .Select(revenue => new GroupRevenueFact(
                    revenue.HotelUnitCode,
                    revenue.BusinessDate,
                    revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other,
                    revenue.Status,
                    revenue.SubmittedAt))
                .ToArrayAsync(cancellationToken))
            .Where(revenue => codes.Contains(revenue.HotelUnitCode))
            .ToArray();

        var closedDays = (await dbContext.Set<DailyClosing>()
                .AsNoTracking()
                .Where(closing => closing.BusinessDate >= from && closing.BusinessDate <= to)
                .Select(closing => new GroupClosedDayFact(closing.HotelUnitCode, closing.BusinessDate, closing.Status))
                .ToArrayAsync(cancellationToken))
            .Where(closing => codes.Contains(closing.HotelUnitCode))
            .ToArray();

        // Seuil du DSO : le seuil critique configure dans la bibliotheque KPI pour le groupe, sinon
        // la valeur par defaut du calculateur.
        var dsoThreshold = await dbContext.Set<KpiThreshold>()
            .AsNoTracking()
            .Where(threshold => threshold.IsActive && threshold.KpiCode == KpiCodes.Dso && threshold.HotelUnitCode == null)
            .Select(threshold => threshold.CriticalThreshold)
            .FirstOrDefaultAsync(cancellationToken);

        var facts = new GroupOverviewFacts(
            units,
            scope.IsGlobal && filter is null,
            current,
            previous,
            year,
            previousYearSeries,
            submitted,
            closedDays,
            dsoThreshold ?? GroupOverviewCalculator.DefaultDsoThresholdDays);

        var response = new GroupOverviewCalculator().Calculate(
            from,
            to,
            today,
            nowUtc,
            filter is null ? null : units[0].Code,
            facts);

        return ApplicationResult<GroupOverviewResponse>.Success(response);
    }
}
