using RaqmiSystem.Domain.Compliance;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le bareme legal algerien de la taxe de sejour (CIDTA art. 266 bis a 266 octies, issus de la loi
/// de finances pour 2022) et le calcul qui en decoule. Tests du domaine seul : un chiffre faux ici
/// se retrouverait sur chaque note de chaque client.
/// </summary>
public sealed class TouristTaxScaleTests
{
    [Theory]
    [InlineData(HotelClassification.CinqEtoiles, 600, 0)]
    [InlineData(HotelClassification.QuatreEtoiles, 500, 0)]
    [InlineData(HotelClassification.TroisEtoiles, 300, 10)]
    [InlineData(HotelClassification.DeuxEtoiles, 200, 10)]
    [InlineData(HotelClassification.UneEtoile, 100, 10)]
    public void Le_bareme_legal_suit_le_classement(HotelClassification classification, int amount, int childReduction)
    {
        Assert.Equal(amount, AlgerianTouristTaxScale.AmountFor(classification));
        Assert.Equal(childReduction, AlgerianTouristTaxScale.ChildReductionPercentFor(classification));

        var tariff = TouristTaxTariff.FromLegalScale("H1", classification, AlgerianTouristTaxScale.InForceSince);

        Assert.Equal(amount, tariff.AmountPerPersonPerNight);
        Assert.True(tariff.TaxesChildren);
        Assert.Equal(childReduction, tariff.ChildReductionPercent);
        Assert.Equal(classification, tariff.Classification);
        Assert.Equal(AlgerianTouristTaxScale.LegalReference, tariff.LegalReference);
    }

    [Fact]
    public void Un_etablissement_non_classe_n_a_pas_de_tarif_legal()
    {
        Assert.Null(AlgerianTouristTaxScale.AmountFor(HotelClassification.NonClasse));
        Assert.Throws<InvalidOperationException>(() =>
            TouristTaxTariff.FromLegalScale("H1", HotelClassification.NonClasse, AlgerianTouristTaxScale.InForceSince));
    }

    [Fact]
    public void La_reduction_familiale_se_cumule_par_enfant_et_plafonne_a_cent()
    {
        var tariff = TouristTaxTariff.FromLegalScale("H1", HotelClassification.TroisEtoiles, AlgerianTouristTaxScale.InForceSince);

        Assert.Equal(new TouristTaxComputation(4, 0, 20), tariff.Compute(adults: 2, children: 2, exemptPersons: 0));
        Assert.Equal(new TouristTaxComputation(3, 1, 20), tariff.Compute(adults: 2, children: 2, exemptPersons: 1));
        Assert.Equal(100, tariff.Compute(adults: 1, children: 12, exemptPersons: 0).ReductionPercent);

        // On n'exonere pas plus de personnes qu'il n'y en a de redevables.
        Assert.Equal(new TouristTaxComputation(0, 3, 10), tariff.Compute(adults: 2, children: 1, exemptPersons: 9));
    }

    [Fact]
    public void Un_bareme_manuel_peut_ne_pas_taxer_les_enfants()
    {
        var tariff = new TouristTaxTariff("H1", "Barème communal", 150m, false, new DateOnly(2026, 1, 1), null);

        Assert.Equal(new TouristTaxComputation(2, 0, 0), tariff.Compute(adults: 2, children: 3, exemptPersons: 0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Une_reduction_hors_bornes_est_refusee(int percent)
    {
        Assert.ThrowsAny<ArgumentException>(() => new TouristTaxTariff(
            "H1", "Barème", 100m, true, new DateOnly(2026, 1, 1), null, childReductionPercent: percent));
    }

    [Fact]
    public void La_taxe_d_un_mois_se_reverse_le_20_du_mois_suivant()
    {
        Assert.Equal(new DateOnly(2026, 12, 20), AlgerianTouristTaxScale.PaymentDueOn(2026, 11));
        Assert.Equal(new DateOnly(2027, 1, 20), AlgerianTouristTaxScale.PaymentDueOn(2026, 12));
    }
}
