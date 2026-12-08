using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Accounting;

/// <summary>
/// Bilan et compte de resultat SCF. LA SOURCE EST LA BALANCE, ET RIEN D'AUTRE : memes ecritures
/// (comptabilisees seulement), memes bornes. Un etat financier qui relirait les lignes par un autre
/// chemin finirait par contredire la balance qu'un comptable a sous les yeux.
/// </summary>
public sealed class FinancialStatementService(RaqmiDbContext db, IAccountingService accounting) : IFinancialStatementService
{
    public async Task<BalanceSheetResponse> GetBalanceSheetAsync(DateOnly asOf, CancellationToken ct)
    {
        var balance = await accounting.GetTrialBalanceAsync(null, asOf, ct);
        var sheet = ScfStatementBuilder.BalanceSheet(asOf, ToBalances(balance));

        // Le resultat inscrit au passif est le cumul des classes 6 et 7 non soldees. Si des
        // exercices anterieurs n'ont pas ete clotures (affectation du resultat), il les contient :
        // le dire plutot que de presenter un « resultat de l'exercice » qui n'en est pas un.
        var year = await db.FiscalYears.AsNoTracking()
            .Where(current => asOf >= current.StartsOn && asOf <= current.EndsOn)
            .Select(current => new { current.StartsOn })
            .SingleOrDefaultAsync(ct);

        if (year is not null)
        {
            var before = await accounting.GetTrialBalanceAsync(null, year.StartsOn.AddDays(-1), ct);
            var carried = ScfStatementBuilder.Result(ToBalances(before));

            if (carried != 0m)
            {
                sheet = sheet with
                {
                    Warnings = sheet.Warnings
                        .Append($"Le résultat présenté inclut {carried:N2} issus d'exercices antérieurs dont les comptes de "
                            + "gestion n'ont pas été soldés (affectation du résultat non passée).")
                        .ToList()
                };
            }
        }

        return sheet;
    }

    public async Task<IncomeStatementResponse> GetIncomeStatementAsync(DateOnly? from, DateOnly to, CancellationToken ct)
    {
        // Sans date de debut : depuis l'ouverture de l'exercice qui contient la date de fin.
        if (from is null)
        {
            from = await db.FiscalYears.AsNoTracking()
                .Where(current => to >= current.StartsOn && to <= current.EndsOn)
                .Select(current => (DateOnly?)current.StartsOn)
                .SingleOrDefaultAsync(ct);
        }

        var balance = await accounting.GetTrialBalanceAsync(from, to, ct);

        return ScfStatementBuilder.IncomeStatement(from, to, ToBalances(balance));
    }

    private static List<AccountBalance> ToBalances(TrialBalanceResponse balance) => balance.Rows
        .Select(row => new AccountBalance(row.AccountCode, row.TotalDebit, row.TotalCredit))
        .ToList();
}
