using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// La matrice journaliere jour x unite (portage de la page 2 du rapport PDF et de l'export Excel
/// de Hotel Metrics) : une ligne par jour de la periode, pour chaque unite le CA VALIDE et les
/// encaissements CONFIRMES du jour, puis les colonnes de total et la ligne de total.
///
/// Une case sans recette validee (ou sans encaissement confirme) est null - « — » a l'export,
/// jamais zero : un jour non saisi n'est pas un jour sans chiffre d'affaires. Un total ne vaut
/// null que si TOUTES les cases qu'il additionne sont vides.
///
/// <see cref="ReceiptsWithheld"/> : encaissements retenus faute de lecture de la tresorerie
/// (<see cref="PilotageFigureAccess"/>) ; l'export omet alors leurs colonnes et le dit.
/// </summary>
public sealed record DailyMatrixResponse(
    DateOnly From,
    DateOnly To,
    string? HotelUnitCode,
    bool IsGroupWide,
    IReadOnlyCollection<DailyMatrixUnit> Units,
    IReadOnlyCollection<DailyMatrixRow> Rows,
    DailyMatrixRow Totals,
    bool ReceiptsWithheld = false);

public sealed record DailyMatrixUnit(string Code, string Name, bool IsActive);

/// <summary>
/// Une ligne : un jour (ou la ligne de total, <see cref="Date"/> null), une case par unite dans
/// l'ordre de <see cref="DailyMatrixResponse.Units"/>, et les totaux de la ligne.
/// </summary>
public sealed record DailyMatrixRow(
    DateOnly? Date,
    IReadOnlyList<DailyMatrixCell> Cells,
    decimal? RevenueTotal,
    decimal? ReceiptsTotal);

public sealed record DailyMatrixCell(decimal? Revenue, decimal? Receipts);

/// <summary>Une recette validee ou un encaissement confirme, deja filtre par statut : un montant d'une unite un jour.</summary>
public sealed record DailyMatrixFact(string HotelUnitCode, DateOnly Date, decimal Amount);

/// <summary>Les bornes et la periode par defaut de la matrice.</summary>
public static class DailyMatrixWindows
{
    /// <summary>Taille maximale de la periode (une annee bissextile).</summary>
    public const int MaxDays = 366;

    /// <summary>Le mois en cours jusqu'a la veille (jour metier d'Alger) : le 1er du mois de la veille a la veille.</summary>
    public static DirectionalWindow Default(DateOnly today)
    {
        var yesterday = today.AddDays(-1);
        return new DirectionalWindow(new DateOnly(yesterday.Year, yesterday.Month, 1), yesterday);
    }

    /// <summary>Null si la periode est valable, le message de refus (400) sinon.</summary>
    public static string? Validate(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            return "The from date cannot be after the to date.";
        }

        return to.DayNumber - from.DayNumber + 1 > MaxDays
            ? $"The daily matrix cannot exceed {MaxDays} days."
            : null;
    }
}

/// <summary>
/// Construit la matrice en memoire pure. Les faits recus sont DEJA filtres par statut (Validee,
/// Confirme) ; le constructeur ne lit que les unites de <paramref name="units"/> et les jours de
/// la periode - un fait hors perimetre ou hors fenetre est ignore.
/// </summary>
public static class DailyMatrixBuilder
{
    public static DailyMatrixResponse Build(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        bool isGroupWide,
        IReadOnlyCollection<DailyMatrixUnit> units,
        IReadOnlyCollection<DailyMatrixFact> validatedRevenues,
        IReadOnlyCollection<DailyMatrixFact> confirmedReceipts)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(validatedRevenues);
        ArgumentNullException.ThrowIfNull(confirmedReceipts);

        var ordered = units.ToArray();
        var index = ordered
            .Select((unit, position) => (unit.Code, position))
            .ToDictionary(pair => pair.Code, pair => pair.position, StringComparer.OrdinalIgnoreCase);

        var revenue = Aggregate(validatedRevenues, index, from, to);
        var receipts = Aggregate(confirmedReceipts, index, from, to);

        var rows = new List<DailyMatrixRow>(to.DayNumber - from.DayNumber + 1);

        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var cells = new DailyMatrixCell[ordered.Length];

            for (var position = 0; position < ordered.Length; position++)
            {
                cells[position] = new DailyMatrixCell(
                    revenue.GetValueOrDefault((position, day)),
                    receipts.GetValueOrDefault((position, day)));
            }

            rows.Add(new DailyMatrixRow(day, cells, Sum(cells.Select(cell => cell.Revenue)), Sum(cells.Select(cell => cell.Receipts))));
        }

        var totals = new DailyMatrixCell[ordered.Length];

        for (var position = 0; position < ordered.Length; position++)
        {
            totals[position] = new DailyMatrixCell(
                Sum(rows.Select(row => row.Cells[position].Revenue)),
                Sum(rows.Select(row => row.Cells[position].Receipts)));
        }

        return new DailyMatrixResponse(
            from,
            to,
            hotelUnitCode,
            isGroupWide,
            ordered,
            rows,
            new DailyMatrixRow(null, totals, Sum(totals.Select(cell => cell.Revenue)), Sum(totals.Select(cell => cell.Receipts))));
    }

    private static Dictionary<(int Position, DateOnly Day), decimal?> Aggregate(
        IReadOnlyCollection<DailyMatrixFact> facts,
        Dictionary<string, int> index,
        DateOnly from,
        DateOnly to)
    {
        var result = new Dictionary<(int, DateOnly), decimal?>();

        foreach (var fact in facts)
        {
            if (fact.Date < from || fact.Date > to || !index.TryGetValue(fact.HotelUnitCode, out var position))
            {
                continue;
            }

            var key = (position, fact.Date);
            result[key] = (result.GetValueOrDefault(key) ?? 0m) + fact.Amount;
        }

        foreach (var key in result.Keys.ToArray())
        {
            result[key] = KpiMath.Round(result[key]);
        }

        return result;
    }

    /// <summary>La somme des cases renseignees ; null si aucune ne l'est (jamais un zero invente).</summary>
    private static decimal? Sum(IEnumerable<decimal?> values)
    {
        decimal? total = null;

        foreach (var value in values)
        {
            if (value is { } amount)
            {
                total = (total ?? 0m) + amount;
            }
        }

        return KpiMath.Round(total);
    }
}

/// <summary>La matrice jour x unite (lecture pure, restreinte au perimetre d'unites de l'appelant).</summary>
public interface IDailyMatrixService
{
    Task<ApplicationResult<DailyMatrixResponse>> GetMatrixAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken);
}

/// <summary>Rend la matrice (Excel ou PDF) et le rapport quotidien J-1 (PDF d'une page).</summary>
public interface IDailyPilotageExporter
{
    DirectionalExportFile ExportMatrix(DailyMatrixResponse matrix, DirectionalExportFormat format, DateTimeOffset generatedAt);

    DirectionalExportFile RenderDailyReport(DailyReportResponse report, DateTimeOffset generatedAt);
}
