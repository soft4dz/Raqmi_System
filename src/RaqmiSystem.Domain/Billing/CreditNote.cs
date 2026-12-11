using RaqmiSystem.Domain.Common;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Fiscalite;

namespace RaqmiSystem.Domain.Billing;

/// <summary>
/// Quantite a crediter sur une ligne de la facture d'origine, designee par son numero de ligne.
/// </summary>
public sealed record CreditedQuantity(int OriginalLineNumber, decimal Quantity);

/// <summary>
/// FACTURE D'AVOIR. En pratique algerienne, une facture emise ne se supprime ni ne s'annule : elle
/// se corrige par un avoir, piece legale a part entiere, numerotee dans sa propre sequence
/// (<c>AV-{annee}-{sequence:D6}</c>, annee d'emission, comme les factures) et qui designe la
/// facture qu'elle corrige. L'avoir est EMIS DES SA CREATION : il n'a pas de brouillon, son numero
/// est alloue a l'operation et il ne change plus.
///
/// Il credite tout ou partie des lignes de la facture d'origine, jamais plus que ce qui reste a
/// crediter sur chaque ligne (plusieurs avoirs successifs sont possibles). Les montants sont
/// recopies de la facture, au prix et au taux factures, et stockes POSITIFS : c'est la nature du
/// document qui porte le signe. Son emission ecrit au registre TVA ventes une ligne
/// <c>Avoir</c>, retranchee de la TVA collectee par la declaration et la liasse.
///
/// Entite distincte de <see cref="Invoice"/> (et non une facture « de type avoir ») a dessein :
/// les nombreux lecteurs des factures (creances, tableaux de bord, CRM, SIFEC, rapports) comptent
/// des factures dues ou encaissees, et un avoir glisse dans la meme table y serait additionne
/// comme une vente. L'effet de l'avoir sur la facture passe par un seul champ, le cumul credite
/// (<see cref="Invoice.CreditedTotalInclVat"/>), et le statut <see cref="InvoiceStatus.Credited"/>.
/// </summary>
public sealed class CreditNote : AuditableEntity
{
    private readonly List<CreditNoteLine> _lines = new();

    private CreditNote()
    {
    }

    private CreditNote(Invoice original, string reason, DateOnly creditNoteDate)
    {
        OriginalInvoiceId = original.Id;
        OriginalInvoiceNumber = original.Number!;
        OriginalInvoiceDate = original.InvoiceDate;
        CustomerCode = original.CustomerCode;
        HotelUnitCode = original.HotelUnitCode;
        CreditNoteDate = creditNoteDate;
        Reason = reason;

        // L'avoir corrige la facture : il nomme les memes parties, telles qu'elles figurent sur la
        // facture d'origine (identification figee a l'emission de celle-ci).
        CustomerNameSnapshot = original.CustomerNameSnapshot ?? original.CustomerCode;
        CustomerNifSnapshot = original.CustomerNifSnapshot;
        CustomerRcSnapshot = original.CustomerRcSnapshot;
        CustomerAiSnapshot = original.CustomerAiSnapshot;
        CustomerNisSnapshot = original.CustomerNisSnapshot;
        CustomerAddressSnapshot = original.CustomerAddressSnapshot;
        IssuerNameSnapshot = original.IssuerNameSnapshot;
        IssuerNifSnapshot = original.IssuerNifSnapshot;
        IssuerRcSnapshot = original.IssuerRcSnapshot;
        IssuerAiSnapshot = original.IssuerAiSnapshot;
        IssuerNisSnapshot = original.IssuerNisSnapshot;
        IssuerAddressSnapshot = original.IssuerAddressSnapshot;
    }

    /// <summary>
    /// Numero legal de l'avoir : <c>AV-{prefixe}-{annee}-{sequence:D6}</c>, ou
    /// <c>AV-{annee}-{sequence:D6}</c> pour les avoirs emis avant la serie par etablissement.
    /// </summary>
    public string Number { get; private set; } = string.Empty;

    /// <summary>
    /// Prefixe d'etablissement fige dans le numero : non nul, l'avoir appartient a la serie de son
    /// etablissement (<see cref="HotelUnitCode"/>, <see cref="IssuedYear"/>), distincte de celle des
    /// factures. Nul sur les avoirs emis avant la numerotation par etablissement.
    /// </summary>
    public string? NumberPrefix { get; private set; }

    public int IssuedYear { get; private set; }

    public int IssuedSequence { get; private set; }

    public Guid OriginalInvoiceId { get; private set; }

    /// <summary>Numero de la facture corrigee, recopie : l'avoir se lit seul, sans jointure.</summary>
    public string OriginalInvoiceNumber { get; private set; } = string.Empty;

    public DateOnly OriginalInvoiceDate { get; private set; }

    public string CustomerCode { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Date de l'avoir : le jour de son emission (c'est aussi sa date au registre TVA).</summary>
    public DateOnly CreditNoteDate { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    /// <summary>Vrai quand cet avoir acheve de crediter toutes les lignes de la facture.</summary>
    public bool FullyCreditsInvoice { get; private set; }

    public decimal TotalExclVat { get; private set; }

    public decimal TotalVat { get; private set; }

    public decimal TotalInclVat { get; private set; }

    /// <summary>
    /// Droit de timbre CONTRE-PASSE par cet avoir (positif, comme ses autres montants). Zero quand
    /// la facture ne portait pas de droit. Il n'est pas de la TVA et n'entre pas au registre TVA :
    /// il diminue le droit encore du sur la facture (<see cref="Invoice.CreditedStampDuty"/>).
    ///
    /// Regle retenue (a faire valider par un expert-comptable) : apres l'avoir, le droit restant
    /// sur la facture est celui que le bareme donne pour la somme NETTE encore due ; l'avoir
    /// contre-passe la difference. Un avoir qui solde la facture contre-passe donc tout le droit.
    /// </summary>
    public decimal StampDutyAmount { get; private set; }

    /// <summary>Total de l'avoir : TTC + droit de timbre contre-passe.</summary>
    public decimal TotalToRefund => TotalInclVat + StampDutyAmount;

    public DateTimeOffset IssuedAt { get; private set; }

    public string IssuedBy { get; private set; } = string.Empty;

    public string CustomerNameSnapshot { get; private set; } = string.Empty;

    public string? CustomerNifSnapshot { get; private set; }

    public string? CustomerRcSnapshot { get; private set; }

    public string? CustomerAiSnapshot { get; private set; }

    public string? CustomerNisSnapshot { get; private set; }

    public string? CustomerAddressSnapshot { get; private set; }

    public string? IssuerNameSnapshot { get; private set; }

    public string? IssuerNifSnapshot { get; private set; }

    public string? IssuerRcSnapshot { get; private set; }

    public string? IssuerAiSnapshot { get; private set; }

    public string? IssuerNisSnapshot { get; private set; }

    public string? IssuerAddressSnapshot { get; private set; }

    public IReadOnlyCollection<CreditNoteLine> Lines => _lines.AsReadOnly();

    /// <summary>
    /// Emet un avoir contre <paramref name="original"/> et l'enregistre sur la facture (cumul
    /// credite, passage a <see cref="InvoiceStatus.Credited"/> d'une facture Emise entierement
    /// corrigee). <paramref name="requestedLines"/> nul ou vide : avoir TOTAL, toutes les quantites
    /// qui restent a crediter. Sinon avoir PARTIEL, ligne par ligne.
    ///
    /// Regle des montants : une ligne creditee pour une partie de sa quantite vaut quantite x prix
    /// unitaire arrondi au centime, TVA = HT x taux (la regle de <see cref="InvoiceLine"/>), bornes
    /// a ce qui reste a crediter ; la part qui SOLDE une ligne vaut exactement le reste (HT et TVA
    /// de la facture moins ce qui a deja ete credite). Le cumul des avoirs d'une facture retombe
    /// ainsi au centime pres sur la facture, y compris quand sa TVA avait ete figee.
    /// </summary>
    /// <param name="previouslyCreditedLines">Toutes les lignes des avoirs deja emis contre cette facture.</param>
    public static CreditNote IssueAgainst(
        Invoice original,
        IReadOnlyCollection<CreditNoteLine> previouslyCreditedLines,
        IReadOnlyCollection<CreditedQuantity>? requestedLines,
        string reason,
        DateOnly creditNoteDate,
        int year,
        int sequence,
        string userName,
        DateTimeOffset utcNow,
        string? numberPrefix = null,
        StampDutySchedule? stampDutySchedule = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(previouslyCreditedLines);

        if (!original.CanReceiveCreditNote)
        {
            throw new InvalidOperationException(
                "Seule une facture emise (numerotee) peut recevoir une facture d'avoir ; un brouillon se modifie ou s'annule.");
        }

        var normalizedReason = RequireReason(reason);

        var creditedByLine = previouslyCreditedLines
            .GroupBy(line => line.OriginalLineId)
            .ToDictionary(
                group => group.Key,
                group => (
                    Quantity: group.Sum(line => line.Quantity),
                    ExclVat: group.Sum(line => line.LineTotalExclVat),
                    Vat: group.Sum(line => line.VatAmount)));

        var originalLines = original.Lines.OrderBy(line => line.LineNumber).ToArray();

        (decimal Quantity, decimal ExclVat, decimal Vat) AlreadyCredited(InvoiceLine line) =>
            creditedByLine.TryGetValue(line.Id, out var credited) ? credited : (0m, 0m, 0m);

        var targets = new List<(InvoiceLine Line, decimal Quantity)>();

        if (requestedLines is null || requestedLines.Count == 0)
        {
            foreach (var line in originalLines)
            {
                var remaining = line.Quantity - AlreadyCredited(line).Quantity;

                if (remaining > 0m)
                {
                    targets.Add((line, remaining));
                }
            }

            if (targets.Count == 0)
            {
                throw new InvalidOperationException("Cette facture est deja entierement creditee : il ne reste rien a crediter.");
            }
        }
        else
        {
            var duplicates = requestedLines
                .GroupBy(requested => requested.OriginalLineNumber)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            if (duplicates.Length > 0)
            {
                throw new ArgumentException(
                    $"La ligne {duplicates[0]} de la facture est demandee plusieurs fois dans le meme avoir.",
                    nameof(requestedLines));
            }

            foreach (var requested in requestedLines.OrderBy(requested => requested.OriginalLineNumber))
            {
                var line = originalLines.SingleOrDefault(current => current.LineNumber == requested.OriginalLineNumber)
                    ?? throw new ArgumentException(
                        $"La facture {original.Number} n'a pas de ligne {requested.OriginalLineNumber}.",
                        nameof(requestedLines));

                if (requested.Quantity <= 0m)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(requestedLines),
                        requested.Quantity,
                        $"Ligne {line.LineNumber} : la quantite a crediter doit etre strictement positive.");
                }

                if (decimal.Round(requested.Quantity, 3) != requested.Quantity)
                {
                    throw new ArgumentException(
                        $"Ligne {line.LineNumber} : la quantite a crediter a au plus 3 decimales.",
                        nameof(requestedLines));
                }

                var remaining = line.Quantity - AlreadyCredited(line).Quantity;

                if (requested.Quantity > remaining)
                {
                    throw new InvalidOperationException(
                        $"Ligne {line.LineNumber} : {requested.Quantity} demande(s) mais seulement {remaining} reste(nt) a crediter.");
                }

                targets.Add((line, requested.Quantity));
            }
        }

        var creditNote = new CreditNote(original, normalizedReason, creditNoteDate);
        var lineNumber = 1;

        foreach (var (line, quantity) in targets)
        {
            var already = AlreadyCredited(line);
            var remainingExclVat = line.LineTotalExclVat - already.ExclVat;
            var remainingVat = line.VatAmount - already.Vat;

            decimal exclVat;
            decimal vat;

            if (quantity == line.Quantity - already.Quantity)
            {
                // La part qui solde la ligne : exactement ce qui reste, au centime.
                exclVat = remainingExclVat;
                vat = remainingVat;
            }
            else
            {
                exclVat = Math.Min(InvoiceLine.RoundMoney(quantity * line.UnitPrice), remainingExclVat);
                vat = Math.Min(InvoiceLine.ComputeVatAmount(exclVat, line.VatRate), remainingVat);
            }

            creditNote._lines.Add(new CreditNoteLine(lineNumber++, line, quantity, exclVat, vat));
        }

        creditNote.TotalExclVat = creditNote._lines.Sum(line => line.LineTotalExclVat);
        creditNote.TotalVat = creditNote._lines.Sum(line => line.VatAmount);
        creditNote.TotalInclVat = creditNote.TotalExclVat + creditNote.TotalVat;

        if (creditNote.TotalInclVat <= 0m)
        {
            throw new InvalidOperationException("Un avoir d'un montant nul n'a pas de raison d'etre : rien n'est credite.");
        }

        var creditedNow = targets.ToDictionary(target => target.Line.Id, target => target.Quantity);

        creditNote.FullyCreditsInvoice = originalLines.All(line =>
            AlreadyCredited(line).Quantity + creditedNow.GetValueOrDefault(line.Id) >= line.Quantity);

        creditNote.SetNumber(numberPrefix is null ? null : HotelUnit.NormalizeDocumentPrefix(numberPrefix), year, sequence);
        creditNote.IssuedAt = utcNow;
        creditNote.IssuedBy = string.IsNullOrWhiteSpace(userName) ? "system" : userName.Trim();
        creditNote.MarkCreated(userName, utcNow);

        // Contre-passation du droit de timbre : le droit qui reste sur la facture est celui du bareme
        // sur la somme nette encore due apres cet avoir (zero quand l'avoir la solde).
        if (original.StampDutyDue > 0m)
        {
            var netAfter = Math.Max(0m, original.AmountDue - creditNote.TotalInclVat);
            var remainingDuty = netAfter == 0m
                ? 0m
                : (stampDutySchedule ?? StampDutySchedule.CreateDefault()).ComputeDuty(netAfter);

            creditNote.StampDutyAmount = Math.Clamp(original.StampDutyDue - remainingDuty, 0m, original.StampDutyDue);
        }

        original.RegisterCreditNote(creditNote.TotalInclVat, creditNote.StampDutyAmount, creditNote.FullyCreditsInvoice);

        return creditNote;
    }

    /// <summary>Ancien format, sans prefixe d'etablissement (avoirs emis avant la serie par etablissement).</summary>
    public static string FormatNumber(int year, int sequence)
    {
        return $"AV-{year}-{sequence:D6}";
    }

    /// <summary>Numero d'un avoir de la serie d'un etablissement : <c>AV-{prefixe}-{annee}-{sequence:D6}</c>.</summary>
    public static string FormatNumber(string? prefix, int year, int sequence)
    {
        return prefix is null ? FormatNumber(year, sequence) : $"AV-{prefix}-{year}-{sequence:D6}";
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

    private static string RequireReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Le motif de l'avoir est obligatoire.", nameof(reason));
        }

        var trimmed = reason.Trim();

        if (trimmed.Length > 500)
        {
            throw new ArgumentException("Le motif de l'avoir ne peut pas depasser 500 caracteres.", nameof(reason));
        }

        return trimmed;
    }
}
