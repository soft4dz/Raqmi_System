using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Purchasing;

/// <summary>Cycle de vie d'une facture fournisseur.</summary>
public enum SupplierInvoiceStatus
{
    /// <summary>Saisie d'apres le papier. Elle se corrige, se complete, s'annule.</summary>
    Saisie = 1,

    /// <summary>Bon a payer. Elle ne se corrige plus : c'est un engagement.</summary>
    Approuvee = 2,

    /// <summary>Refusee au fournisseur, avec un motif. Elle reste au registre.</summary>
    Rejetee = 3,

    /// <summary>Saisie par erreur - doublon, mauvais fournisseur. Motif obligatoire.</summary>
    Annulee = 4
}

/// <summary>
/// Une facture recue d'un fournisseur.
///
/// LE CHAINON QUI MANQUAIT. La commande existait, la reception existait ; la facture n'existait
/// NULLE PART dans le produit. Sans elle, aucun rapprochement n'etait possible, aucune echeance de
/// paiement ne se calculait, et le volet achats de l'alimentation comptable restait vide.
///
/// LE NUMERO EST CELUI DU FOURNISSEUR, PAS LE NOTRE. Une facture d'achat porte le numero que son
/// emetteur lui a donne ; nous n'en attribuons pas. Nous tenons en plus une reference interne pour
/// en parler, mais c'est le couple (fournisseur, numero) qui identifie la piece - et qui empeche de
/// la saisir deux fois.
///
/// PAYER DEUX FOIS LA MEME FACTURE EST LA FAUTE LA PLUS CHERE DU MODULE, et c'est celle qui ne se
/// voit pas le jour meme. L'index unique (fournisseur, numero) sur les factures vivantes est donc
/// la garde centrale, exactement comme l'index (sejour) sur la taxe de sejour.
///
/// ELLE NE PAIE RIEN ET N'ECRIT RIEN EN COMPTABILITE. Approuver, c'est dire « bon a payer » ; le
/// paiement se fait en tresorerie et l'ecriture par l'alimentation comptable. Le module dit ce
/// qu'il doit, il ne le fait pas a la place des autres.
/// </summary>
public sealed class SupplierInvoice : AuditableEntity
{
    public const int ReferenceMaxLength = 24;

    public const int SupplierNumberMaxLength = 40;

    public const int NoteMaxLength = 2000;

    private SupplierInvoice()
    {
    }

    public SupplierInvoice(
        string hotelUnitCode,
        string reference,
        string supplierCode,
        string supplierNumber,
        Guid? purchaseOrderId,
        DateOnly invoiceDate,
        DateOnly dueDate,
        decimal declaredTotalExclVat,
        decimal declaredVatAmount,
        DateTimeOffset now,
        string actor)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        SupplierCode = DomainText.RequireCode(supplierCode, nameof(supplierCode), 40);
        SupplierNumber = DomainText.Require(supplierNumber, nameof(supplierNumber), SupplierNumberMaxLength);
        PurchaseOrderId = purchaseOrderId;

        // UNE ECHEANCE ANTERIEURE A LA FACTURE EST UNE ERREUR DE SAISIE, pas un delai de paiement
        // negatif. La refuser ici evite qu'elle remonte plus tard comme « en retard depuis
        // toujours » dans une proposition de paiement.
        if (dueDate < invoiceDate)
        {
            throw new ArgumentException(
                "L'échéance précède la date de facture : vérifiez la saisie.", nameof(dueDate));
        }

        InvoiceDate = invoiceDate;
        DueDate = dueDate;

        // LES TOTAUX SONT CEUX DU PAPIER, recopies tels quels - meme s'ils sont faux. C'est
        // precisement en les comparant a la somme des lignes qu'on detecte une erreur de saisie
        // ou une facture erronee ; les recalculer effacerait l'ecart qu'on cherche.
        DeclaredTotalExclVat = DomainText.RequirePositiveAmount(
            declaredTotalExclVat, nameof(declaredTotalExclVat), 1_000_000_000m);
        DeclaredVatAmount = declaredVatAmount < 0
            ? throw new ArgumentOutOfRangeException(nameof(declaredVatAmount), "La TVA ne se déclare pas négative.")
            : decimal.Round(declaredVatAmount, 2);

        ReceivedAt = now;
        ReceivedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Notre reference interne, pour en parler. Le numero du fournisseur identifie la piece.</summary>
    public string Reference { get; private set; } = string.Empty;

    public string SupplierCode { get; private set; } = string.Empty;

    /// <summary>Le numero que le FOURNISSEUR a donne a sa facture.</summary>
    public string SupplierNumber { get; private set; } = string.Empty;

    /// <summary>
    /// La commande rapprochee, ou nul pour une facture hors commande (abonnement, frais).
    ///
    /// UNE FACTURE, UNE COMMANDE. Les factures multi-commandes existent chez certains
    /// fournisseurs ; les porter ici demanderait une table de liaison et rendrait l'ecart de
    /// quantite ambigu - « trop facture » par rapport a laquelle des trois commandes ? La limite
    /// est dite dans la fiche du module.
    /// </summary>
    public Guid? PurchaseOrderId { get; private set; }

    public DateOnly InvoiceDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public decimal DeclaredTotalExclVat { get; private set; }

    public decimal DeclaredVatAmount { get; private set; }

    public decimal DeclaredTotalInclVat => DeclaredTotalExclVat + DeclaredVatAmount;

    public SupplierInvoiceStatus Status { get; private set; } = SupplierInvoiceStatus.Saisie;

    public DateTimeOffset ReceivedAt { get; private set; }

    public string ReceivedBy { get; private set; } = string.Empty;

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? ApprovedBy { get; private set; }

    /// <summary>
    /// Le motif ecrit quand on approuve MALGRE un ecart. Nul quand le rapprochement etait net.
    ///
    /// C'est la piece qui compte a la relecture : « pourquoi a-t-on paye 12 % de plus que le prix
    /// commande ? » doit trouver sa reponse ici, pas dans la memoire de quelqu'un.
    /// </summary>
    public string? VarianceJustification { get; private set; }

    /// <summary>Gele a l'approbation : la facture a-t-elle ete payee malgre un ecart ?</summary>
    public bool ApprovedWithVariance { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    /// <summary>Motif du rejet ou de l'annulation.</summary>
    public string? ClosureReason { get; private set; }

    public bool IsEditable => Status == SupplierInvoiceStatus.Saisie;

    /// <summary>Vivante au sens de la garde anti-doublon : une facture annulee libere son numero.</summary>
    public bool IsLive => Status is SupplierInvoiceStatus.Saisie or SupplierInvoiceStatus.Approuvee
        or SupplierInvoiceStatus.Rejetee;

    /// <summary>Jours avant l'echeance ; negatif quand elle est passee.</summary>
    public int DaysToDue(DateOnly today) => DueDate.DayNumber - today.DayNumber;

    public bool IsOverdue(DateOnly today) => Status == SupplierInvoiceStatus.Approuvee && DueDate < today;

    /// <summary>Corrige l'en-tete tant que la facture n'est pas approuvee.</summary>
    public void Amend(
        DateOnly invoiceDate,
        DateOnly dueDate,
        decimal declaredTotalExclVat,
        decimal declaredVatAmount,
        DateTimeOffset now,
        string actor)
    {
        if (!IsEditable)
        {
            throw new InvalidOperationException(
                "Cette facture n'est plus en saisie : elle ne se corrige plus.");
        }

        if (dueDate < invoiceDate)
        {
            throw new ArgumentException(
                "L'échéance précède la date de facture : vérifiez la saisie.", nameof(dueDate));
        }

        InvoiceDate = invoiceDate;
        DueDate = dueDate;
        DeclaredTotalExclVat = DomainText.RequirePositiveAmount(
            declaredTotalExclVat, nameof(declaredTotalExclVat), 1_000_000_000m);
        DeclaredVatAmount = declaredVatAmount < 0
            ? throw new ArgumentOutOfRangeException(nameof(declaredVatAmount), "La TVA ne se déclare pas négative.")
            : decimal.Round(declaredVatAmount, 2);

        MarkUpdated(DomainText.Require(actor, nameof(actor), 160), now);
    }

    /// <summary>
    /// Bon a payer.
    ///
    /// UN ECART EXIGE UN MOTIF ECRIT. Pas un refus : dans un hotel, une facture legerement
    /// superieure a la commande se paie tous les jours - hausse convenue au telephone, frais de
    /// port, arrondi. Ce qui est inacceptable, c'est de la payer SANS QUE PERSONNE NE L'AIT DIT.
    /// Le module ne bloque donc pas, il oblige a ecrire pourquoi.
    /// </summary>
    public void Approve(bool hasVariance, string? justification, DateTimeOffset now, string actor)
    {
        if (Status != SupplierInvoiceStatus.Saisie)
        {
            throw new InvalidOperationException(Status == SupplierInvoiceStatus.Approuvee
                ? "Cette facture est déjà approuvée."
                : "Cette facture est fermée : elle ne s'approuve plus.");
        }

        if (hasVariance && string.IsNullOrWhiteSpace(justification))
        {
            throw new InvalidOperationException(
                "Le rapprochement montre un écart : écrivez pourquoi vous approuvez quand même.");
        }

        Status = SupplierInvoiceStatus.Approuvee;
        ApprovedWithVariance = hasVariance;
        VarianceJustification = hasVariance
            ? DomainText.Require(justification, nameof(justification), NoteMaxLength)
            : null;
        ApprovedAt = now;
        ApprovedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>Refusee au fournisseur : elle reste lisible, avec son motif.</summary>
    public void Reject(string reason, DateTimeOffset now, string actor) =>
        Close(SupplierInvoiceStatus.Rejetee, reason, now, actor);

    /// <summary>
    /// Saisie par erreur. LIBERE LE NUMERO : l'index anti-doublon ne porte que sur les factures
    /// vivantes, sinon une faute de frappe interdirait a jamais de saisir la vraie facture.
    /// </summary>
    public void Cancel(string reason, DateTimeOffset now, string actor) =>
        Close(SupplierInvoiceStatus.Annulee, reason, now, actor);

    private void Close(SupplierInvoiceStatus status, string reason, DateTimeOffset now, string actor)
    {
        if (Status != SupplierInvoiceStatus.Saisie)
        {
            throw new InvalidOperationException(Status == SupplierInvoiceStatus.Approuvee
                ? "Cette facture est approuvée : elle engage l'établissement et ne se ferme plus ici."
                : "Cette facture est déjà fermée.");
        }

        Status = status;
        ClosureReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
    }
}

/// <summary>
/// Une ligne de facture, rattachee - ou non - a une ligne de commande.
///
/// LE RATTACHEMENT EST CE QUI REND LE RAPPROCHEMENT POSSIBLE. Une ligne sans ligne de commande est
/// acceptee (frais de port, remise, prestation hors bon) mais elle ne se rapproche pas : elle est
/// signalee comme telle plutot que comptee comme un ecart, parce qu'un frais de port n'est pas une
/// sur-facturation.
/// </summary>
public sealed class SupplierInvoiceLine
{
    public const int DesignationMaxLength = 200;

    private SupplierInvoiceLine()
    {
    }

    public SupplierInvoiceLine(
        Guid supplierInvoiceId,
        int lineNumber,
        Guid? purchaseOrderLineId,
        string designation,
        decimal quantity,
        decimal unitPrice,
        decimal vatRate)
    {
        if (lineNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(lineNumber), "Les lignes commencent à 1.");
        }

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Une ligne facture une quantité positive.");
        }

        if (unitPrice < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "Un prix unitaire ne se facture pas négatif.");
        }

        if (vatRate is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(vatRate), "Un taux de TVA se donne entre 0 et 100.");
        }

        Id = Guid.NewGuid();
        SupplierInvoiceId = supplierInvoiceId;
        LineNumber = lineNumber;
        PurchaseOrderLineId = purchaseOrderLineId;
        Designation = DomainText.Require(designation, nameof(designation), DesignationMaxLength);
        Quantity = decimal.Round(quantity, 3);
        UnitPrice = decimal.Round(unitPrice, 2);
        VatRate = decimal.Round(vatRate, 2);

        // ARRONDI A DEUX DECIMALES SUR LE MONTANT, comme partout ailleurs dans le produit : un
        // total calcule autrement ici deviendrait incomparable au reste.
        LineTotalExclVat = decimal.Round(Quantity * UnitPrice, 2);
        VatAmount = decimal.Round(LineTotalExclVat * VatRate / 100m, 2);
    }

    public Guid Id { get; private set; }

    public Guid SupplierInvoiceId { get; private set; }

    public int LineNumber { get; private set; }

    /// <summary>Nul = ligne hors commande : frais de port, prestation, remise.</summary>
    public Guid? PurchaseOrderLineId { get; private set; }

    public string Designation { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal VatRate { get; private set; }

    public decimal LineTotalExclVat { get; private set; }

    public decimal VatAmount { get; private set; }

    public decimal LineTotalInclVat => LineTotalExclVat + VatAmount;
}
