namespace RaqmiSystem.Application.Documents;

/// <summary>
/// Tout ce que le gabarit de facture imprime, et rien d'autre. Le modele est construit cote
/// serveur par <see cref="InvoiceDocumentModelBuilder"/> a partir de la facture servie par le
/// module Facturation : les totaux sont ceux de la facture, recopies tels quels (charte : les
/// chiffres viennent du serveur, le gabarit ne calcule aucun montant).
///
/// Le modele ne porte volontairement PAS le statut de la facture (emise, reglee, annulee) : la
/// piece archivee est figee au premier rendu, et un statut qui change ensuite (un reglement, une
/// annulation) ferait mentir une piece qu'on ne re-rend jamais. Le reglement est un fait distinct
/// de la facture ; il aura sa propre piece.
///
/// Le meme gabarit imprime la FACTURE D'AVOIR : <see cref="DocumentTitle"/> vaut alors
/// « FACTURE D'AVOIR », et <see cref="CorrectedInvoiceNumber"/>, <see cref="CorrectedInvoiceDate"/>
/// et <see cref="CorrectionReason"/> designent la facture corrigee et le motif. Les montants de
/// l'avoir sont imprimes positifs : c'est le titre de la piece qui dit qu'ils sont a deduire.
/// </summary>
public sealed record InvoiceDocumentModel(
    Guid InvoiceId,
    string Number,
    DateOnly InvoiceDate,
    DateTimeOffset? IssuedAt,
    string HotelUnitCode,
    DocumentPartyModel Issuer,
    DocumentPartyModel Customer,
    string CurrencyLabel,
    IReadOnlyList<InvoiceDocumentLineModel> Lines,
    IReadOnlyList<InvoiceVatSummaryModel> VatSummary,
    decimal TotalExclVat,
    decimal TotalVat,
    decimal TotalInclVat,
    string PaymentTerms,
    string FooterMentions,
    string DocumentTitle = InvoiceDocumentModel.InvoiceTitle,
    string? CorrectedInvoiceNumber = null,
    DateOnly? CorrectedInvoiceDate = null,
    string? CorrectionReason = null,
    decimal StampDutyAmount = 0m,
    decimal? NetTotal = null,
    string? StampDutyLabel = null)
{
    public const string InvoiceTitle = "FACTURE";

    public const string CreditNoteTitle = "FACTURE D'AVOIR";

    public bool IsCreditNote => CorrectedInvoiceNumber is not null;

    /// <summary>
    /// Vrai quand la piece imprime un droit de timbre : ligne distincte apres le TTC, puis
    /// <see cref="NetTotal"/> (« Net a payer » sur la facture, « Total de l'avoir » sur l'avoir).
    /// Le droit de timbre n'est pas de la TVA : il n'entre ni dans le recapitulatif par taux ni
    /// dans le Total TVA.
    /// </summary>
    public bool HasStampDuty => StampDutyAmount > 0m && NetTotal is not null;
}
