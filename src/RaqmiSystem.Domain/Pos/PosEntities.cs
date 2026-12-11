namespace RaqmiSystem.Domain.Pos;

/// <summary>Destination de preparation d'une ligne : elle dit a quel poste le bon s'imprime.</summary>
public enum PosStation
{
    Kitchen = 1,
    Bar = 2
}

/// <summary>
/// Avancement d'une ligne dans la preparation. L'ordre des valeurs EST le sens de marche :
/// une ligne ne recule jamais, elle est annulee avec le ticket ou elle avance.
/// </summary>
public enum PosLineStatus
{
    Draft = 1,
    Sent = 2,
    InPreparation = 3,
    Ready = 4
}

/// <summary>
/// Cycle de vie d'un ticket.
///
/// <c>Open</c> : la table consomme, les lignes s'ajoutent et se preparent.
/// <c>Served</c> : tout est servi, plus une ligne ne s'ajoute, le ticket attend son reglement.
/// <c>Settled</c> : le ticket est integralement paye ; c'est le seul etat qui sort le stock.
/// <c>Cancelled</c> : le ticket est abandonne avant tout reglement, avec un motif.
/// </summary>
public enum PosOrderStatus
{
    Open = 1,
    Served = 2,
    Settled = 3,
    Cancelled = 4
}

/// <summary>
/// Un point de vente : un restaurant, un bar, une piscine. Il porte le plan de salle
/// (<see cref="PosTable"/>), la carte (<see cref="PosProduct"/>) et les tickets.
///
/// <see cref="WarehouseCode"/> est le magasin d'ou sortent les articles suivis en stock quand un
/// ticket est regle. Il est facultatif tant que la carte ne contient aucun article suivi ; des
/// qu'un produit est rattache a un article de stock, le reglement le reclame - sans quoi le bar
/// vendrait des bouteilles que l'inventaire continuerait de compter.
/// </summary>
public sealed class PosOutlet
{
    public const int NameMaxLength = 100;

    private PosOutlet()
    {
    }

    public PosOutlet(string hotelUnitCode, string name, string? warehouseCode)
    {
        HotelUnitCode = PosText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Name = PosText.Require(name, nameof(name), NameMaxLength);
        WarehouseCode = PosText.OptionalCode(warehouseCode, nameof(warehouseCode));
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? WarehouseCode { get; private set; }

    public void Rename(string name)
    {
        Name = PosText.Require(name, nameof(name), NameMaxLength);
    }

    public void SetWarehouse(string? warehouseCode)
    {
        WarehouseCode = PosText.OptionalCode(warehouseCode, nameof(warehouseCode));
    }
}

/// <summary>
/// Une ligne de carte.
///
/// <see cref="ArticleCode"/> RATTACHE LE PRODUIT AU REFERENTIEL ARTICLES du module Catalogue,
/// exactement comme une ligne de facture. C'est ce rattachement - et lui seul - qui permet a un
/// ticket regle de sortir la marchandise du stock. Un produit sans article reste vendable : une
/// prestation de service (couvert, droit de bouchon) n'a rien a sortir d'un magasin.
///
/// Le prix et le taux de TVA sont portes par le produit et NON relus a chaque vente : c'est ce
/// qui permet de changer la carte demain sans reecrire les tickets d'hier. La ligne de ticket
/// les fige une seconde fois, pour la meme raison.
/// </summary>
public sealed class PosProduct
{
    public const int NameMaxLength = 100;

    private PosProduct()
    {
    }

    public PosProduct(Guid outletId, string name, decimal price, PosStation station, decimal vatRate, string? articleCode)
    {
        OutletId = outletId;
        Name = PosText.Require(name, nameof(name), NameMaxLength);
        Price = RequirePrice(price);
        Station = RequireStation(station);
        VatRate = RequireVatRate(vatRate);
        ArticleCode = PosText.OptionalCode(articleCode, nameof(articleCode));
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OutletId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public decimal Price { get; private set; }

    public PosStation Station { get; private set; }

    /// <summary>Taux de TVA du produit : 0, 9 ou 19, les seuls taux admis par le produit.</summary>
    public decimal VatRate { get; private set; }

    /// <summary>Code article du referentiel Catalogue, quand la vente doit sortir du stock.</summary>
    public string? ArticleCode { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Retire le produit de la carte sans le supprimer : les tickets passes le citent encore, et
    /// une suppression ferait mentir leur historique.
    /// </summary>
    public void Deactivate()
    {
        IsActive = false;
    }

    public void Reactivate()
    {
        IsActive = true;
    }

    internal static decimal RequirePrice(decimal price)
    {
        if (price is < 0m or > 1_000_000m)
        {
            throw new ArgumentException("Le prix doit etre compris entre 0 et 1 000 000.", nameof(price));
        }

        if (decimal.Round(price, 2) != price)
        {
            throw new ArgumentException("Le prix ne peut pas porter plus de deux decimales.", nameof(price));
        }

        return price;
    }

    internal static PosStation RequireStation(PosStation station)
    {
        if (!Enum.IsDefined(station))
        {
            throw new ArgumentException("Destination de preparation inconnue.", nameof(station));
        }

        return station;
    }

    /// <summary>
    /// Les trois taux admis, ceux-la et pas d'autres - la meme regle que
    /// <c>InvoiceLine.RequireAllowedVatRate</c>. Un ticket transfere sur une note d'hotel finit
    /// dans une facture : un quatrieme taux la rendrait irrecevable.
    /// </summary>
    internal static decimal RequireVatRate(decimal vatRate)
    {
        if (vatRate is not (0m or 9m or 19m))
        {
            throw new ArgumentException("Le taux de TVA doit valoir 0, 9 ou 19.", nameof(vatRate));
        }

        return vatRate;
    }
}

/// <summary>
/// Une ligne de ticket. Elle FIGE le libelle, le prix, la TVA, la destination et le code article
/// du produit au moment ou elle est saisie : la carte peut changer ensuite, le ticket ne bouge
/// plus. C'est le meme principe que la ligne de facture, et pour la meme raison.
/// </summary>
public sealed class PosOrderLine
{
    public const int NotesMaxLength = 300;

    private PosOrderLine()
    {
    }

    internal PosOrderLine(Guid orderId, PosProduct product, int quantity, string? notes)
    {
        OrderId = orderId;
        ProductId = product.Id;
        Name = product.Name;
        Station = product.Station;
        UnitPrice = product.Price;
        VatRate = product.VatRate;
        ArticleCode = product.ArticleCode;
        Quantity = RequireQuantity(quantity);
        Notes = PosText.Optional(notes, nameof(notes), NotesMaxLength);
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OrderId { get; private set; }

    public Guid ProductId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public PosStation Station { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal VatRate { get; private set; }

    public string? ArticleCode { get; private set; }

    public int Quantity { get; private set; }

    public string? Notes { get; private set; }

    public PosLineStatus Status { get; private set; } = PosLineStatus.Draft;

    /// <summary>Montant TTC de la ligne, arrondi une seule fois, a la ligne.</summary>
    public decimal LineTotal => PosText.RoundMoney(Quantity * UnitPrice);

    internal void Advance(PosLineStatus target)
    {
        var allowed = target switch
        {
            PosLineStatus.Sent => Status == PosLineStatus.Draft,
            PosLineStatus.InPreparation => Status == PosLineStatus.Sent,
            PosLineStatus.Ready => Status == PosLineStatus.InPreparation,
            _ => false
        };

        if (!allowed)
        {
            throw new InvalidOperationException(
                "Transition de preparation refusee : une ligne va de Brouillon a Envoyee, puis En preparation, puis Prete.");
        }

        Status = target;
    }

    internal static int RequireQuantity(int quantity)
    {
        if (quantity is < 1 or > 100)
        {
            throw new ArgumentException("La quantite doit etre comprise entre 1 et 100.", nameof(quantity));
        }

        return quantity;
    }
}
