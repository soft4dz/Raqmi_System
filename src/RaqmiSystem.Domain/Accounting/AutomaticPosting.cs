using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Accounting;

/// <summary>
/// Les pieces d'exploitation qui produisent une ecriture automatique. Les valeurs sont figees en
/// base (contrainte <c>ck_automatic_postings_source_type</c>) : on n'en renumerote aucune.
/// </summary>
public enum AutomaticPostingSource
{
    /// <summary>Facture de vente emise : debit client, credit produits et TVA collectee.</summary>
    SalesInvoice = 1,

    /// <summary>Facture d'avoir : l'ecriture de la facture, sens inverse, au prorata de l'avoir.</summary>
    CreditNote = 2,

    /// <summary>Encaissement confirme : debit tresorerie, credit client (ou compte d'attente).</summary>
    CashReceipt = 3,

    /// <summary>Facture fournisseur approuvee : debit charge et TVA deductible, credit fournisseur.</summary>
    SupplierInvoice = 4
}

/// <summary>
/// Ce qu'est devenue l'ecriture d'une piece qui n'en voulait plus - ou qu'un comptable a ecartee.
/// </summary>
public enum AutomaticPostingClosure
{
    /// <summary>La piece a ete annulee alors que l'ecriture etait encore en brouillon : le brouillon est annule.</summary>
    DraftCancelled = 1,

    /// <summary>La piece a ete annulee apres comptabilisation : une contre-passation est passee.</summary>
    Reversed = 2,

    /// <summary>
    /// Le brouillon a ete annule A LA MAIN en comptabilite. La piece reste valable : elle sera
    /// regeneree au passage suivant, avec le schema tel qu'il est alors - c'est ainsi qu'on rattrape
    /// un brouillon produit avec un mauvais compte.
    /// </summary>
    AbandonedInAccounting = 3
}

/// <summary>
/// Reglages de la generation automatique des ecritures, pour une unite ou - unite nulle - pour le
/// groupe. Les ventes et avoirs utilisent le <see cref="SalesPostingScheme"/> existant ; ces
/// reglages portent le reste : tresorerie, achats, et la decision d'activer.
///
/// TOUT COMPTE EST UNE DONNEE, AUCUN N'EST ECRIT EN DUR. Le plan de comptes d'un exploitant est le
/// sien ; un compte absent n'est pas remplace par un defaut, il SUSPEND la piece concernee avec
/// un message qui le nomme.
///
/// LA DATE DE DEPART EST OBLIGATOIRE. Activer la generation sur une base qui vit depuis deux ans
/// ne doit pas deverser deux ans de pieces deja ressaisies a la main : seules les pieces datees
/// de ce jour ou apres sont portees.
/// </summary>
public sealed class AutomaticPostingSettings : AuditableEntity
{
    public const int AccountCodeMaxLength = SalesPostingScheme.AccountCodeMaxLength;

    public const int JournalCodeMaxLength = 10;

    private AutomaticPostingSettings()
    {
    }

    public AutomaticPostingSettings(string? hotelUnitCode, AutomaticPostingSettingsValues values)
    {
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Apply(values);
    }

    /// <summary>Unite concernee, ou nul : les reglages du groupe, utilises par toute unite sans reglage propre.</summary>
    public string? HotelUnitCode { get; private set; }

    public bool IsEnabled { get; private set; }

    /// <summary>Premiere date de piece portee. Les pieces anterieures ne sont jamais generees.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>
    /// Faux par defaut : l'ecriture reste en BROUILLON et un comptable la comptabilise. Vrai : elle
    /// est comptabilisee aussitot, ce qui suppose un schema deja eprouve.
    /// </summary>
    public bool PostImmediately { get; private set; }

    public string? CashJournalCode { get; private set; }

    public string? BankJournalCode { get; private set; }

    public string? CashAccountCode { get; private set; }

    public string? CardAccountCode { get; private set; }

    public string? ChequeAccountCode { get; private set; }

    public string? TransferAccountCode { get; private set; }

    /// <summary>
    /// Contrepartie d'un encaissement qui n'est rattache a AUCUNE facture (point de vente, acompte).
    /// Nul : ces encaissements restent en attente, nommes, plutot que d'etre credites au client
    /// sans facture en face.
    /// </summary>
    public string? UnallocatedReceiptAccountCode { get; private set; }

    public string? PurchaseJournalCode { get; private set; }

    public string? SupplierAccountCode { get; private set; }

    public string? PurchaseExpenseAccountCode { get; private set; }

    public string? PurchaseVatAccountCode { get; private set; }

    /// <summary>Compte d'Etat credite du droit de timbre percu sur les reglements en especes (P1-3).</summary>
    public string? StampDutyAccountCode { get; private set; }

    public void Update(AutomaticPostingSettingsValues values) => Apply(values);

    /// <summary>Journal de tresorerie d'un mode de reglement : especes en caisse, le reste en banque.</summary>
    public string? JournalFor(Treasury.PaymentMethod method) =>
        method == Treasury.PaymentMethod.Cash ? CashJournalCode : BankJournalCode;

    public string? TreasuryAccountFor(Treasury.PaymentMethod method) => method switch
    {
        Treasury.PaymentMethod.Cash => CashAccountCode,
        Treasury.PaymentMethod.Card => CardAccountCode,
        Treasury.PaymentMethod.Cheque => ChequeAccountCode,
        Treasury.PaymentMethod.BankTransfer => TransferAccountCode,
        _ => null
    };

    private void Apply(AutomaticPostingSettingsValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.StartsOn == default)
        {
            throw new ArgumentException("La date de départ est obligatoire : sans elle, tout l'historique serait porté.", nameof(values));
        }

        IsEnabled = values.IsEnabled;
        StartsOn = values.StartsOn;
        PostImmediately = values.PostImmediately;
        CashJournalCode = DomainText.OptionalCode(values.CashJournalCode, nameof(values.CashJournalCode), JournalCodeMaxLength);
        BankJournalCode = DomainText.OptionalCode(values.BankJournalCode, nameof(values.BankJournalCode), JournalCodeMaxLength);
        CashAccountCode = Account(values.CashAccountCode, nameof(values.CashAccountCode));
        CardAccountCode = Account(values.CardAccountCode, nameof(values.CardAccountCode));
        ChequeAccountCode = Account(values.ChequeAccountCode, nameof(values.ChequeAccountCode));
        TransferAccountCode = Account(values.TransferAccountCode, nameof(values.TransferAccountCode));
        UnallocatedReceiptAccountCode = Account(values.UnallocatedReceiptAccountCode, nameof(values.UnallocatedReceiptAccountCode));
        PurchaseJournalCode = DomainText.OptionalCode(values.PurchaseJournalCode, nameof(values.PurchaseJournalCode), JournalCodeMaxLength);
        SupplierAccountCode = Account(values.SupplierAccountCode, nameof(values.SupplierAccountCode));
        PurchaseExpenseAccountCode = Account(values.PurchaseExpenseAccountCode, nameof(values.PurchaseExpenseAccountCode));
        PurchaseVatAccountCode = Account(values.PurchaseVatAccountCode, nameof(values.PurchaseVatAccountCode));
        StampDutyAccountCode = Account(values.StampDutyAccountCode, nameof(values.StampDutyAccountCode));
    }

    private static string? Account(string? value, string name) =>
        DomainText.OptionalCode(value, name, AccountCodeMaxLength);
}

/// <summary>Valeurs saisies des reglages, regroupees pour ne pas aligner quinze parametres.</summary>
public sealed record AutomaticPostingSettingsValues(
    bool IsEnabled,
    DateOnly StartsOn,
    bool PostImmediately = false,
    string? CashJournalCode = null,
    string? BankJournalCode = null,
    string? CashAccountCode = null,
    string? CardAccountCode = null,
    string? ChequeAccountCode = null,
    string? TransferAccountCode = null,
    string? UnallocatedReceiptAccountCode = null,
    string? PurchaseJournalCode = null,
    string? SupplierAccountCode = null,
    string? PurchaseExpenseAccountCode = null,
    string? PurchaseVatAccountCode = null,
    string? StampDutyAccountCode = null);

/// <summary>
/// Le lien entre une piece d'exploitation et l'ecriture qu'elle a produite.
///
/// C'EST LA CLE D'IDEMPOTENCE. Une piece n'a qu'UNE ecriture vivante : l'index unique filtre
/// (type, piece) sur les liens non clos l'impose en base. Rejouer la generation - deux postes,
/// un double clic, le passage periodique qui croise un clic - ne peut pas compter une vente deux
/// fois.
///
/// LE LIEN NE SE SUPPRIME PAS. Quand la piece est annulee, il est CLOS (brouillon annule ou
/// ecriture contre-passee) et garde la trace de ce qui a ete fait, par qui et quand.
/// </summary>
public sealed class AutomaticPosting : AuditableEntity
{
    public const int SourceNumberMaxLength = 60;

    private AutomaticPosting()
    {
    }

    public AutomaticPosting(
        AutomaticPostingSource sourceType,
        Guid sourceId,
        string sourceNumber,
        string hotelUnitCode,
        DateOnly sourceDate,
        decimal amount,
        Guid journalEntryId,
        DateTimeOffset now,
        string actor)
    {
        SourceType = DomainText.RequireDefined(sourceType, nameof(sourceType));
        SourceId = sourceId == Guid.Empty ? throw new ArgumentException("Pièce source manquante.", nameof(sourceId)) : sourceId;
        SourceNumber = DomainText.Require(sourceNumber, nameof(sourceNumber), SourceNumberMaxLength);
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        SourceDate = sourceDate;
        Amount = amount >= 0m ? amount : throw new ArgumentOutOfRangeException(nameof(amount), "Le montant d'une pièce est positif.");
        JournalEntryId = journalEntryId == Guid.Empty ? throw new ArgumentException("Écriture manquante.", nameof(journalEntryId)) : journalEntryId;
        GeneratedAt = now;
        GeneratedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public AutomaticPostingSource SourceType { get; private set; }

    public Guid SourceId { get; private set; }

    /// <summary>Numero lisible de la piece (facture, avoir, reference interne) au moment de la generation.</summary>
    public string SourceNumber { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    public DateOnly SourceDate { get; private set; }

    /// <summary>Montant TTC de la piece : sert a confronter, jamais a recalculer.</summary>
    public decimal Amount { get; private set; }

    public Guid JournalEntryId { get; private set; }

    public DateTimeOffset GeneratedAt { get; private set; }

    public string GeneratedBy { get; private set; } = string.Empty;

    public AutomaticPostingClosure? Closure { get; private set; }

    /// <summary>La contre-passation, quand la cloture en a passe une.</summary>
    public Guid? ReversalEntryId { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public bool IsOpen => Closure is null;

    public void Close(AutomaticPostingClosure closure, Guid? reversalEntryId, DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Ce lien est déjà clos.");
        }

        DomainText.RequireDefined(closure, nameof(closure));

        if (closure == AutomaticPostingClosure.Reversed && reversalEntryId is null)
        {
            throw new ArgumentException("Une contre-passation nomme son écriture.", nameof(reversalEntryId));
        }

        if (closure != AutomaticPostingClosure.Reversed && reversalEntryId is not null)
        {
            throw new ArgumentException("Seule une contre-passation porte une écriture de clôture.", nameof(reversalEntryId));
        }

        Closure = closure;
        ReversalEntryId = reversalEntryId;
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
    }
}
