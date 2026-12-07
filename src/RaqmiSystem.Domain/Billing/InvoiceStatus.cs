namespace RaqmiSystem.Domain.Billing;

public enum InvoiceStatus
{
    Draft,
    Issued,
    Paid,
    Cancelled,

    /// <summary>
    /// Facture emise, non reglee, entierement corrigee par une ou plusieurs factures d'avoir : elle
    /// n'est plus due. Une facture emise ne s'annule jamais ; c'est l'avoir qui la neutralise, et
    /// elle reste dans l'historique avec son numero (voir <see cref="CreditNote"/>).
    /// </summary>
    Credited
}
