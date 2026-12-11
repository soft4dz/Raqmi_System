using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Fiscalite;

namespace RaqmiSystem.Infrastructure.Fiscalite;

/// <summary>
/// Signed totals of the VAT sales register over a date range. Amounts are stored positive (the
/// register entry refuses a negative one), so the movement type carries the sign: a sale adds, a
/// credit note (<see cref="VatMovementType.Avoir"/>) SUBTRACTS. Summing the raw columns would count
/// a credit note as extra turnover and extra VAT collected. The monthly declaration and the annual
/// fiscal return both read the register through this single helper so they can never disagree.
/// </summary>
internal static class VatSalesTotals
{
    public static async Task<(decimal BaseHt, decimal VatAmount)> SumAsync(
        IQueryable<VatSalesRegisterEntry> entries, DateOnly start, DateOnly end, CancellationToken cancellationToken)
    {
        var period = entries.Where(entry => entry.PieceDate >= start && entry.PieceDate <= end);

        var baseHt = await period
            .SumAsync(entry => (decimal?)(entry.Type == VatMovementType.Avoir ? -entry.BaseHt : entry.BaseHt), cancellationToken) ?? 0m;

        var vatAmount = await period
            .SumAsync(entry => (decimal?)(entry.Type == VatMovementType.Avoir ? -entry.VatAmount : entry.VatAmount), cancellationToken) ?? 0m;

        return (baseHt, vatAmount);
    }
}
