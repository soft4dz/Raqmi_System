using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Purchasing;

/// <summary>
/// Un pli : l'offre d'un fournisseur sur tout ou partie des lots d'une consultation.
///
/// IL EST SCELLE JUSQU'A L'OUVERTURE. Le domaine le stocke en clair - chiffrer en base ne
/// protegerait de rien, l'application dechiffrerait pour afficher - mais il ne le laisse pas
/// PROJETER : <see cref="Tender.BidsAreReadable"/> commande, et le service refuse de composer le
/// moindre montant tant qu'il est faux. La garde est au serveur parce qu'un ecran qui masque une
/// colonne n'arrete personne qui tient un client HTTP, et parce que celui qui depouille est
/// souvent celui qui a acces a la base.
/// </summary>
public sealed class TenderBid
{
    public const int NoteMaxLength = 1000;

    private readonly List<TenderBidLine> lines = [];

    private TenderBid()
    {
    }

    internal TenderBid(Guid tenderId, string supplierCode, DateOnly submittedOn, string? note, DateTimeOffset now, string actor)
    {
        Id = Guid.NewGuid();
        TenderId = tenderId;
        SupplierCode = supplierCode;
        SubmittedOn = submittedOn;
        Note = DomainText.Optional(note, nameof(note), NoteMaxLength);
        RecordedAt = now;
        RecordedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public Guid Id { get; private set; }

    public Guid TenderId { get; private set; }

    public string SupplierCode { get; private set; } = string.Empty;

    /// <summary>Date portee par le pli. Elle est comparee a la date limite, pas l'heure de saisie.</summary>
    public DateOnly SubmittedOn { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Quand le pli a ete ENREGISTRE dans le produit, qui n'est pas sa date de depot.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public IReadOnlyCollection<TenderBidLine> Lines => lines;

    /// <summary>Total du pli, tous lots chiffres confondus.</summary>
    public decimal Total => lines.Sum(line => line.Amount);

    /// <summary>
    /// Chiffre un lot. Un pli qui ne chiffre pas tous les lots est parfaitement valide : c'est le
    /// principe meme de l'allotissement, un fournisseur ne repond que sur ce qu'il sait faire.
    /// </summary>
    public TenderBidLine Quote(Guid tenderLotId, decimal amount, int? deliveryDays)
    {
        if (lines.Any(line => line.TenderLotId == tenderLotId))
        {
            throw new InvalidOperationException("Ce pli chiffre déjà ce lot.");
        }

        var line = new TenderBidLine(Id, tenderLotId, amount, deliveryDays);
        lines.Add(line);

        return line;
    }
}

/// <summary>Le chiffrage d'UN lot par UN pli.</summary>
public sealed class TenderBidLine
{
    private TenderBidLine()
    {
    }

    internal TenderBidLine(Guid tenderBidId, Guid tenderLotId, decimal amount, int? deliveryDays)
    {
        if (deliveryDays is { } days && days < 0)
        {
            throw new ArgumentException("Un délai de livraison ne se compte pas en jours négatifs.", nameof(deliveryDays));
        }

        Id = Guid.NewGuid();
        TenderBidId = tenderBidId;
        TenderLotId = tenderLotId;
        Amount = DomainText.RequirePositiveAmount(amount, nameof(amount), 9_999_999_999.99m);
        DeliveryDays = deliveryDays;
    }

    public Guid Id { get; private set; }

    public Guid TenderBidId { get; private set; }

    public Guid TenderLotId { get; private set; }

    /// <summary>Montant propose pour le lot, toutes taxes comprises telles que le pli les annonce.</summary>
    public decimal Amount { get; private set; }

    public int? DeliveryDays { get; private set; }
}
