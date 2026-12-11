using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Cote EF de la matrice jour x unite : deux lectures simples - les recettes journalieres au
/// statut Validee et les encaissements au statut Confirme de la periode - projetees en
/// (unite, jour, montant), puis additionnees en memoire par <see cref="DailyMatrixBuilder"/>.
/// Aucune jointure entre recettes et encaissements (le defaut de Hotel Metrics, qui multipliait
/// les encaissements par le nombre de rubriques, ne peut donc pas se reproduire) ; aucune somme
/// decimale en SQL (non traduite par SQLite, et inutile ici).
///
/// PERIMETRE : unites restreintes au perimetre de l'appelant AVANT la construction ; un filtre
/// d'unite hors perimetre rend « introuvable » (le filtre de route a deja repondu 403). Unites
/// lues : les actives, plus les desactivees qui portent une recette validee dans la periode.
/// </summary>
public sealed class DailyMatrixService(RaqmiDbContext dbContext) : IDailyMatrixService
{
    private const string OutOfScope = "Unité hôtelière introuvable ou hors de votre périmètre.";

    public async Task<ApplicationResult<DailyMatrixResponse>> GetMatrixAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (DailyMatrixWindows.Validate(from, to) is { } error)
        {
            return ApplicationResult<DailyMatrixResponse>.Validation(error);
        }

        var revenues = await dbContext.Set<DailyRevenue>()
            .AsNoTracking()
            .Where(revenue => revenue.Status == DailyRevenueStatus.Validated
                && revenue.BusinessDate >= from
                && revenue.BusinessDate <= to)
            .Select(revenue => new DailyMatrixFact(
                revenue.HotelUnitCode,
                revenue.BusinessDate,
                revenue.Accommodation + revenue.Food + revenue.Beverage + revenue.Other))
            .ToArrayAsync(cancellationToken);

        var receipts = await dbContext.Set<CashReceipt>()
            .AsNoTracking()
            .Where(receipt => receipt.Status == ReceiptStatus.Confirmed
                && receipt.ReceiptDate >= from
                && receipt.ReceiptDate <= to)
            .Select(receipt => new DailyMatrixFact(receipt.HotelUnitCode, receipt.ReceiptDate, receipt.Amount))
            .ToArrayAsync(cancellationToken);

        var withRevenue = revenues.Select(fact => fact.HotelUnitCode).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var roster = await dbContext.Set<HotelUnit>()
            .AsNoTracking()
            .Where(unit => unit.IsActive || withRevenue.Contains(unit.Code))
            .ToArrayAsync(cancellationToken);

        var units = roster
            .Where(unit => scope.Allows(unit.Code))
            .OrderBy(unit => unit.DisplayOrder)
            .ThenBy(unit => unit.Name)
            .Select(unit => new DailyMatrixUnit(unit.Code, unit.Name, unit.IsActive))
            .ToArray();

        var filter = string.IsNullOrWhiteSpace(hotelUnitCode) ? null : hotelUnitCode.Trim().ToUpperInvariant();

        if (filter is not null)
        {
            units = units.Where(unit => string.Equals(unit.Code, filter, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (units.Length == 0)
            {
                return ApplicationResult<DailyMatrixResponse>.NotFound(OutOfScope);
            }
        }

        return ApplicationResult<DailyMatrixResponse>.Success(DailyMatrixBuilder.Build(
            from,
            to,
            filter is null ? null : units[0].Code,
            filter is null && scope.IsGlobal,
            units,
            revenues,
            receipts));
    }
}
