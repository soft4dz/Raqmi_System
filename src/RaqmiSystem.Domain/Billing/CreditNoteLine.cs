namespace RaqmiSystem.Domain.Billing;

/// <summary>
/// Ligne d'une facture d'avoir : la part creditee d'UNE ligne de la facture d'origine. La
/// designation, le prix unitaire, le taux et le code article sont recopies de la ligne d'origine
/// (l'avoir corrige ce qui a ete facture, au prix ou cela l'a ete) ; seule la quantite peut etre
/// inferieure. Les montants sont stockes positifs : c'est la nature du document - un avoir - qui
/// porte le signe, comme au registre TVA.
/// </summary>
public sealed class CreditNoteLine
{
    private CreditNoteLine()
    {
    }

    internal CreditNoteLine(
        int lineNumber,
        InvoiceLine originalLine,
        decimal quantity,
        decimal lineTotalExclVat,
        decimal vatAmount)
    {
        ArgumentNullException.ThrowIfNull(originalLine);

        LineNumber = lineNumber;
        OriginalLineId = originalLine.Id;
        OriginalLineNumber = originalLine.LineNumber;
        Designation = originalLine.Designation;
        ArticleCode = originalLine.ArticleCode;
        Quantity = quantity;
        UnitPrice = originalLine.UnitPrice;
        VatRate = originalLine.VatRate;
        LineTotalExclVat = lineTotalExclVat;
        VatAmount = vatAmount;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CreditNoteId { get; private set; }

    public int LineNumber { get; private set; }

    /// <summary>Ligne de la facture d'origine qui est creditee (identifiant stable).</summary>
    public Guid OriginalLineId { get; private set; }

    /// <summary>Numero de la ligne d'origine, imprime sur l'avoir pour que le client s'y retrouve.</summary>
    public int OriginalLineNumber { get; private set; }

    public string Designation { get; private set; } = string.Empty;

    public string? ArticleCode { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal VatRate { get; private set; }

    public decimal LineTotalExclVat { get; private set; }

    public decimal VatAmount { get; private set; }

    public decimal LineTotalInclVat => LineTotalExclVat + VatAmount;
}
