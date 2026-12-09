namespace RaqmiSystem.Application.Documents;

/// <summary>
/// Mentions de bas de page du gabarit de facture tant qu'aucun champ de parametrage ne les porte.
///
/// <c>ApplicationSettings</c> n'a pas de texte libre pour les mentions legales ni pour le mode de
/// reglement, et la facture elle-meme ne porte aucun mode de reglement. Plutot que d'inventer un
/// champ ou d'imprimer une piece muette, on imprime des mentions CONSTANTES, visibles, a relire
/// avec l'expert-comptable (plan comprime : « gabarit relu 2-4 semaines a partir de la fusion
/// d'A5 »). Le jour ou Settings porte ces textes, seul <see cref="InvoiceDocumentModelBuilder"/>
/// change : le gabarit lit deja le modele, pas cette classe.
/// </summary>
public static class InvoiceDocumentDefaults
{
    public const string PaymentTermsMention =
        "Mode de règlement : selon les conditions convenues avec le client "
        + "(virement, chèque ou espèces ; droit de timbre en sus pour tout règlement en espèces).";

    /// <summary>
    /// Conditions de reglement d'une facture payable (ou payee) en especes : elle porte alors son droit
    /// de timbre en ligne distincte. A relire avec l'expert-comptable.
    /// </summary>
    public const string CashPaymentTermsMention =
        "Mode de règlement : espèces. Droit de timbre de quittance (Code du timbre, art. 100-I) "
        + "inclus dans le net à payer ; il n'est pas soumis à la TVA.";

    /// <summary>Libelle de la ligne du droit de timbre sur la facture.</summary>
    public const string StampDutyInvoiceLabel = "Droit de timbre (règlement en espèces)";

    /// <summary>Libelle de la ligne du droit de timbre contre-passe sur la facture d'avoir.</summary>
    public const string StampDutyCreditNoteLabel = "Droit de timbre contre-passé";

    public const string FooterMention =
        "Mentions légales à compléter avec l'expert-comptable (conditions de règlement, pénalités "
        + "de retard, clauses particulières).";

    /// <summary>
    /// Mention imprimee a la place des conditions de reglement sur une facture d'avoir. Texte a
    /// relire avec l'expert-comptable, comme les deux mentions ci-dessus.
    /// </summary>
    public const string CreditNoteMention =
        "Le présent avoir vient en déduction de la facture citée en référence : montants HT et TVA "
        + "à déduire, ainsi que le droit de timbre contre-passé le cas échéant. Il s'impute sur les "
        + "sommes restant dues par le client ou donne lieu à remboursement.";
}
