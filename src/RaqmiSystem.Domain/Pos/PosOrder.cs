namespace RaqmiSystem.Domain.Pos;

/// <summary>Un cumul TTC par taux de TVA, pour un ticket qui melange plusieurs taux.</summary>
public sealed record PosVatGroup(decimal VatRate, decimal AmountInclVat);

/// <summary>Une quantite a sortir du stock, par code article du referentiel Catalogue.</summary>
public sealed record PosStockLine(string ArticleCode, decimal Quantity);

/// <summary>
/// LE TICKET. Racine de l'agregat : lignes et reglements ne vivent que par lui, et toutes les
/// regles de vente du module sont ici plutot que dans le service - c'est ce qui permet de les
/// tester sans base et de garantir qu'un second appelant (une borne, une commande au comptoir,
/// un import) ne puisse pas en inventer d'autres.
///
/// LES QUATRE REGLES QUI COMPTENT.
///
/// 1. UNE LIGNE NE S'AJOUTE QU'A TICKET OUVERT. Apres le service, l'addition est annoncee au
///    client : y ajouter une ligne changerait un montant deja dit a voix haute.
///
/// 2. LE SERVICE EXIGE QUE TOUT SOIT PRET. Un ticket sans ligne ne se sert pas, et une ligne
///    encore en cuisine interdit d'annoncer l'addition.
///
/// 3. LE REGLEMENT EST PARTIEL PAR NATURE. Deux convives qui partagent l'addition sont la regle ;
///    le ticket accumule les reglements jusqu'a son solde et bascule seul en <c>Settled</c>. Un
///    reglement qui depasse le solde est refuse plutot qu'arrondi : rendre la monnaie est un
///    geste de caisse, pas une ecriture.
///
/// 4. L'ANNULATION EST IMPOSSIBLE DES LE PREMIER REGLEMENT. Un ticket paye ne s'annule pas, il
///    se contre-passe - et cette contre-passe n'existe pas encore dans le module, ce qui est dit
///    tel quel dans docs/modules/pos.md plutot que masque par une annulation qui effacerait de
///    l'argent encaisse.
///
/// <see cref="Version"/> est un jeton de concurrence : deux serveurs sur la meme table ne
/// peuvent pas ecrire l'un par-dessus l'autre, le second est refuse et rafraichit.
/// </summary>
public sealed class PosOrder
{
    public const int TicketNumberMaxLength = 32;

    public const int CancellationReasonMaxLength = 300;

    public const int MaxLines = 200;

    private readonly List<PosOrderLine> lines = [];

    private readonly List<PosPayment> payments = [];

    private PosOrder()
    {
    }

    public PosOrder(Guid outletId, string ticketNumber, int tableNumber, DateOnly businessDate, DateTimeOffset openedAt)
    {
        OutletId = outletId;
        TicketNumber = PosText.RequireCode(ticketNumber, nameof(ticketNumber), TicketNumberMaxLength);
        TableNumber = RequireTableNumber(tableNumber);
        BusinessDate = businessDate;
        CreatedAt = openedAt;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OutletId { get; private set; }

    /// <summary>
    /// Numero de ticket, alloue a l'ouverture et jamais reutilise. Il sert de reference partout
    /// ou le ticket sort du module : encaissement en tresorerie, sortie de stock, ligne de folio.
    /// Alloue a l'OUVERTURE et non au reglement, pour qu'un serveur puisse le lire et l'annoncer
    /// pendant tout le service ; un numero brule par un ticket annule est sans consequence, a la
    /// difference d'un numero de facture.
    /// </summary>
    public string TicketNumber { get; private set; } = string.Empty;

    /// <summary>Numero de table, ou 0 pour une vente au comptoir.</summary>
    public int TableNumber { get; private set; }

    /// <summary>
    /// Date metier du point de vente au moment de l'ouverture, et non la date systeme : un
    /// ticket ouvert a 01h00 appartient au service de la veille tant que la journee n'est pas
    /// cloturee. Meme principe que <c>BusinessDay</c> cote hebergement.
    /// </summary>
    public DateOnly BusinessDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public PosOrderStatus Status { get; private set; } = PosOrderStatus.Open;

    public DateTimeOffset? ServedAt { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public Guid Version { get; private set; } = Guid.NewGuid();

    public IReadOnlyList<PosOrderLine> Lines => lines;

    public IReadOnlyList<PosPayment> Payments => payments;

    public decimal Total => PosText.RoundMoney(lines.Sum(line => line.LineTotal));

    public decimal AmountPaid => PosText.RoundMoney(payments.Sum(payment => payment.Amount));

    public decimal Balance => PosText.RoundMoney(Total - AmountPaid);

    public bool IsClosed => Status is PosOrderStatus.Settled or PosOrderStatus.Cancelled;

    /// <summary>Cumul TTC par taux de TVA : un ticket qui melange 9 et 19 produit deux groupes.</summary>
    public IReadOnlyList<PosVatGroup> VatGroups()
    {
        return lines
            .GroupBy(line => line.VatRate)
            .Select(group => new PosVatGroup(group.Key, PosText.RoundMoney(group.Sum(line => line.LineTotal))))
            .OrderBy(group => group.VatRate)
            .ToList();
    }

    /// <summary>
    /// Ce que le ticket doit sortir du stock : les lignes rattachees a un article, cumulees par
    /// code. Les lignes sans article (prestations) n'apparaissent pas - elles n'ont rien a sortir.
    /// </summary>
    public IReadOnlyList<PosStockLine> StockLines()
    {
        return lines
            .Where(line => line.ArticleCode is not null)
            .GroupBy(line => line.ArticleCode!)
            .Select(group => new PosStockLine(group.Key, group.Sum(line => line.Quantity)))
            .OrderBy(line => line.ArticleCode, StringComparer.Ordinal)
            .ToList();
    }

    public PosOrderLine AddLine(PosProduct product, int quantity, string? notes)
    {
        RequireOpen("Le ticket n'est plus ouvert : plus aucune ligne ne peut y etre ajoutee.");

        if (product.OutletId != OutletId)
        {
            throw new ArgumentException("Ce produit n'appartient pas au point de vente du ticket.", nameof(product));
        }

        if (!product.IsActive)
        {
            throw new InvalidOperationException($"Le produit {product.Name} ne figure plus sur la carte.");
        }

        if (lines.Count >= MaxLines)
        {
            throw new InvalidOperationException($"Un ticket ne peut pas porter plus de {MaxLines} lignes.");
        }

        var line = new PosOrderLine(Id, product, quantity, notes);
        lines.Add(line);
        Touch();

        return line;
    }

    /// <summary>
    /// Envoie en preparation toutes les lignes encore en brouillon. Rend les lignes envoyees,
    /// pour que l'appelant sache ce qui part au poste sans le recalculer.
    /// </summary>
    public IReadOnlyList<PosOrderLine> SendPendingLines()
    {
        RequireOpen("Le ticket n'est plus ouvert : il n'y a plus rien a envoyer.");

        var pending = lines.Where(line => line.Status == PosLineStatus.Draft).ToList();

        if (pending.Count == 0)
        {
            throw new InvalidOperationException("Aucune ligne en brouillon a envoyer.");
        }

        foreach (var line in pending)
        {
            line.Advance(PosLineStatus.Sent);
        }

        Touch();

        return pending;
    }

    public void AdvanceLine(Guid lineId, PosLineStatus target)
    {
        RequireOpen("Le ticket n'est plus ouvert : la preparation est terminee.");

        var line = lines.SingleOrDefault(current => current.Id == lineId)
            ?? throw new ArgumentException("Ligne introuvable sur ce ticket.", nameof(lineId));

        line.Advance(target);
        Touch();
    }

    /// <summary>
    /// Clot le service : le ticket ne bouge plus, l'addition est arretee. Un ticket dont le total
    /// est nul - une tournee offerte, un couvert entierement remise - est solde dans le meme
    /// geste : il n'y a rien a encaisser, et le laisser en attente de reglement bloquerait la
    /// cloture de caisse pour un ticket qui ne doit rien.
    /// </summary>
    public void MarkServed(DateTimeOffset now)
    {
        RequireOpen("Le service de ce ticket est deja termine.");

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("Un ticket sans ligne ne peut pas etre servi.");
        }

        if (lines.Any(line => line.Status != PosLineStatus.Ready))
        {
            throw new InvalidOperationException("Toutes les lignes doivent etre pretes avant de terminer le service.");
        }

        Status = PosOrderStatus.Served;
        ServedAt = now;

        if (Total == 0m)
        {
            Status = PosOrderStatus.Settled;
            SettledAt = now;
        }

        Touch();
    }

    /// <summary>
    /// Pose un reglement. Le ticket bascule seul en <c>Settled</c> quand le solde tombe a zero ;
    /// l'appelant lit <see cref="Status"/> pour savoir si c'est ce reglement qui a solde le
    /// ticket, et donc si c'est lui qui doit declencher la sortie de stock.
    /// </summary>
    public PosPayment RegisterPayment(
        PosPaymentKind kind,
        decimal amount,
        Guid? sessionId,
        DateTimeOffset now,
        string actor)
    {
        if (Status != PosOrderStatus.Served)
        {
            throw new InvalidOperationException(Status switch
            {
                PosOrderStatus.Open => "Terminez le service avant d'encaisser : l'addition n'est pas arretee.",
                PosOrderStatus.Settled => "Ce ticket est deja integralement regle.",
                _ => "Ce ticket est annule : il ne peut plus etre regle."
            });
        }

        PosPayment.RequireKind(kind);

        if (kind is PosPaymentKind.Cash or PosPaymentKind.Card && sessionId is null)
        {
            throw new InvalidOperationException(
                "Aucune session de caisse ouverte : ouvrez la caisse avant d'encaisser des especes ou une carte.");
        }

        if (kind == PosPaymentKind.RoomTransfer && sessionId is not null)
        {
            throw new InvalidOperationException("Un transfert chambre n'entre pas en caisse : il ne porte pas de session.");
        }

        if (amount > Balance)
        {
            throw new InvalidOperationException(
                $"Le reglement depasse le solde du ticket ({Balance:0.00}). Rendre la monnaie est un geste de caisse, pas une ecriture.");
        }

        var payment = new PosPayment(Id, kind, amount, sessionId, now, actor);
        payments.Add(payment);

        if (Balance == 0m)
        {
            Status = PosOrderStatus.Settled;
            SettledAt = now;
        }

        Touch();

        return payment;
    }

    public void Cancel(string reason, DateTimeOffset now)
    {
        if (Status is PosOrderStatus.Settled or PosOrderStatus.Cancelled)
        {
            throw new InvalidOperationException("Ce ticket est deja clos.");
        }

        if (payments.Count > 0)
        {
            throw new InvalidOperationException(
                "Ce ticket porte deja un reglement : il ne s'annule pas. Contre-passez l'encaissement en tresorerie.");
        }

        Status = PosOrderStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = PosText.Require(reason, nameof(reason), CancellationReasonMaxLength);
        Touch();
    }

    /// <summary>
    /// Renouvelle le jeton de concurrence. Appele par CHAQUE mutation, sans exception : un geste
    /// qui oublierait de le faire laisserait passer une ecriture concurrente perdue.
    /// </summary>
    private void Touch()
    {
        Version = Guid.NewGuid();
    }

    private void RequireOpen(string message)
    {
        if (Status != PosOrderStatus.Open)
        {
            throw new InvalidOperationException(message);
        }
    }

    internal static int RequireTableNumber(int tableNumber)
    {
        if (tableNumber is < 0 or > PosTable.MaxNumber)
        {
            throw new ArgumentException(
                $"Le numero de table doit etre compris entre 0 (comptoir) et {PosTable.MaxNumber}.",
                nameof(tableNumber));
        }

        return tableNumber;
    }
}
