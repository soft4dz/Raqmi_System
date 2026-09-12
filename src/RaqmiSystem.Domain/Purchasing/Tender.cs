using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Purchasing;

public enum TenderStatus
{
    /// <summary>En preparation : les lots se composent, rien n'est encore public.</summary>
    Brouillon,

    /// <summary>Publie : les plis peuvent etre deposes jusqu'a la date limite.</summary>
    Publie,

    /// <summary>Les plis ont ete ouverts. Aucun depot n'est plus accepte, les montants sont lisibles.</summary>
    Ouvert,

    /// <summary>Tous les lots ont recu leur attribution, ou ont ete declares infructueux.</summary>
    Attribue,

    /// <summary>Abandonne avant terme, avec un motif.</summary>
    Annule
}

/// <summary>
/// Une consultation : des lots mis en concurrence, des plis deposes par des fournisseurs, une
/// ouverture datee, puis une attribution lot par lot.
///
/// LE SECRET DES PLIS EST L'INVARIANT CENTRAL, ET IL EST PORTE ICI. Un appel d'offres dont on peut
/// lire les montants avant l'ouverture n'est pas un appel d'offres : c'est une negociation ou le
/// dernier arrive gagne. Tant que <see cref="Status"/> n'est pas <see cref="TenderStatus.Ouvert"/>,
/// aucun montant de pli ne sort du domaine - <see cref="TenderBid.IsReadable"/> est faux et le
/// service refuse de les projeter. La regle vit dans le domaine et non dans l'ecran, parce qu'un
/// ecran qui masque une colonne n'empeche personne d'appeler la route.
///
/// L'OUVERTURE EST UN ACTE UNIQUE ET DATE. Elle ne se rejoue pas : une seconde ouverture voudrait
/// dire qu'entre les deux, quelqu'un a pu deposer en connaissant les offres deja faites.
/// </summary>
public sealed class Tender : AuditableEntity
{
    public const int ReferenceMaxLength = 40;
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int ReasonMaxLength = 1000;

    private readonly List<TenderLot> lots = [];
    private readonly List<TenderBid> bids = [];

    private Tender()
    {
    }

    public Tender(
        string reference,
        string title,
        string? description,
        string? hotelUnitCode,
        DateOnly submissionDeadline,
        DateTimeOffset now,
        string actor)
    {
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Description = DomainText.Optional(description, nameof(description), DescriptionMaxLength);
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        SubmissionDeadline = submissionDeadline;
        MarkCreated(actor, now);
    }

    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string? HotelUnitCode { get; private set; }

    /// <summary>Dernier jour ou un pli peut etre depose. Un depot le jour meme est accepte.</summary>
    public DateOnly SubmissionDeadline { get; private set; }

    public TenderStatus Status { get; private set; } = TenderStatus.Brouillon;

    public DateTimeOffset? PublishedAt { get; private set; }

    public DateTimeOffset? OpenedAt { get; private set; }

    public string? OpenedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosureReason { get; private set; }

    public IReadOnlyCollection<TenderLot> Lots => lots;

    public IReadOnlyCollection<TenderBid> Bids => bids;

    /// <summary>Vrai une fois l'ouverture faite : c'est la seule porte vers les montants.</summary>
    public bool BidsAreReadable => Status is TenderStatus.Ouvert or TenderStatus.Attribue;

    // ------------------------------------------------------------------ preparation

    public void Amend(string title, string? description, DateOnly submissionDeadline, DateTimeOffset now, string actor)
    {
        RequireStatus(TenderStatus.Brouillon, "Seule une consultation en brouillon se modifie.");

        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Description = DomainText.Optional(description, nameof(description), DescriptionMaxLength);
        SubmissionDeadline = submissionDeadline;
        MarkUpdated(actor, now);
    }

    public TenderLot AddLot(int lotNumber, string label, decimal quantity, string unit, decimal? estimatedAmount)
    {
        RequireStatus(TenderStatus.Brouillon, "Les lots se composent avant la publication.");

        if (lots.Any(lot => lot.LotNumber == lotNumber))
        {
            throw new InvalidOperationException($"Le lot n° {lotNumber} existe déjà dans cette consultation.");
        }

        var lot = new TenderLot(Id, lotNumber, label, quantity, unit, estimatedAmount);
        lots.Add(lot);

        return lot;
    }

    public void RemoveLot(Guid lotId)
    {
        RequireStatus(TenderStatus.Brouillon, "Les lots se composent avant la publication.");

        var lot = lots.FirstOrDefault(candidate => candidate.Id == lotId)
            ?? throw new InvalidOperationException("Lot introuvable dans cette consultation.");

        lots.Remove(lot);
    }

    /// <summary>
    /// Rend la consultation ouverte au depot. UNE CONSULTATION SANS LOT NE SE PUBLIE PAS : il n'y
    /// aurait rien a chiffrer, et un fournisseur qui recoit une consultation vide comprend qu'on
    /// lui fait perdre son temps.
    /// </summary>
    public void Publish(DateTimeOffset now, string actor)
    {
        RequireStatus(TenderStatus.Brouillon, "Cette consultation est déjà publiée ou close.");

        if (lots.Count == 0)
        {
            throw new InvalidOperationException("Une consultation sans lot ne se publie pas : ajoutez au moins un lot.");
        }

        Status = TenderStatus.Publie;
        PublishedAt = now;
        MarkUpdated(actor, now);
    }

    // ------------------------------------------------------------------ depot des plis

    /// <summary>
    /// Enregistre un pli. Son contenu reste SCELLE jusqu'a l'ouverture : le domaine le stocke, il
    /// ne le laisse pas lire (voir <see cref="BidsAreReadable"/>).
    /// </summary>
    public TenderBid SubmitBid(string supplierCode, DateOnly submittedOn, string? note, DateTimeOffset now, string actor)
    {
        RequireStatus(TenderStatus.Publie, "Les plis ne se déposent que sur une consultation publiée.");

        if (submittedOn > SubmissionDeadline)
        {
            throw new InvalidOperationException(
                $"La date limite de dépôt est le {SubmissionDeadline:dd/MM/yyyy} : ce pli arrive trop tard.");
        }

        var code = DomainText.RequireCode(supplierCode, nameof(supplierCode));

        if (bids.Any(bid => string.Equals(bid.SupplierCode, code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"Le fournisseur « {code} » a déjà déposé un pli. Retirez le premier pour en déposer un autre.");
        }

        var submitted = new TenderBid(Id, code, submittedOn, note, now, actor);
        bids.Add(submitted);
        MarkUpdated(actor, now);

        return submitted;
    }

    public void WithdrawBid(Guid bidId, DateTimeOffset now, string actor)
    {
        RequireStatus(TenderStatus.Publie, "Un pli ne se retire qu'avant l'ouverture.");

        var bid = bids.FirstOrDefault(candidate => candidate.Id == bidId)
            ?? throw new InvalidOperationException("Pli introuvable dans cette consultation.");

        bids.Remove(bid);
        MarkUpdated(actor, now);
    }

    // ------------------------------------------------------------------ ouverture

    /// <summary>
    /// Ouvre les plis. ACTE UNIQUE ET DATE : il n'existe aucun chemin de retour, parce qu'une
    /// seconde ouverture signifierait que quelqu'un a pu deposer entre les deux en connaissant les
    /// offres deja faites. C'est de cet instant que les montants deviennent lisibles.
    ///
    /// Une consultation SANS AUCUN PLI s'ouvre quand meme : « infructueux » est un resultat, et le
    /// constater demande de l'acter, pas de laisser la consultation ouverte indefiniment.
    /// </summary>
    public void Open(DateTimeOffset now, string actor)
    {
        RequireStatus(TenderStatus.Publie, "Seule une consultation publiée s'ouvre, et une seule fois.");

        Status = TenderStatus.Ouvert;
        OpenedAt = now;
        OpenedBy = DomainText.Require(actor, nameof(actor), 160);
        MarkUpdated(actor, now);
    }

    // ------------------------------------------------------------------ attribution

    /// <summary>
    /// Attribue un lot a un soumissionnaire. Trois gardes, toutes portees ici :
    ///
    /// 1. on n'attribue qu'APRES l'ouverture - avant, personne ne connait les montants ;
    /// 2. on n'attribue qu'a un fournisseur AYANT CHIFFRE CE LOT - attribuer a quelqu'un qui n'a
    ///    rien propose dessus n'est pas une attribution, c'est un gre a gre deguise ;
    /// 3. attribuer AILLEURS QU'AU MOINS-DISANT exige un motif ecrit. Cela arrive tous les jours
    ///    pour de bonnes raisons - delai, qualite, capacite - et ce qui est inacceptable n'est pas
    ///    de le faire, c'est de le faire sans que personne ne l'ait dit.
    /// </summary>
    public void AwardLot(Guid lotId, string supplierCode, string? reason, DateTimeOffset now, string actor)
    {
        if (Status is not TenderStatus.Ouvert)
        {
            throw new InvalidOperationException("Les lots s'attribuent après l'ouverture des plis.");
        }

        var lot = lots.FirstOrDefault(candidate => candidate.Id == lotId)
            ?? throw new InvalidOperationException("Lot introuvable dans cette consultation.");

        var code = DomainText.RequireCode(supplierCode, nameof(supplierCode));

        var offers = bids
            .Select(bid => (bid, line: bid.Lines.FirstOrDefault(line => line.TenderLotId == lotId)))
            .Where(pair => pair.line is not null)
            .Select(pair => (pair.bid.SupplierCode, Amount: pair.line!.Amount))
            .ToArray();

        var chosen = offers.FirstOrDefault(offer =>
            string.Equals(offer.SupplierCode, code, StringComparison.OrdinalIgnoreCase));

        if (chosen.SupplierCode is null)
        {
            throw new InvalidOperationException(
                $"Le fournisseur « {code} » n'a pas chiffré ce lot : il ne peut pas en être attributaire.");
        }

        var lowest = offers.Min(offer => offer.Amount);
        var isLowest = chosen.Amount <= lowest;
        var written = DomainText.Optional(reason, nameof(reason), ReasonMaxLength);

        if (!isLowest && string.IsNullOrWhiteSpace(written))
        {
            throw new InvalidOperationException(
                "Cette offre n'est pas la moins-disante : écrivez le motif du choix (délai, qualité, capacité…).");
        }

        lot.Award(code, chosen.Amount, written, isLowest, now);
        MarkUpdated(actor, now);
        RefreshAwardCompletion(now, actor);
    }

    /// <summary>Constate qu'un lot n'a recu aucune offre recevable. Motif obligatoire.</summary>
    public void DeclareLotUnsuccessful(Guid lotId, string reason, DateTimeOffset now, string actor)
    {
        if (Status is not TenderStatus.Ouvert)
        {
            throw new InvalidOperationException("Un lot se déclare infructueux après l'ouverture des plis.");
        }

        var lot = lots.FirstOrDefault(candidate => candidate.Id == lotId)
            ?? throw new InvalidOperationException("Lot introuvable dans cette consultation.");

        lot.DeclareUnsuccessful(DomainText.Require(reason, nameof(reason), ReasonMaxLength), now);
        MarkUpdated(actor, now);
        RefreshAwardCompletion(now, actor);
    }

    public void Cancel(string reason, DateTimeOffset now, string actor)
    {
        if (Status is TenderStatus.Attribue or TenderStatus.Annule)
        {
            throw new InvalidOperationException("Cette consultation est déjà close.");
        }

        Status = TenderStatus.Annule;
        ClosedAt = now;
        ClosureReason = DomainText.Require(reason, nameof(reason), ReasonMaxLength);
        MarkUpdated(actor, now);
    }

    // Une consultation bascule en « Attribuee » d'elle-meme quand plus aucun lot n'attend : c'est
    // un etat DERIVE de ses lots, jamais saisi - le saisir permettrait de la declarer terminee en
    // laissant un lot en suspens.
    private void RefreshAwardCompletion(DateTimeOffset now, string actor)
    {
        if (lots.All(lot => lot.IsSettled))
        {
            Status = TenderStatus.Attribue;
            ClosedAt = now;
            MarkUpdated(actor, now);
        }
    }

    private void RequireStatus(TenderStatus expected, string message)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException(message);
        }
    }
}
