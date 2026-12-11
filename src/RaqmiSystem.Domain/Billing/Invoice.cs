using RaqmiSystem.Domain.Common;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Domain.Billing;

public sealed class Invoice : AuditableEntity
{
    private readonly List<InvoiceLine> _lines = new();

    private Invoice()
    {
    }

    public Invoice(string customerCode, string hotelUnitCode, DateOnly invoiceDate)
    {
        CustomerCode = Customer.NormalizeCode(customerCode);
        HotelUnitCode = HotelUnit.NormalizeCode(hotelUnitCode);
        InvoiceDate = invoiceDate;
        Status = InvoiceStatus.Draft;
    }

    /// <summary>
    /// Definitive invoice number ("FAC-{prefix}-{year}-{sequence:D6}", or "FAC-{year}-{sequence:D6}"
    /// for invoices issued before the per-establishment series). Null while the invoice is a
    /// draft: the number is only allocated at issue time so that abandoned drafts never burn
    /// a slot in the legal numbering sequence.
    /// </summary>
    public string? Number { get; private set; }

    /// <summary>
    /// Prefixe d'etablissement fige dans le numero. Non nul : la facture appartient a la serie de
    /// son etablissement (<see cref="HotelUnitCode"/>, <see cref="IssuedYear"/>). Nul sur un
    /// brouillon et sur les factures emises avant la numerotation par etablissement, qui gardent
    /// leur numero et leur place dans l'ancienne serie unique par annee.
    /// </summary>
    public string? NumberPrefix { get; private set; }

    public int? IssuedYear { get; private set; }

    public int? IssuedSequence { get; private set; }

    public string CustomerCode { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    public DateOnly InvoiceDate { get; private set; }

    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Draft;

    public decimal TotalExclVat { get; private set; }

    public decimal TotalVat { get; private set; }

    public decimal TotalInclVat { get; private set; }

    public DateTimeOffset? IssuedAt { get; private set; }

    public string? IssuedBy { get; private set; }

    /// <summary>
    /// Legal immutability of issued invoices: the customer's identification as it stood at
    /// the moment of issuance is frozen into these snapshot columns (filled by
    /// <see cref="CaptureCustomerSnapshot"/> during the issue operation). They stay null
    /// while the invoice is a Draft; once Issued, readers must render the snapshot rather
    /// than the live customer record, so later edits to the customer never rewrite history.
    /// </summary>
    public string? CustomerNameSnapshot { get; private set; }

    public string? CustomerNifSnapshot { get; private set; }

    public string? CustomerRcSnapshot { get; private set; }

    public string? CustomerAiSnapshot { get; private set; }

    public string? CustomerNisSnapshot { get; private set; }

    public string? CustomerAddressSnapshot { get; private set; }

    /// <summary>
    /// Identity of the EMITTER as it stood at the moment of issuance, frozen by
    /// <see cref="CaptureIssuerSnapshot"/> from the global application settings. An invoice that
    /// does not identify who issued it is not a valid commercial document, and later edits to the
    /// establishment's own identification must no more rewrite an issued invoice than a customer
    /// rename does. Null while the invoice is a Draft.
    /// </summary>
    public string? IssuerNameSnapshot { get; private set; }

    public string? IssuerNifSnapshot { get; private set; }

    public string? IssuerRcSnapshot { get; private set; }

    public string? IssuerAiSnapshot { get; private set; }

    public string? IssuerNisSnapshot { get; private set; }

    public string? IssuerAddressSnapshot { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    public string? PaidBy { get; private set; }

    /// <summary>
    /// Encaissement de tresorerie qui a solde la facture, quand le reglement en a cree un. Null
    /// sur une facture marquee payee sans encaissement (chemin historique) et sur tout ce qui
    /// precede le reglement. Un seul encaissement par facture : c'est ce lien qui empeche un
    /// reglement rejoue de doubler l'argent en caisse.
    /// </summary>
    public Guid? CashReceiptId { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>
    /// Cumul TTC des factures d'avoir emises contre cette facture. La facture elle-meme ne change
    /// jamais (piece legale figee) : ce cumul dit seulement ce qui reste du par le client
    /// (<see cref="AmountDue"/>). Zero tant qu'aucun avoir n'a ete emis.
    /// </summary>
    public decimal CreditedTotalInclVat { get; private set; }

    /// <summary>Reste du : le TTC de la facture diminue des avoirs emis contre elle.</summary>
    public decimal AmountDue => TotalInclVat - CreditedTotalInclVat;

    /// <summary>
    /// Mode de reglement retenu pour la facture : declare a l'emission (facture « payable en
    /// especes ») ou constate au reglement. Null tant que rien n'est connu. Seul
    /// <see cref="PaymentMethod.Cash"/> porte le droit de timbre (Code du timbre, art. 100-I ;
    /// cheque et virement : art. 258 ; paiement electronique : art. 258 quinquies).
    /// </summary>
    public PaymentMethod? SettlementMethod { get; private set; }

    /// <summary>
    /// Somme (TTC net des avoirs deja emis) sur laquelle le droit de timbre a ete calcule ; zero
    /// quand aucun droit n'a ete determine. Ce n'est PAS une base de TVA : le droit de timbre
    /// n'entre ni dans le HT, ni dans la TVA, ni au registre TVA.
    /// </summary>
    public decimal StampDutyBase { get; private set; }

    /// <summary>Droit de timbre determine sur la facture (ligne distincte, hors TVA).</summary>
    public decimal StampDutyAmount { get; private set; }

    /// <summary>Part du droit de timbre contre-passee par les avoirs emis contre la facture.</summary>
    public decimal CreditedStampDuty { get; private set; }

    /// <summary>
    /// Vrai quand le droit a ete determine AU REGLEMENT (facture non declaree en especes a
    /// l'emission) : l'annulation de l'encaissement le fait alors disparaitre avec lui.
    /// </summary>
    public bool StampDutyAppliedAtPayment { get; private set; }

    /// <summary>Droit de timbre encore du : le droit determine moins sa part contre-passee.</summary>
    public decimal StampDutyDue => StampDutyAmount - CreditedStampDuty;

    /// <summary>« Net a payer » imprime sur la facture : TTC + droit de timbre.</summary>
    public decimal TotalToPay => TotalInclVat + StampDutyAmount;

    /// <summary>Ce que le client doit encore verser : reste du TTC + droit de timbre encore du.</summary>
    public decimal AmountDueWithStampDuty => AmountDue + StampDutyDue;

    public IReadOnlyCollection<InvoiceLine> Lines => _lines.AsReadOnly();

    public bool CanEdit => Status == InvoiceStatus.Draft;

    public void ReplaceLines(IReadOnlyCollection<InvoiceLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("Only draft invoices can be modified.");
        }

        _lines.Clear();

        var lineNumber = 1;

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            line.SetLineNumber(lineNumber++);
            _lines.Add(line);
        }

        RecalculateTotals();

        // Un droit de timbre declare sur l'ancien total ne vaut plus : il sera recalcule a la
        // declaration du mode de reglement, juste avant l'emission.
        SettlementMethod = null;
        StampDutyBase = 0m;
        StampDutyAmount = 0m;
    }

    /// <summary>
    /// Freezes the customer's identification into the invoice at issue time. Must be called
    /// while the invoice is still a Draft (immediately before <see cref="Issue"/>).
    /// </summary>
    public void CaptureCustomerSnapshot(
        string customerName,
        string? nif,
        string? rc,
        string? ai,
        string? nis,
        string? address)
    {
        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("The customer snapshot can only be captured on a draft invoice.");
        }

        CustomerNameSnapshot = RequireValue(customerName, nameof(customerName), 200);
        CustomerNifSnapshot = nif;
        CustomerRcSnapshot = rc;
        CustomerAiSnapshot = ai;
        CustomerNisSnapshot = nis;
        CustomerAddressSnapshot = address;
    }

    /// <summary>
    /// Freezes the establishment's own identification (the emitter) into the invoice at issue
    /// time. Must be called while the invoice is still a Draft (immediately before
    /// <see cref="Issue"/>), exactly like <see cref="CaptureCustomerSnapshot"/>.
    /// </summary>
    public void CaptureIssuerSnapshot(
        string issuerName,
        string? nif,
        string? rc,
        string? ai,
        string? nis,
        string? address)
    {
        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("The issuer snapshot can only be captured on a draft invoice.");
        }

        IssuerNameSnapshot = RequireValue(issuerName, nameof(issuerName), 200);
        IssuerNifSnapshot = nif;
        IssuerRcSnapshot = rc;
        IssuerAiSnapshot = ai;
        IssuerNisSnapshot = nis;
        IssuerAddressSnapshot = address;
    }

    /// <summary>
    /// Declare, avant l'emission, le mode de reglement prevu. Une facture declaree payable en
    /// especes porte des son emission son droit de timbre, calcule sur le TTC selon
    /// <paramref name="schedule"/> et imprime comme ligne distincte (« Net a payer » = TTC +
    /// timbre). Tout autre mode, ou null, n'en porte aucun. Brouillon seulement : le droit est
    /// fige avec la facture.
    /// </summary>
    public void DeclareSettlementMethod(PaymentMethod? method, StampDutySchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("Le mode de reglement prevu se declare sur un brouillon, avant l'emission.");
        }

        if (method is not null && !Enum.IsDefined(method.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(method), method, "Mode de reglement inconnu.");
        }

        SettlementMethod = method;
        StampDutyAppliedAtPayment = false;
        CreditedStampDuty = 0m;

        if (method == PaymentMethod.Cash)
        {
            StampDutyBase = TotalInclVat;
            StampDutyAmount = schedule.ComputeForCashPayment(TotalInclVat);
        }
        else
        {
            StampDutyBase = 0m;
            StampDutyAmount = 0m;
        }
    }

    /// <summary>
    /// Constate le mode du reglement reel d'une facture emise, juste avant son passage a Payee :
    /// <list type="bullet">
    ///   <item>especes, facture deja declaree en especes : le droit fige a l'emission vaut ;</item>
    ///   <item>especes, facture non declaree : le droit est calcule maintenant sur le reste du ;</item>
    ///   <item>autre mode, facture emise avec un droit de timbre : REFUS. Le droit est imprime sur
    ///   une piece legale figee ; on la corrige par un avoir, on ne la fait pas mentir ;</item>
    ///   <item>autre mode sinon : aucun droit.</item>
    /// </list>
    /// </summary>
    public void RecordSettlement(PaymentMethod method, StampDutySchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        if (Status != InvoiceStatus.Issued)
        {
            throw new InvalidOperationException("Only issued invoices can be marked as paid.");
        }

        if (method == PaymentMethod.Cash)
        {
            if (SettlementMethod == PaymentMethod.Cash)
            {
                return;
            }

            SettlementMethod = PaymentMethod.Cash;
            StampDutyBase = AmountDue;
            StampDutyAmount = schedule.ComputeForCashPayment(AmountDue);
            CreditedStampDuty = 0m;
            StampDutyAppliedAtPayment = true;
            return;
        }

        if (SettlementMethod == PaymentMethod.Cash && StampDutyDue > 0m)
        {
            throw new InvalidOperationException(
                "Cette facture a ete emise payable en especes et porte un droit de timbre : reglez-la en especes, " +
                "ou corrigez-la par une facture d'avoir puis emettez-en une nouvelle avec le bon mode de reglement.");
        }

        if (CreditedStampDuty > 0m)
        {
            // Droit deja entierement contre-passe par des avoirs : ces avoirs l'impriment, on garde
            // l'historique tel quel (plus rien n'est du au titre du timbre).
            return;
        }

        SettlementMethod = method;
        StampDutyBase = 0m;
        StampDutyAmount = 0m;
        StampDutyAppliedAtPayment = false;
    }

    /// <param name="numberPrefix">
    /// Préfixe de l'établissement émetteur (<see cref="HotelUnit.EffectiveDocumentPrefix"/>) : le
    /// numéro devient <c>FAC-{préfixe}-{année}-{séquence}</c>, dans la série de l'établissement.
    /// Nul = ancien format sans préfixe (<c>FAC-{année}-{séquence}</c>), série unique d'avant la
    /// numérotation par établissement ; le service d'émission passe toujours un préfixe.
    /// </param>
    public void Issue(int year, int sequence, string userName, DateTimeOffset utcNow, string? numberPrefix = null)
    {
        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("Only draft invoices can be issued.");
        }

        if (_lines.Count == 0)
        {
            throw new InvalidOperationException("An invoice requires at least one line to be issued.");
        }

        // An invoice that does not identify its emitter is not a valid commercial document, and
        // the identification is frozen for good at this very moment: there is no later correction
        // once the number is allocated. The invariant therefore lives here, next to the
        // "at least one line" rule, rather than only in the caller that reads the settings.
        if (string.IsNullOrWhiteSpace(IssuerNameSnapshot) || string.IsNullOrWhiteSpace(IssuerNifSnapshot))
        {
            throw new InvalidOperationException(
                "An invoice cannot be issued before the issuing establishment is identified (name and NIF).");
        }

        SetNumber(numberPrefix is null ? null : HotelUnit.NormalizeDocumentPrefix(numberPrefix), year, sequence);
        Status = InvoiceStatus.Issued;
        IssuedAt = utcNow;
        IssuedBy = RequireActor(userName);
    }

    /// <summary>
    /// Re-allocates the issue number after a unique-index collision when two invoices were
    /// issued concurrently for the same year. Only valid on an invoice that has just been
    /// issued (in-memory) but whose number failed to persist.
    /// </summary>
    public void ReassignIssueNumber(int year, int sequence)
    {
        if (Status != InvoiceStatus.Issued)
        {
            throw new InvalidOperationException("Only issued invoices can be renumbered.");
        }

        // Meme serie, meme prefixe : seule la sequence est recalculee.
        SetNumber(NumberPrefix, year, sequence);
    }

    public void MarkPaid(string userName, DateTimeOffset utcNow)
    {
        if (Status != InvoiceStatus.Issued)
        {
            throw new InvalidOperationException("Only issued invoices can be marked as paid.");
        }

        Status = InvoiceStatus.Paid;
        PaidAt = utcNow;
        PaidBy = RequireActor(userName);
    }

    /// <summary>
    /// Rattache l'encaissement qui a solde la facture. Seule une facture Payee en porte un, et
    /// une seule fois : une facture deja rattachee refuse, plutot que de perdre la trace du
    /// premier encaissement.
    /// </summary>
    public void AttachCashReceipt(Guid cashReceiptId)
    {
        if (cashReceiptId == Guid.Empty)
        {
            throw new ArgumentException("L'identifiant de l'encaissement est requis.", nameof(cashReceiptId));
        }

        if (Status != InvoiceStatus.Paid)
        {
            throw new InvalidOperationException("Seule une facture payee porte un encaissement.");
        }

        if (CashReceiptId is not null)
        {
            throw new InvalidOperationException("Cette facture est deja rattachee a un encaissement.");
        }

        CashReceiptId = cashReceiptId;
    }

    /// <summary>
    /// L'encaissement qui soldait la facture vient d'etre annule (cheque impaye, saisie erronee) :
    /// la facture ne peut pas rester Payee sans argent en face. Elle redevient Emise - donc due, de
    /// nouveau en balance agee - et se detache de l'encaissement, pour pouvoir etre reglee a
    /// nouveau. Seul l'encaissement qui la solde peut la rouvrir.
    /// </summary>
    public void ReopenAfterReceiptCancelled(Guid cashReceiptId)
    {
        if (Status != InvoiceStatus.Paid || CashReceiptId is null || CashReceiptId != cashReceiptId)
        {
            throw new InvalidOperationException(
                "Seule une facture payee par cet encaissement peut etre rouverte par son annulation.");
        }

        // Une facture entierement corrigee par avoir pendant qu'elle etait payee n'est plus due une
        // fois l'encaissement annule : elle ne redevient pas Emise.
        Status = CreditedTotalInclVat >= TotalInclVat ? InvoiceStatus.Credited : InvoiceStatus.Issued;
        PaidAt = null;
        PaidBy = null;
        CashReceiptId = null;

        // Un droit de timbre determine AU REGLEMENT n'existe que par la quittance en especes : la
        // quittance annulee, il tombe avec elle (sauf part deja contre-passee par un avoir, que cet
        // avoir imprime : l'historique est alors garde). Un droit declare a l'emission reste, il est
        // imprime sur la facture.
        if (StampDutyAppliedAtPayment && CreditedStampDuty == 0m)
        {
            SettlementMethod = null;
            StampDutyBase = 0m;
            StampDutyAmount = 0m;
            StampDutyAppliedAtPayment = false;
        }
    }

    /// <summary>
    /// Seul un BROUILLON s'annule. Une facture emise (ou payee) est une piece legale numerotee : en
    /// pratique algerienne elle ne se supprime ni ne s'annule, elle se corrige par une facture
    /// d'avoir (<see cref="CreditNote.IssueAgainst"/>), qui contre-passe aussi sa TVA au registre.
    /// Les factures emises annulees avant cette regle restent lisibles telles quelles.
    /// </summary>
    public void Cancel(string reason, string userName, DateTimeOffset utcNow)
    {
        if (Status is InvoiceStatus.Issued or InvoiceStatus.Paid or InvoiceStatus.Credited)
        {
            throw new InvalidOperationException(
                "Une facture emise ne s'annule pas : emettez une facture d'avoir pour la corriger.");
        }

        if (Status != InvoiceStatus.Draft)
        {
            throw new InvalidOperationException("Only draft invoices can be cancelled.");
        }

        var normalizedReason = RequireValue(reason, nameof(reason), 500);

        Status = InvoiceStatus.Cancelled;
        CancelledAt = utcNow;
        CancelledBy = RequireActor(userName);
        CancellationReason = normalizedReason;
    }

    /// <summary>
    /// Une facture peut recevoir un avoir si elle a ete emise : Emise, Payee, ou deja partiellement
    /// corrigee. Une facture annulee APRES emission (regle anterieure, qui laissait sa ligne de TVA
    /// au registre) l'admet aussi : c'est l'avoir de regularisation qui contre-passe enfin sa TVA.
    /// Un brouillon, ou un brouillon annule, n'a ni numero ni TVA declaree : rien a corriger.
    /// </summary>
    public bool CanReceiveCreditNote =>
        Number is not null &&
        Status is InvoiceStatus.Issued or InvoiceStatus.Paid or InvoiceStatus.Cancelled;

    /// <summary>
    /// Enregistre sur la facture un avoir emis contre elle. Appele uniquement par
    /// <see cref="CreditNote.IssueAgainst"/>, qui a deja verifie les quantites ligne a ligne.
    /// Une facture Emise entierement corrigee n'est plus due : elle passe a
    /// <see cref="InvoiceStatus.Credited"/>. Une facture Payee reste Payee (le remboursement du
    /// client est un fait de tresorerie distinct) ; une facture annulee reste annulee.
    /// </summary>
    internal void RegisterCreditNote(decimal creditNoteTotalInclVat, decimal creditNoteStampDuty, bool fullyCredited)
    {
        if (!CanReceiveCreditNote)
        {
            throw new InvalidOperationException("Seule une facture emise peut recevoir une facture d'avoir.");
        }

        if (creditNoteTotalInclVat <= 0m || CreditedTotalInclVat + creditNoteTotalInclVat > TotalInclVat)
        {
            throw new InvalidOperationException("Le cumul des avoirs ne peut pas depasser le total de la facture.");
        }

        if (creditNoteStampDuty < 0m || creditNoteStampDuty > StampDutyDue)
        {
            throw new InvalidOperationException("Le droit de timbre contre-passe ne peut pas depasser le droit encore du.");
        }

        CreditedTotalInclVat += creditNoteTotalInclVat;
        CreditedStampDuty += creditNoteStampDuty;

        if (fullyCredited && Status == InvoiceStatus.Issued)
        {
            Status = InvoiceStatus.Credited;
        }
    }

    /// <summary>Ancien format, sans prefixe d'etablissement (factures emises avant la serie par etablissement).</summary>
    public static string FormatNumber(int year, int sequence)
    {
        return $"FAC-{year}-{sequence:D6}";
    }

    /// <summary>Numero d'une facture de la serie d'un etablissement : <c>FAC-{prefixe}-{annee}-{sequence:D6}</c>.</summary>
    public static string FormatNumber(string? prefix, int year, int sequence)
    {
        return prefix is null ? FormatNumber(year, sequence) : $"FAC-{prefix}-{year}-{sequence:D6}";
    }

    private void SetNumber(string? prefix, int year, int sequence)
    {
        if (year is < 2000 or > 2999)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, "Year is out of the supported range.");
        }

        if (sequence is < 1 or > 999999)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Sequence must be between 1 and 999999.");
        }

        NumberPrefix = prefix;
        IssuedYear = year;
        IssuedSequence = sequence;
        Number = FormatNumber(prefix, year, sequence);
    }

    private void RecalculateTotals()
    {
        TotalExclVat = _lines.Sum(line => line.LineTotalExclVat);
        TotalVat = _lines.Sum(line => line.VatAmount);
        TotalInclVat = TotalExclVat + TotalVat;
    }

    private static string RequireActor(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return "system";
        }

        return userName.Trim();
    }

    private static string RequireValue(string value, string argumentName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value is required.", argumentName);
        }

        var trimmed = value.Trim();

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value cannot exceed {maxLength} characters.", argumentName);
        }

        return trimmed;
    }
}
