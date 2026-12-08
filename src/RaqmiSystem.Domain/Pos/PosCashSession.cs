namespace RaqmiSystem.Domain.Pos;

public enum PosCashSessionStatus
{
    Open = 1,
    Closed = 2
}

/// <summary>
/// UNE SESSION DE CAISSE : l'ouverture du tiroir par un caissier, les encaissements de son
/// service, et la cloture Z qui compte ce qu'il rend.
///
/// POURQUOI ELLE EXISTE, ET POURQUOI ELLE EST OBLIGATOIRE. Un point de vente qui encaisse sans
/// session produit de l'argent que personne ne peut compter : a la fin du service, il n'existe
/// aucun montant attendu a confronter au tiroir, donc aucun ecart imputable a quelqu'un. C'est
/// exactement la faille par laquelle disparait la recette d'un bar. Le module refuse donc tout
/// reglement en especes ou par carte hors d'une session ouverte - ce n'est pas une commodite,
/// c'est le controle interne du module.
///
/// CE QUE LE Z COMPARE. <see cref="ExpectedCash"/> = fond de caisse + especes encaissees pendant
/// la session. <see cref="CountedCash"/> = ce que le caissier a physiquement compte.
/// <see cref="Variance"/> = compte - attendu, signe : negatif il manque, positif il y a trop. Les
/// deux sont conserves : on ne corrige jamais l'attendu pour faire tomber l'ecart a zero, sinon
/// l'ecart disparait au moment precis ou il devient interessant.
///
/// <see cref="CardCollected"/> est un TOTAL DE CONTROLE, pas de la caisse : il sert a rapprocher
/// le terminal de paiement, dont le bordereau est independant du tiroir.
///
/// LIMITE ASSUMEE : les transferts sur note de chambre ne sont PAS rattaches a une session. Ils
/// n'entrent dans aucun tiroir et sont encaisses par le PMS au depart du client ; les compter ici
/// ferait compter deux fois le meme argent. Ils se lisent par ticket et par journee, pas par Z.
/// </summary>
public sealed class PosCashSession
{
    public const int ActorMaxLength = 160;

    public const int ClosingNotesMaxLength = 500;

    private PosCashSession()
    {
    }

    public PosCashSession(Guid outletId, DateOnly businessDate, decimal openingFloat, DateTimeOffset openedAt, string openedBy)
    {
        OutletId = outletId;
        BusinessDate = businessDate;
        OpeningFloat = RequireMoney(openingFloat, nameof(openingFloat));
        OpenedAt = openedAt;
        OpenedBy = PosText.Require(openedBy, nameof(openedBy), ActorMaxLength);
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OutletId { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    /// <summary>Fond de caisse depose dans le tiroir a l'ouverture.</summary>
    public decimal OpeningFloat { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public string OpenedBy { get; private set; } = string.Empty;

    public PosCashSessionStatus Status { get; private set; } = PosCashSessionStatus.Open;

    /// <summary>Especes encaissees pendant la session. Accumule reglement par reglement.</summary>
    public decimal CashCollected { get; private set; }

    /// <summary>Carte encaissee pendant la session : total de controle du terminal.</summary>
    public decimal CardCollected { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    /// <summary>Especes physiquement comptees a la cloture.</summary>
    public decimal? CountedCash { get; private set; }

    /// <summary>Ecart de caisse, fige a la cloture : compte - attendu.</summary>
    public decimal? Variance { get; private set; }

    public string? ClosingNotes { get; private set; }

    /// <summary>Ce que le tiroir devrait contenir : fond de caisse + especes encaissees.</summary>
    public decimal ExpectedCash => PosText.RoundMoney(OpeningFloat + CashCollected);

    public bool IsOpen => Status == PosCashSessionStatus.Open;

    /// <summary>
    /// Enregistre un encaissement dans la session, dans la MEME transaction que le reglement qui
    /// le produit. C'est la session qui tient ses propres totaux, et non le service qui les
    /// recalcule a la cloture : un total recalcule ailleurs finit toujours par diverger de celui
    /// qui a servi a refuser ou accepter un geste.
    /// </summary>
    public void RecordCollection(PosPaymentKind kind, decimal amount)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("La session de caisse est close : elle n'encaisse plus.");
        }

        switch (kind)
        {
            case PosPaymentKind.Cash:
                CashCollected = PosText.RoundMoney(CashCollected + amount);
                break;

            case PosPaymentKind.Card:
                CardCollected = PosText.RoundMoney(CardCollected + amount);
                break;

            default:
                throw new InvalidOperationException("Un transfert chambre n'entre pas dans une session de caisse.");
        }
    }

    /// <summary>
    /// Cloture Z. L'appelant garantit qu'aucun ticket du point de vente n'est encore en attente
    /// de reglement : cette verification demande la base, elle ne peut pas vivre ici.
    /// </summary>
    public void Close(decimal countedCash, string? closingNotes, DateTimeOffset now, string closedBy)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette session de caisse est deja close.");
        }

        CountedCash = RequireMoney(countedCash, nameof(countedCash));
        Variance = PosText.RoundMoney(CountedCash.Value - ExpectedCash);
        ClosingNotes = PosText.Optional(closingNotes, nameof(closingNotes), ClosingNotesMaxLength);
        ClosedAt = now;
        ClosedBy = PosText.Require(closedBy, nameof(closedBy), ActorMaxLength);
        Status = PosCashSessionStatus.Closed;
    }

    private static decimal RequireMoney(decimal value, string argumentName)
    {
        if (value < 0m || value > 100_000_000m)
        {
            throw new ArgumentException("Le montant doit etre positif et rester sous 100 000 000.", argumentName);
        }

        if (decimal.Round(value, 2) != value)
        {
            throw new ArgumentException("Le montant ne peut pas porter plus de deux decimales.", argumentName);
        }

        return value;
    }
}
