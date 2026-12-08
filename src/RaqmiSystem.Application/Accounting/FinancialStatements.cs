namespace RaqmiSystem.Application.Accounting;

/// <summary>Solde d'un compte, tel que la balance le donne : debit et credit cumules.</summary>
public sealed record AccountBalance(string AccountCode, decimal Debit, decimal Credit)
{
    /// <summary>Debit - credit : positif = debiteur.</summary>
    public decimal Balance => Debit - Credit;
}

/// <summary>
/// Une rubrique du bilan. A l'actif : brut, amortissements et pertes de valeur, net. Au passif,
/// seul <paramref name="Net"/> a un sens (brut = net, amortissements = 0).
/// <paramref name="Accounts"/> liste les comptes qui la composent, pour qu'un comptable remonte
/// de la rubrique a la balance sans deviner la regle.
/// </summary>
public sealed record StatementLine(
    string Code,
    string Label,
    decimal Gross,
    decimal Depreciation,
    decimal Net,
    bool IsTotal,
    IReadOnlyList<string> Accounts);

public sealed record BalanceSheetResponse(
    DateOnly AsOf,
    bool PostedEntriesOnly,
    IReadOnlyList<StatementLine> Assets,
    IReadOnlyList<StatementLine> EquityAndLiabilities,
    decimal TotalAssets,
    decimal TotalEquityAndLiabilities,
    bool IsBalanced,
    IReadOnlyList<string> Warnings);

public sealed record IncomeStatementResponse(
    DateOnly? From,
    DateOnly To,
    bool PostedEntriesOnly,
    IReadOnlyList<StatementLine> Lines,
    decimal NetResult,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Bilan et compte de resultat au format du Systeme comptable financier (SCF, loi 07-11 et arrete
/// du 26 juillet 2008), calcules a partir des soldes de la balance.
///
/// C'EST UNE PRESENTATION SIMPLIFIEE, ET ELLE LE DIT. Le classement suit les racines de comptes de
/// la nomenclature SCF (deux premiers chiffres, trois pour les impots sur le resultat) ; il ne
/// remplace pas la liasse fiscale ni le jugement d'un expert-comptable : reclassements
/// courant / non courant des emprunts, impots differes, ecarts d'equivalence ne sont pas
/// traites. Voir docs/modules/ecritures-automatiques.md.
///
/// L'EQUILIBRE EST STRUCTUREL. Chaque compte des classes 1 a 5 tombe d'un seul cote, les classes
/// 6 et 7 forment le resultat inscrit au passif : si la balance est equilibree, le bilan l'est.
/// <see cref="BalanceSheetResponse.IsBalanced"/> faux signale donc une balance alteree, pas une
/// erreur de presentation.
/// </summary>
public static class ScfStatementBuilder
{
    private sealed record Rubric(string Code, string Label, Func<string, bool> Matches);

    public static BalanceSheetResponse BalanceSheet(DateOnly asOf, IReadOnlyCollection<AccountBalance> balances)
    {
        var warnings = new List<string>();
        var rows = balances.Where(row => row.Balance != 0m).ToList();

        foreach (var orphan in rows.Where(row => ClassOf(row.AccountCode) is < 1 or > 7))
        {
            warnings.Add($"Compte {orphan.AccountCode} hors des classes 1 à 7 : non repris au bilan.");
        }

        var result = Result(rows);

        // ------------------------------------------------------------------ Actif
        // Racines brutes et racines d'amortissement / perte de valeur (credit) qui s'y imputent.
        var assets = new List<StatementLine>
        {
            AssetLine("AI", "Immobilisations incorporelles", rows,
                code => Starts(code, "20"), code => Starts(code, "280", "290")),
            AssetLine("AC", "Immobilisations corporelles et en cours", rows,
                // Rubrique d'accueil de la classe 2 : tout compte qui n'est ni incorporel ni
                // financier y tombe, pour qu'aucun solde ne sorte du bilan sans le dire.
                code => ClassOf(code) == 2 && !Starts(code, "20", "26", "27", "28", "29"),
                code => Starts(code, "28", "29") && !Starts(code, "280", "290", "296", "297")),
            AssetLine("AF", "Immobilisations financières", rows,
                code => Starts(code, "26", "27"), code => Starts(code, "296", "297")),
            AssetLine("AS", "Stocks et en cours", rows,
                code => ClassOf(code) == 3 && !Starts(code, "39"), code => Starts(code, "39")),
            AssetLine("AR", "Clients", rows,
                code => Starts(code, "41") && Debtor(rows, code), code => Starts(code, "491")),
            AssetLine("AD", "Autres débiteurs, impôts et assimilés", rows,
                code => ClassOf(code) == 4 && !Starts(code, "41", "49") && Debtor(rows, code),
                code => Starts(code, "49") && !Starts(code, "491")),
            AssetLine("AT", "Trésorerie", rows,
                code => ClassOf(code) == 5 && !Starts(code, "59") && Debtor(rows, code), code => Starts(code, "59"))
        };

        var totalAssets = assets.Sum(line => line.Net);
        assets.Add(new StatementLine("TA", "TOTAL ACTIF", assets.Sum(line => line.Gross), assets.Sum(line => line.Depreciation), totalAssets, true, []));

        // ----------------------------------------------------------------- Passif
        var liabilities = new List<StatementLine>
        {
            LiabilityLine("CP", "Capitaux propres (hors résultat)", rows, code => ClassOf(code) == 1 && !Starts(code, "15", "16", "17")),
            new("RE", "Résultat net de l'exercice", result, 0m, result, false, ["6", "7"]),
            LiabilityLine("PN", "Passifs non courants (provisions, emprunts et dettes financières)", rows, code => Starts(code, "15", "16", "17")),
            LiabilityLine("PF", "Fournisseurs et comptes rattachés", rows, code => Starts(code, "40") && !Debtor(rows, code)),
            LiabilityLine("PI", "Impôts", rows, code => Starts(code, "44") && !Debtor(rows, code)),
            LiabilityLine("PA", "Autres dettes", rows, code => ClassOf(code) == 4 && !Starts(code, "40", "44", "49") && !Debtor(rows, code)),
            LiabilityLine("PT", "Trésorerie passif", rows, code => ClassOf(code) == 5 && !Starts(code, "59") && !Debtor(rows, code))
        };

        var totalLiabilities = liabilities.Sum(line => line.Net);
        liabilities.Add(new StatementLine("TP", "TOTAL PASSIF", totalLiabilities, 0m, totalLiabilities, true, []));

        if (totalAssets != totalLiabilities)
        {
            warnings.Add(
                $"Bilan déséquilibré de {totalAssets - totalLiabilities:N2} : la balance elle-même ne l'est pas, "
                + "ce qui ne se produit que si des écritures ont été modifiées hors du module.");
        }

        return new BalanceSheetResponse(asOf, true, assets, liabilities, totalAssets, totalLiabilities, totalAssets == totalLiabilities, warnings);
    }

    public static IncomeStatementResponse IncomeStatement(DateOnly? from, DateOnly to, IReadOnlyCollection<AccountBalance> balances)
    {
        var rows = balances.Where(row => row.Balance != 0m && ClassOf(row.AccountCode) is 6 or 7).ToList();
        var lines = new List<StatementLine>();
        var used = new HashSet<string>(StringComparer.Ordinal);

        // Produits : credit - debit. Charges : debit - credit, presentees en positif et retranchees.
        decimal Product(string code, string label, params string[] roots) => Add(code, label, roots, sign: -1m);
        decimal Charge(string code, string label, params string[] roots) => Add(code, label, roots, sign: 1m);

        decimal Add(string code, string label, string[] roots, decimal sign)
        {
            var matched = rows.Where(row => Starts(row.AccountCode, roots) && !used.Contains(row.AccountCode)).ToList();
            matched.ForEach(row => used.Add(row.AccountCode));
            var amount = sign * matched.Sum(row => row.Balance);
            lines.Add(new StatementLine(code, label, amount, 0m, amount, false, matched.Select(row => row.AccountCode).ToList()));
            return amount;
        }

        void Total(string code, string label, decimal amount) =>
            lines.Add(new StatementLine(code, label, amount, 0m, amount, true, []));

        // Les impots sur le resultat (69) se lisent avant les charges extraordinaires (67) : ils
        // sont pris d'abord par leur racine a trois chiffres.
        var turnover = Product("70", "Chiffre d'affaires", "70");
        var stockVariation = Product("72", "Variation stocks produits finis et en cours", "72");
        var ownWork = Product("73", "Production immobilisée", "73");
        var grants = Product("74", "Subventions d'exploitation", "74");
        var production = turnover + stockVariation + ownWork + grants;
        Total("I", "I - PRODUCTION DE L'EXERCICE", production);

        var purchases = Charge("60", "Achats consommés", "60");
        var services = Charge("61-62", "Services extérieurs et autres consommations", "61", "62");
        var consumption = purchases + services;
        Total("II", "II - CONSOMMATION DE L'EXERCICE", consumption);

        var addedValue = production - consumption;
        Total("III", "III - VALEUR AJOUTÉE D'EXPLOITATION (I - II)", addedValue);

        var staff = Charge("63", "Charges de personnel", "63");
        var taxes = Charge("64", "Impôts, taxes et versements assimilés", "64");
        var ebitda = addedValue - staff - taxes;
        Total("IV", "IV - EXCÉDENT BRUT D'EXPLOITATION", ebitda);

        var otherProducts = Product("75", "Autres produits opérationnels", "75");
        var otherCharges = Charge("65", "Autres charges opérationnelles", "65");
        var allowances = Charge("68", "Dotations aux amortissements, provisions et pertes de valeur", "68");
        var writeBacks = Product("78", "Reprise sur pertes de valeur et provisions", "78");
        var operating = ebitda + otherProducts - otherCharges - allowances + writeBacks;
        Total("V", "V - RÉSULTAT OPÉRATIONNEL", operating);

        var financialProducts = Product("76", "Produits financiers", "76");
        var financialCharges = Charge("66", "Charges financières", "66");
        var financial = financialProducts - financialCharges;
        Total("VI", "VI - RÉSULTAT FINANCIER", financial);

        var beforeTax = operating + financial;
        Total("VII", "VII - RÉSULTAT ORDINAIRE AVANT IMPÔTS (V + VI)", beforeTax);

        var currentTax = Charge("695-698", "Impôts exigibles sur résultats ordinaires", "695", "698");
        var deferredTax = Charge("692-693", "Impôts différés (variations) sur résultats ordinaires", "692", "693");
        var otherTax = Charge("69", "Autres impôts sur les résultats", "69");
        var ordinary = beforeTax - currentTax - deferredTax - otherTax;
        Total("VIII", "VIII - RÉSULTAT NET DES ACTIVITÉS ORDINAIRES", ordinary);

        var extraordinaryProducts = Product("77", "Éléments extraordinaires (produits)", "77");
        var extraordinaryCharges = Charge("67", "Éléments extraordinaires (charges)", "67");
        var extraordinary = extraordinaryProducts - extraordinaryCharges;
        Total("IX", "IX - RÉSULTAT EXTRAORDINAIRE", extraordinary);

        var net = ordinary + extraordinary;
        Total("X", "X - RÉSULTAT NET DE L'EXERCICE", net);

        var warnings = new List<string>();
        var unclassified = rows.Where(row => !used.Contains(row.AccountCode)).Select(row => row.AccountCode).ToList();

        if (unclassified.Count > 0)
        {
            // 71 (production stockee hors 72), 79... : une racine que la presentation ne range pas
            // n'est pas avalee en silence, elle est nommee - et le resultat net reste juste.
            var rest = rows.Where(row => !used.Contains(row.AccountCode)).Sum(row => -row.Balance);
            net += rest;
            lines[^1] = lines[^1] with { Gross = net, Net = net };
            warnings.Add($"Comptes non rangés dans une rubrique, mais repris au résultat net : {string.Join(", ", unclassified)}.");
        }

        return new IncomeStatementResponse(from, to, true, lines, net, warnings);
    }

    /// <summary>Resultat de la periode : produits (7) moins charges (6), soit l'oppose du solde des deux classes.</summary>
    public static decimal Result(IEnumerable<AccountBalance> balances) =>
        -balances.Where(row => ClassOf(row.AccountCode) is 6 or 7).Sum(row => row.Balance);

    private static StatementLine AssetLine(
        string code,
        string label,
        IReadOnlyCollection<AccountBalance> rows,
        Func<string, bool> gross,
        Func<string, bool> depreciation)
    {
        var grossRows = rows.Where(row => gross(row.AccountCode) && !depreciation(row.AccountCode)).ToList();
        var depreciationRows = rows.Where(row => depreciation(row.AccountCode)).ToList();
        var grossAmount = grossRows.Sum(row => row.Balance);

        // Un amortissement est crediteur : son solde negatif devient une deduction positive.
        var depreciationAmount = -depreciationRows.Sum(row => row.Balance);

        return new StatementLine(
            code,
            label,
            grossAmount,
            depreciationAmount,
            grossAmount - depreciationAmount,
            false,
            grossRows.Concat(depreciationRows).Select(row => row.AccountCode).ToList());
    }

    private static StatementLine LiabilityLine(
        string code,
        string label,
        IReadOnlyCollection<AccountBalance> rows,
        Func<string, bool> matches)
    {
        var matched = rows.Where(row => matches(row.AccountCode)).ToList();
        var amount = -matched.Sum(row => row.Balance);

        return new StatementLine(code, label, amount, 0m, amount, false, matched.Select(row => row.AccountCode).ToList());
    }

    /// <summary>Classe 4 et 5 : un compte va a l'actif s'il est debiteur, au passif s'il est crediteur.</summary>
    private static bool Debtor(IReadOnlyCollection<AccountBalance> rows, string code) =>
        rows.Where(row => row.AccountCode == code).Sum(row => row.Balance) > 0m;

    private static bool Starts(string code, params string[] roots) =>
        roots.Any(root => code.StartsWith(root, StringComparison.Ordinal));

    private static int ClassOf(string code) =>
        code.Length > 0 && char.IsAsciiDigit(code[0]) ? code[0] - '0' : 0;
}
