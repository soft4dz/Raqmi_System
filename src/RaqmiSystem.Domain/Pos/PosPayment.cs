namespace RaqmiSystem.Domain.Pos;

/// <summary>
/// Comment un ticket est regle.
///
/// <c>Cash</c> et <c>Card</c> font ENTRER DE L'ARGENT au point de vente : ils exigent une session
/// de caisse ouverte et produisent un encaissement reel en tresorerie.
/// <c>RoomTransfer</c> n'en fait entrer aucun : la consommation part sur la note d'une chambre et
/// sera encaissee au depart du client, par le PMS. Confondre les deux ferait compter deux fois le
/// meme argent - une fois au bar, une fois a la reception.
/// </summary>
public enum PosPaymentKind
{
    Cash = 1,
    Card = 2,
    RoomTransfer = 3
}

/// <summary>
/// Un reglement pose sur un ticket. Un ticket peut en porter plusieurs : au restaurant, deux
/// convives qui partagent l'addition sont la regle, pas l'exception - d'ou des reglements
/// PARTIELS additionnes jusqu'au solde, et non un mode de paiement unique par ticket.
///
/// LES TROIS IDENTIFIANTS EXTERNES SONT LA PREUVE, PAS UNE DECORATION. Un reglement en especes ou
/// par carte porte <see cref="CashReceiptId"/>, l'encaissement cree par le module Tresorerie ; un
/// transfert chambre porte <see cref="ReservationId"/> et <see cref="FolioSourceReference"/>, la
/// cle d'idempotence de la ligne posee sur le folio. Un reglement sans son identifiant externe
/// serait de l'argent que le ticket declare encaisse et que personne ne retrouve.
/// </summary>
public sealed class PosPayment
{
    public const int ReferenceMaxLength = 64;

    private PosPayment()
    {
    }

    internal PosPayment(Guid orderId, PosPaymentKind kind, decimal amount, Guid? sessionId, DateTimeOffset recordedAt, string recordedBy)
    {
        OrderId = orderId;
        Kind = RequireKind(kind);
        Amount = RequireAmount(amount);
        SessionId = sessionId;
        RecordedAt = recordedAt;
        RecordedBy = PosText.Require(recordedBy, nameof(recordedBy), 160);
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OrderId { get; private set; }

    public PosPaymentKind Kind { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Session de caisse qui a encaisse. Nulle pour un transfert chambre, qui n'encaisse rien.</summary>
    public Guid? SessionId { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    /// <summary>Encaissement cree en tresorerie, pour les especes et la carte.</summary>
    public Guid? CashReceiptId { get; private set; }

    /// <summary>Dossier de reservation qui porte la consommation, pour un transfert chambre.</summary>
    public Guid? ReservationId { get; private set; }

    /// <summary>
    /// Cle d'idempotence de la ligne de folio produite par ce transfert : un rejeu ne peut pas
    /// poser deux fois la meme consommation sur la note du client (index unique cote base).
    /// </summary>
    public string? FolioSourceReference { get; private set; }

    public void AttachCashReceipt(Guid cashReceiptId)
    {
        if (Kind == PosPaymentKind.RoomTransfer)
        {
            throw new InvalidOperationException("Un transfert chambre n'encaisse rien : il ne porte pas d'encaissement.");
        }

        if (CashReceiptId is not null)
        {
            throw new InvalidOperationException("Ce reglement porte deja un encaissement.");
        }

        CashReceiptId = cashReceiptId;
    }

    public void AttachFolioTransfer(Guid reservationId, string sourceReference)
    {
        if (Kind != PosPaymentKind.RoomTransfer)
        {
            throw new InvalidOperationException("Seul un transfert chambre se rattache a un folio.");
        }

        if (ReservationId is not null)
        {
            throw new InvalidOperationException("Ce reglement est deja rattache a un dossier.");
        }

        ReservationId = reservationId;
        FolioSourceReference = PosText.Require(sourceReference, nameof(sourceReference), ReferenceMaxLength);
    }

    internal static PosPaymentKind RequireKind(PosPaymentKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentException("Mode de reglement inconnu.", nameof(kind));
        }

        return kind;
    }

    private static decimal RequireAmount(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new ArgumentException("Un reglement porte un montant strictement positif.", nameof(amount));
        }

        if (decimal.Round(amount, 2) != amount)
        {
            throw new ArgumentException("Un reglement ne peut pas porter plus de deux decimales.", nameof(amount));
        }

        return amount;
    }
}
