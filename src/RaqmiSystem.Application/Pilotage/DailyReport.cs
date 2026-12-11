using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le rapport quotidien J-1 (une page A4), porte du « Rapport quotidien des performances
/// consolidées » de Hotel Metrics avec les regles de Raqmi System :
/// - seul le CA VALIDE compte (Hotel Metrics comptait toute declaration) ;
/// - la realisation divise par le budget A DATE de la periode (mois a date, annee a date), jamais
///   par l'objectif annuel ;
/// - les encaissements sont ceux confirmes, jamais multiplies par une jointure ;
/// - occupation, ADR et RevPAR viennent du realise (moteur KPI), jamais des objectifs.
///
/// Le rapport est COMPOSE a partir de trois lectures du tableau directionnel (jour, mois a date,
/// annee a date) deja calculees et deja filtrees par droits et par perimetre : il n'a aucune
/// definition propre. Toute valeur absente est null (« — » a l'impression), jamais zero.
/// </summary>
public sealed record DailyReportResponse(
    DateOnly Date,
    string? HotelUnitCode,
    int UnitCount,
    bool ReceiptsWithheld,
    IReadOnlyCollection<DailyReportFigure> DayFigures,
    IReadOnlyCollection<DailyReportCumulative> Cumulative,
    IReadOnlyCollection<DailyReportUnitRow> Units,
    IReadOnlyCollection<DirectionalAlert> Alerts);

/// <summary>
/// Un chiffre du jour face a J-7 et a N-1. Pour un montant, l'ecart est relatif (%) ; pour un taux
/// (<see cref="DirectionalValueKind.Percent"/>), c'est une difference en points.
/// </summary>
public sealed record DailyReportFigure(
    string Code,
    string Label,
    DirectionalValueKind Kind,
    decimal? Value,
    decimal? WeekBeforeValue,
    decimal? WeekBeforeChange,
    decimal? PreviousYearValue,
    decimal? PreviousYearChange,
    bool Withheld,
    IReadOnlyCollection<string> Notes);

/// <summary>Un cumul (mois a date, annee a date) face au budget a date de la meme fenetre et a N-1.</summary>
public sealed record DailyReportCumulative(
    string Label,
    DateOnly From,
    DateOnly To,
    decimal? Revenue,
    bool RevenuePartial,
    decimal? BudgetToDate,
    decimal? AchievementPercent,
    decimal? PreviousYearRevenue,
    decimal? PreviousYearChangePercent,
    decimal? Receipts,
    decimal? CollectionRatePercent,
    IReadOnlyCollection<string> Notes);

/// <summary>
/// Une unite : etat de la saisie de J-1, CA valide du jour, cumul du mois, realisation du budget a
/// date du mois, encaissements confirmes du mois et taux d'encaissement du mois.
/// </summary>
public sealed record DailyReportUnitRow(
    string HotelUnitCode,
    string HotelUnitName,
    bool IsActive,
    DirectionalEntryState EntryState,
    decimal? DayRevenue,
    decimal? MonthRevenue,
    decimal? MonthBudgetToDate,
    decimal? MonthAchievementPercent,
    decimal? MonthReceipts,
    decimal? MonthCollectionRatePercent);

/// <summary>Compose le rapport J-1 a partir des trois lectures du tableau directionnel.</summary>
public static class DailyReportBuilder
{
    public const string CollectionRateCode = KpiCodes.CollectionRate;

    public static DailyReportResponse Build(
        DirectionalDashboardResponse day,
        DirectionalDashboardResponse monthToDate,
        DirectionalDashboardResponse yearToDate)
    {
        ArgumentNullException.ThrowIfNull(day);
        ArgumentNullException.ThrowIfNull(monthToDate);
        ArgumentNullException.ThrowIfNull(yearToDate);

        var cashTile = Tile(day, DirectionalTileCodes.CashIn);
        var withheld = cashTile?.Withheld == true || day.CollectionRate?.Withheld == true;

        var figures = new List<DailyReportFigure>();

        foreach (var code in new[] { DirectionalTileCodes.Revenue, DirectionalTileCodes.CashIn })
        {
            if (Tile(day, code) is { } tile)
            {
                figures.Add(FromTile(tile));
            }
        }

        figures.Add(FromRatio(day.CollectionRate, withheld));

        foreach (var code in new[] { DirectionalTileCodes.Occupancy, DirectionalTileCodes.Adr, DirectionalTileCodes.RevPar })
        {
            if (Tile(day, code) is { } tile)
            {
                figures.Add(FromTile(tile));
            }
        }

        var cumulative = new[]
        {
            Cumulate("Mois à date", monthToDate),
            Cumulate("Année à date", yearToDate)
        };

        var monthRows = monthToDate.Units.ToDictionary(row => row.HotelUnitCode, StringComparer.OrdinalIgnoreCase);
        var dayRows = day.Units.ToDictionary(row => row.HotelUnitCode, StringComparer.OrdinalIgnoreCase);

        var codes = monthToDate.Units.Select(row => row.HotelUnitCode)
            .Concat(day.Units.Select(row => row.HotelUnitCode))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var units = codes
            .Select(code =>
            {
                var dayRow = dayRows.GetValueOrDefault(code);
                var monthRow = monthRows.GetValueOrDefault(code);
                var reference = monthRow ?? dayRow!;

                return new DailyReportUnitRow(
                    reference.HotelUnitCode,
                    reference.HotelUnitName,
                    reference.IsActive,
                    dayRow?.EntryState ?? DirectionalEntryState.Missing,
                    dayRow?.ValidatedRevenue,
                    monthRow?.ValidatedRevenue,
                    monthRow?.BudgetToDateTarget,
                    monthRow?.BudgetToDateAchievementPercent,
                    withheld ? null : monthRow?.ConfirmedReceipts,
                    withheld ? null : monthRow?.CollectionRatePercent);
            })
            .ToArray();

        return new DailyReportResponse(
            day.BusinessDate,
            day.HotelUnitCode,
            day.UnitCount,
            withheld,
            figures,
            cumulative,
            units,
            day.Alerts);
    }

    private static DirectionalTile? Tile(DirectionalDashboardResponse dashboard, string code) =>
        dashboard.Tiles.FirstOrDefault(tile => tile.Code == code);

    private static DailyReportFigure FromTile(DirectionalTile tile)
    {
        var percent = tile.Kind == DirectionalValueKind.Percent;

        return new DailyReportFigure(
            tile.Code,
            tile.Label,
            tile.Kind,
            tile.Value,
            tile.ComparisonValue,
            percent ? KpiMath.Difference(tile.ComparisonValue, tile.Value) : tile.ComparisonVariancePercent,
            tile.PreviousYearValue,
            percent ? KpiMath.Difference(tile.PreviousYearValue, tile.Value) : tile.PreviousYearVariancePercent,
            tile.Withheld,
            tile.Notes);
    }

    private static DailyReportFigure FromRatio(PilotageRatio? ratio, bool withheld)
    {
        if (ratio is null || withheld)
        {
            return new DailyReportFigure(CollectionRateCode, "Taux d'encaissement", DirectionalValueKind.Percent, null, null, null, null, null, withheld, ratio?.Notes ?? []);
        }

        return new DailyReportFigure(
            CollectionRateCode,
            "Taux d'encaissement",
            DirectionalValueKind.Percent,
            ratio.Value,
            ratio.ComparisonValue,
            KpiMath.Difference(ratio.ComparisonValue, ratio.Value),
            ratio.PreviousYearValue,
            KpiMath.Difference(ratio.PreviousYearValue, ratio.Value),
            false,
            ratio.Notes);
    }

    private static DailyReportCumulative Cumulate(string label, DirectionalDashboardResponse dashboard)
    {
        var revenue = Tile(dashboard, DirectionalTileCodes.Revenue);
        var cash = Tile(dashboard, DirectionalTileCodes.CashIn);
        var budget = dashboard.BudgetToDate;
        var notes = new List<string>();

        if (revenue is not null)
        {
            notes.AddRange(revenue.Notes);
        }

        if (budget is not null)
        {
            notes.AddRange(budget.Notes);
        }

        return new DailyReportCumulative(
            label,
            dashboard.From,
            dashboard.To,
            revenue?.Value,
            revenue?.Quality == KpiQuality.Partial,
            budget?.Target,
            budget?.AchievementPercent,
            revenue?.PreviousYearValue,
            revenue?.PreviousYearVariancePercent,
            cash is { Withheld: false } ? cash.Value : null,
            dashboard.CollectionRate is { Withheld: false } rate ? rate.Value : null,
            notes.Distinct(StringComparer.Ordinal).ToArray());
    }
}
