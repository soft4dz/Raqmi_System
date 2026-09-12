using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture du module 12.5. Les invariants testés ici sont ceux du DOMAINE : ils tiennent quel
/// que soit l'appelant — écran, route HTTP, ou un futur import. Le secret des plis, lui, se joue
/// aussi dans la projection du service (<c>TenderService.Project</c>) ; ce que le domaine garantit,
/// c'est qu'il sait dire s'il est levé (<see cref="Tender.BidsAreReadable"/>).
/// </summary>
public sealed class TenderTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Deadline = new(2026, 9, 30);

    [Fact]
    public void A_tender_without_a_lot_cannot_be_published()
    {
        var tender = Create();

        var refusal = Assert.Throws<InvalidOperationException>(() => tender.Publish(Now, "acheteur"));

        Assert.Contains("sans lot", refusal.Message);
        Assert.Equal(TenderStatus.Brouillon, tender.Status);
    }

    [Fact]
    public void Bids_are_unreadable_until_the_opening()
    {
        var tender = Published();

        Assert.False(tender.BidsAreReadable);

        tender.Open(Now, "commission");

        Assert.True(tender.BidsAreReadable);
    }

    /// <summary>
    /// L'acte est UNIQUE. Une seconde ouverture voudrait dire que quelqu'un a pu déposer entre les
    /// deux en connaissant les offres déjà faites.
    /// </summary>
    [Fact]
    public void The_opening_happens_once_and_is_dated()
    {
        var tender = Published();

        tender.Open(Now, "commission");

        Assert.Equal(Now, tender.OpenedAt);
        Assert.Equal("commission", tender.OpenedBy);
        Assert.Throws<InvalidOperationException>(() => tender.Open(Now.AddHours(1), "quelqu'un d'autre"));
    }

    [Fact]
    public void A_bid_after_the_deadline_is_refused()
    {
        var tender = Published();

        var refusal = Assert.Throws<InvalidOperationException>(
            () => tender.SubmitBid("FRN-01", Deadline.AddDays(1), null, Now, "acheteur"));

        Assert.Contains("trop tard", refusal.Message);
        Assert.Empty(tender.Bids);
    }

    [Fact]
    public void A_bid_on_the_deadline_day_is_accepted()
    {
        var tender = Published();

        tender.SubmitBid("FRN-01", Deadline, null, Now, "acheteur");

        Assert.Single(tender.Bids);
    }

    [Fact]
    public void A_supplier_cannot_file_two_bids()
    {
        var tender = Published();
        tender.SubmitBid("FRN-01", Deadline, null, Now, "acheteur");

        Assert.Throws<InvalidOperationException>(() => tender.SubmitBid("frn-01", Deadline, null, Now, "acheteur"));
    }

    [Fact]
    public void No_bid_can_be_filed_before_publication_or_after_the_opening()
    {
        var draft = Create();
        draft.AddLot(1, "Linge de lit", 100m, "u", null);

        Assert.Throws<InvalidOperationException>(() => draft.SubmitBid("FRN-01", Deadline, null, Now, "acheteur"));

        var opened = Published();
        opened.Open(Now, "commission");

        Assert.Throws<InvalidOperationException>(() => opened.SubmitBid("FRN-01", Deadline, null, Now, "acheteur"));
    }

    [Fact]
    public void Lots_cannot_be_awarded_before_the_opening()
    {
        var tender = Published();
        var lot = tender.Lots.First();
        tender.SubmitBid("FRN-01", Deadline, null, Now, "acheteur").Quote(lot.Id, 1_000m, 10);

        var refusal = Assert.Throws<InvalidOperationException>(
            () => tender.AwardLot(lot.Id, "FRN-01", null, Now, "commission"));

        Assert.Contains("après l'ouverture", refusal.Message);
    }

    /// <summary>
    /// Attribuer à quelqu'un qui n'a rien proposé sur le lot n'est pas une attribution : c'est un
    /// gré à gré déguisé, et le domaine le refuse.
    /// </summary>
    [Fact]
    public void A_lot_cannot_be_awarded_to_a_supplier_who_did_not_quote_it()
    {
        var tender = Opened(out var lot);

        var refusal = Assert.Throws<InvalidOperationException>(
            () => tender.AwardLot(lot.Id, "FRN-ABSENT", "on les aime bien", Now, "commission"));

        Assert.Contains("n'a pas chiffré", refusal.Message);
    }

    [Fact]
    public void Awarding_the_lowest_bid_needs_no_written_reason()
    {
        var tender = Opened(out var lot);

        tender.AwardLot(lot.Id, "FRN-BAS", null, Now, "commission");

        Assert.Equal(TenderLotOutcome.Attribue, lot.Outcome);
        Assert.Equal("FRN-BAS", lot.AwardedSupplierCode);
        Assert.Equal(900m, lot.AwardedAmount);
        Assert.True(lot.AwardedToLowest);
    }

    /// <summary>
    /// Écarter le moins-disant arrive tous les jours pour de bonnes raisons — délai, qualité,
    /// capacité. Ce qui est inacceptable n'est pas de le faire, c'est de le faire sans que personne
    /// ne l'ait dit.
    /// </summary>
    [Fact]
    public void Awarding_above_the_lowest_bid_demands_a_written_reason()
    {
        var tender = Opened(out var lot);

        var refusal = Assert.Throws<InvalidOperationException>(
            () => tender.AwardLot(lot.Id, "FRN-HAUT", null, Now, "commission"));

        Assert.Contains("moins-disante", refusal.Message);

        tender.AwardLot(lot.Id, "FRN-HAUT", "Délai de 5 jours contre 30", Now, "commission");

        Assert.False(lot.AwardedToLowest);
        Assert.Equal("Délai de 5 jours contre 30", lot.Reason);
        Assert.Equal(1_200m, lot.AwardedAmount);
    }

    [Fact]
    public void A_lot_receives_its_outcome_only_once()
    {
        var tender = Opened(out var lot);
        tender.AwardLot(lot.Id, "FRN-BAS", null, Now, "commission");

        Assert.Throws<InvalidOperationException>(() => tender.AwardLot(lot.Id, "FRN-HAUT", "motif", Now, "commission"));
        Assert.Throws<InvalidOperationException>(() => tender.DeclareLotUnsuccessful(lot.Id, "motif", Now, "commission"));
    }

    /// <summary>
    /// L'état « Attribuée » est DÉRIVÉ des lots, jamais saisi : le saisir permettrait de déclarer
    /// la consultation terminée en laissant un lot en suspens.
    /// </summary>
    [Fact]
    public void A_tender_closes_itself_once_every_lot_is_settled()
    {
        // Les deux lots se composent AVANT la publication : c'est la règle du domaine, et ce test
        // la respecte plutôt que de la contourner.
        var tender = Create();
        tender.AddLot(1, "Linge de lit", 100m, "u", 1_000m);
        tender.AddLot(2, "Serviettes", 200m, "u", null);
        tender.Publish(Now, "acheteur");

        var first = tender.Lots.First(lot => lot.LotNumber == 1);
        var second = tender.Lots.First(lot => lot.LotNumber == 2);

        var bid = tender.SubmitBid("FRN-01", Deadline, null, Now, "acheteur");
        bid.Quote(first.Id, 900m, 10);
        bid.Quote(second.Id, 400m, 10);

        tender.Open(Now, "commission");

        tender.AwardLot(first.Id, "FRN-01", null, Now, "commission");
        Assert.Equal(TenderStatus.Ouvert, tender.Status);

        tender.DeclareLotUnsuccessful(second.Id, "Aucune offre conforme au cahier des charges", Now, "commission");

        Assert.Equal(TenderStatus.Attribue, tender.Status);
        Assert.NotNull(tender.ClosedAt);
    }

    [Fact]
    public void An_unsuccessful_lot_always_carries_its_reason()
    {
        var tender = Opened(out var lot);

        Assert.Throws<ArgumentException>(() => tender.DeclareLotUnsuccessful(lot.Id, "   ", Now, "commission"));

        tender.DeclareLotUnsuccessful(lot.Id, "Aucune offre conforme", Now, "commission");

        Assert.Equal(TenderLotOutcome.Infructueux, lot.Outcome);
        Assert.Equal("Aucune offre conforme", lot.Reason);
    }

    [Fact]
    public void A_published_tender_can_no_longer_be_amended_nor_re_lotted()
    {
        var tender = Published();

        Assert.Throws<InvalidOperationException>(() => tender.Amend("Autre", null, Deadline, Now, "acheteur"));
        Assert.Throws<InvalidOperationException>(() => tender.AddLot(9, "Tardif", 1m, "u", null));
    }

    // ============================== Outils ==============================

    private static Tender Create() =>
        new("AO-2026-014", "Linge hôtelier", "Consultation annuelle", "HTL-01", Deadline, Now, "acheteur");

    private static Tender Published()
    {
        var tender = Create();
        tender.AddLot(1, "Linge de lit", 100m, "u", 1_000m);
        tender.Publish(Now, "acheteur");

        return tender;
    }

    /// <summary>Une consultation ouverte, deux offres sur le lot 1 : 900 et 1 200.</summary>
    private static Tender Opened(out TenderLot lot)
    {
        var tender = Published();
        var only = tender.Lots.First();

        tender.SubmitBid("FRN-BAS", Deadline, null, Now, "acheteur").Quote(only.Id, 900m, 30);
        tender.SubmitBid("FRN-HAUT", Deadline, null, Now, "acheteur").Quote(only.Id, 1_200m, 5);

        tender.Open(Now, "commission");
        lot = only;

        return tender;
    }
}
