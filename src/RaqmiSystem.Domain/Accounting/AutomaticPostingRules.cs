using System.Globalization;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Domain.Accounting;

/// <summary>Une ligne d'ecriture telle que les regles la produisent.</summary>
public sealed record PostingRuleLine(string AccountCode, string Label, decimal Debit, decimal Credit);

/// <summary>Ventilation d'une piece de vente : une entree par taux de TVA.</summary>
public sealed record VatBreakdown(decimal VatRate, decimal ExclVat, decimal Vat);

/// <summary>
/// Ce que les regles produisent pour une piece : le journal, les lignes, et ce qui empeche de les
/// ecrire. <see cref="Blocking"/> non vide = la piece reste EN ATTENTE, rien n'est ecrit.
/// </summary>
public sealed record PostingDraft(string? JournalCode, IReadOnlyList<PostingRuleLine> Lines, IReadOnlyList<string> Blocking)
{
    public decimal TotalDebit => Lines.Sum(line => line.Debit);

    public decimal TotalCredit => Lines.Sum(line => line.Credit);

    public bool IsBalanced => Lines.Count >= 2 && TotalDebit == TotalCredit && TotalDebit > 0m;

    public bool CanBeWritten => Blocking.Count == 0 && IsBalanced;
}

/// <summary>
/// Les regles de comptabilisation automatique, sans base ni service : des pieces en entree, des
/// lignes d'ecriture en sortie. Elles se testent seules, et l'apercu comme la generation passent
/// par elles - ce qui est montre est ce qui sera ecrit.
///
/// DEUX PRINCIPES.
///
/// 1. UN COMPTE ABSENT SUSPEND LA PIECE ET LE NOMME. Aucun defaut silencieux : poster le
///    chiffre d'affaires sans sa TVA donnerait une ecriture equilibree et fausse.
///
/// 2. L'EQUILIBRE EST VERIFIE ICI, AVANT TOUTE ECRITURE. La piece porte un total TTC et une
///    ventilation par taux calculee par un autre chemin ; s'ils different d'un centime, la piece
///    est suspendue plutot que de produire un brouillon impossible a comptabiliser.
/// </summary>
public static class AutomaticPostingRules
{
    /// <summary>
    /// Facture de vente (ou avoir, <paramref name="isCreditNote"/>) : client au debit du TTC,
    /// produits et TVA collectee au credit, par taux. L'avoir inverse les sens.
    /// </summary>
    public static PostingDraft Sales(
        SalesPostingScheme? scheme,
        string documentLabel,
        decimal totalInclVat,
        IReadOnlyCollection<VatBreakdown> breakdown,
        bool isCreditNote,
        decimal stampDutyRefund = 0m,
        string? stampDutyAccountCode = null)
    {
        var blocking = new List<string>();

        if (scheme is null)
        {
            blocking.Add("aucun schéma de comptabilisation des ventes pour l'unité ni pour le groupe");
            return new PostingDraft(null, [], blocking);
        }

        foreach (var missing in scheme.MissingAccountsFor(breakdown.Where(row => row.ExclVat != 0m || row.Vat != 0m).Select(row => row.VatRate)))
        {
            blocking.Add($"schéma des ventes incomplet : {missing} n'est pas renseigné");
        }

        var lines = new List<PostingRuleLine>();

        // Le tiers porte le TTC ; produits et TVA sont credites taux par taux. Pour un avoir tout
        // s'inverse : c'est la facture « a l'envers », au prorata de ce qui est credite.
        // Un avoir qui contre-passe un droit de timbre DEJA ENCAISSE rend ce droit au client : le
        // tiers est credite du TTC plus le droit, et le compte d'Etat qui l'avait recu est debite.
        lines.Add(Side(scheme.CustomerAccountCode, documentLabel, totalInclVat + stampDutyRefund, debit: !isCreditNote));

        if (stampDutyRefund > 0m)
        {
            if (!isCreditNote)
            {
                blocking.Add("un droit de timbre ne se rend que par un avoir");
            }

            if (string.IsNullOrWhiteSpace(stampDutyAccountCode))
            {
                blocking.Add("compte du droit de timbre non renseigné dans les réglages automatiques");
            }

            lines.Add(Side(stampDutyAccountCode ?? "?", $"{documentLabel} - droit de timbre", stampDutyRefund, debit: isCreditNote));
        }

        foreach (var row in breakdown.Where(row => row.ExclVat != 0m).OrderBy(row => row.VatRate))
        {
            lines.Add(Side(
                scheme.RevenueAccountFor(row.VatRate) ?? "?",
                $"{documentLabel} - HT {Rate(row.VatRate)}",
                row.ExclVat,
                debit: isCreditNote));
        }

        foreach (var row in breakdown.Where(row => row.VatRate > 0m && row.Vat != 0m).OrderBy(row => row.VatRate))
        {
            lines.Add(Side(
                scheme.VatAccountFor(row.VatRate) ?? "?",
                $"{documentLabel} - TVA {Rate(row.VatRate)}",
                row.Vat,
                debit: isCreditNote));
        }

        return Finish(scheme.JournalCode, lines, blocking);
    }

    /// <summary>
    /// Encaissement : tresorerie au debit, contrepartie au credit. La contrepartie est le compte
    /// client quand l'encaissement solde une facture, sinon le compte d'attente des reglages.
    /// </summary>
    public static PostingDraft Receipt(
        AutomaticPostingSettings settings,
        PaymentMethod method,
        decimal amount,
        string documentLabel,
        string? counterpartAccountCode,
        string missingCounterpartReason,
        decimal stampDuty = 0m)
    {
        var blocking = new List<string>();
        var journal = settings.JournalFor(method);
        var treasury = settings.TreasuryAccountFor(method);

        if (string.IsNullOrWhiteSpace(journal))
        {
            blocking.Add(method == PaymentMethod.Cash
                ? "journal de caisse non renseigné"
                : "journal de banque non renseigné");
        }

        if (string.IsNullOrWhiteSpace(treasury))
        {
            blocking.Add($"compte de trésorerie du mode « {MethodLabel(method)} » non renseigné");
        }

        if (string.IsNullOrWhiteSpace(counterpartAccountCode))
        {
            blocking.Add(missingCounterpartReason);
        }

        if (stampDuty < 0m || stampDuty > amount)
        {
            blocking.Add("droit de timbre incohérent avec le montant encaissé");
        }

        if (stampDuty > 0m && string.IsNullOrWhiteSpace(settings.StampDutyAccountCode))
        {
            blocking.Add("compte du droit de timbre non renseigné dans les réglages automatiques");
        }

        // La caisse recoit ce qui est REELLEMENT encaisse ; le client n'est credite que de ce qui
        // est impute a sa facture ; le droit de timbre percu en especes est dû a l'Etat.
        var lines = new List<PostingRuleLine>
        {
            new(treasury ?? "?", documentLabel, amount, 0m),
            new(counterpartAccountCode ?? "?", documentLabel, 0m, amount - Math.Max(stampDuty, 0m))
        };

        if (stampDuty > 0m)
        {
            lines.Add(new PostingRuleLine(settings.StampDutyAccountCode ?? "?", documentLabel + " - droit de timbre", 0m, stampDuty));
        }

        return Finish(journal, lines, blocking);
    }

    /// <summary>
    /// Facture fournisseur : charge HT et TVA deductible au debit, fournisseur au credit du TTC.
    /// Les montants sont ceux DECLARES par la facture - ce que l'etablissement doit.
    /// </summary>
    public static PostingDraft Purchase(
        AutomaticPostingSettings settings,
        string documentLabel,
        decimal exclVat,
        decimal vat)
    {
        var blocking = new List<string>();

        if (string.IsNullOrWhiteSpace(settings.PurchaseJournalCode))
        {
            blocking.Add("journal des achats non renseigné");
        }

        if (string.IsNullOrWhiteSpace(settings.SupplierAccountCode))
        {
            blocking.Add("compte fournisseurs non renseigné");
        }

        if (string.IsNullOrWhiteSpace(settings.PurchaseExpenseAccountCode))
        {
            blocking.Add("compte de charge des achats non renseigné");
        }

        if (vat != 0m && string.IsNullOrWhiteSpace(settings.PurchaseVatAccountCode))
        {
            blocking.Add("compte de TVA déductible non renseigné");
        }

        var lines = new List<PostingRuleLine>
        {
            new(settings.PurchaseExpenseAccountCode ?? "?", documentLabel + " - HT", exclVat, 0m)
        };

        if (vat != 0m)
        {
            lines.Add(new PostingRuleLine(settings.PurchaseVatAccountCode ?? "?", documentLabel + " - TVA déductible", vat, 0m));
        }

        lines.Add(new PostingRuleLine(settings.SupplierAccountCode ?? "?", documentLabel, 0m, exclVat + vat));

        return Finish(settings.PurchaseJournalCode, lines, blocking);
    }

    public static string MethodLabel(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "espèces",
        PaymentMethod.Card => "carte",
        PaymentMethod.Cheque => "chèque",
        PaymentMethod.BankTransfer => "virement",
        _ => method.ToString()
    };

    private static PostingDraft Finish(string? journal, List<PostingRuleLine> lines, List<string> blocking)
    {
        // Une ligne negative serait une ecriture « a l'envers » deguisee : on la retourne de cote
        // plutot que de l'ecrire, ce qui garde des montants positifs au debit comme au credit.
        var normalised = lines
            .Select(line => line.Debit < 0m || line.Credit < 0m
                ? line with { Debit = Math.Max(0m, line.Debit) + Math.Max(0m, -line.Credit), Credit = Math.Max(0m, line.Credit) + Math.Max(0m, -line.Debit) }
                : line)
            .Where(line => line.Debit != 0m || line.Credit != 0m)
            .ToList();

        var debit = normalised.Sum(line => line.Debit);
        var credit = normalised.Sum(line => line.Credit);

        if (debit != credit)
        {
            blocking.Add(
                $"écart de {(debit - credit).ToString("N2", CultureInfo.InvariantCulture)} entre le total de la pièce "
                + "et sa ventilation : l'écriture serait déséquilibrée");
        }

        if (debit == 0m)
        {
            blocking.Add("pièce de montant nul : rien à porter");
        }

        return new PostingDraft(journal, normalised, blocking);
    }

    private static PostingRuleLine Side(string account, string label, decimal amount, bool debit) =>
        debit ? new PostingRuleLine(account, label, amount, 0m) : new PostingRuleLine(account, label, 0m, amount);

    private static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + " %";
}
