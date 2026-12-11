using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les regles de la session de caisse (P1-13), tenues par le domaine : fond declare, comptage
/// par mode a la cloture, ecart calcule, justification au-dela du seuil, session close figee,
/// validation par un autre que le caissier.
/// </summary>
public sealed class CashSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

    private static CashSession NewSession(decimal openingFloat = 200m) =>
        new(Guid.NewGuid(), "hotel1", "caissier.un", new DateOnly(2026, 12, 8), openingFloat, Now.AddHours(-8));

    private static Dictionary<PaymentMethod, decimal> Amounts(params (PaymentMethod Method, decimal Amount)[] values) =>
        values.ToDictionary(value => value.Method, value => value.Amount);

    [Fact]
    public void Une_session_s_ouvre_avec_son_fond_et_un_code_d_unite_normalise()
    {
        var session = NewSession(150m);

        Assert.True(session.IsOpen);
        Assert.Equal("HOTEL1", session.HotelUnitCode);
        Assert.Equal(150m, session.OpeningFloat);
        Assert.Equal(0, session.Version);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0.001)]
    public void Un_fond_negatif_ou_a_plus_de_deux_decimales_est_refuse(double openingFloat)
    {
        Assert.Throws<ArgumentException>(() => NewSession((decimal)openingFloat));
    }

    [Fact]
    public void La_cloture_ajoute_le_fond_aux_especes_attendues_et_calcule_les_ecarts()
    {
        var session = NewSession(200m);

        var lines = session.Close(
            Amounts((PaymentMethod.Cash, 500m), (PaymentMethod.Card, 300m)),
            Amounts((PaymentMethod.Cash, 698m), (PaymentMethod.Card, 300m)),
            varianceThreshold: 5m,
            justification: null,
            closedBy: "caissier.un",
            now: Now);

        var cash = Assert.Single(lines, line => line.Method == PaymentMethod.Cash);
        Assert.Equal(500m, cash.Collected);
        Assert.Equal(700m, cash.Expected);
        Assert.Equal(-2m, cash.Variance);

        var card = Assert.Single(lines, line => line.Method == PaymentMethod.Card);
        Assert.Equal(0m, card.Variance);

        Assert.Equal(CashSessionStatus.Closed, session.Status);
        Assert.Equal(-2m, session.TotalVariance);
        Assert.Equal(5m, session.VarianceThreshold);
        Assert.Null(session.Justification);
    }

    [Fact]
    public void Les_especes_se_comptent_toujours_meme_sans_encaissement()
    {
        var session = NewSession(100m);

        var exception = Assert.Throws<ArgumentException>(() => session.Close(
            Amounts(),
            Amounts(),
            5m,
            null,
            "caissier.un",
            Now));

        Assert.Contains("espèces", exception.Message);
        Assert.True(session.IsOpen);
    }

    [Fact]
    public void Un_mode_qui_a_encaisse_doit_etre_compte()
    {
        var session = NewSession();

        Assert.Throws<ArgumentException>(() => session.Close(
            Amounts((PaymentMethod.Cash, 10m), (PaymentMethod.Cheque, 80m)),
            Amounts((PaymentMethod.Cash, 210m)),
            5m,
            null,
            "caissier.un",
            Now));

        Assert.True(session.IsOpen);
    }

    [Fact]
    public void Un_ecart_au_dela_du_seuil_exige_une_justification()
    {
        var session = NewSession(0m);

        Assert.Throws<ArgumentException>(() => session.Close(
            Amounts((PaymentMethod.Cash, 100m)),
            Amounts((PaymentMethod.Cash, 90m)),
            5m,
            "   ",
            "caissier.un",
            Now));

        Assert.True(session.IsOpen);

        session.Close(
            Amounts((PaymentMethod.Cash, 100m)),
            Amounts((PaymentMethod.Cash, 90m)),
            5m,
            "Rendu de monnaie erroné sur la chambre 12.",
            "caissier.un",
            Now);

        Assert.Equal(-10m, session.TotalVariance);
        Assert.Equal("Rendu de monnaie erroné sur la chambre 12.", session.Justification);
    }

    [Fact]
    public void Un_ecart_egal_au_seuil_ne_demande_pas_de_justification()
    {
        var session = NewSession(0m);

        session.Close(Amounts((PaymentMethod.Cash, 100m)), Amounts((PaymentMethod.Cash, 105m)), 5m, null, "caissier.un", Now);

        Assert.Equal(5m, session.TotalVariance);
    }

    [Fact]
    public void Une_session_close_est_figee()
    {
        var session = NewSession();
        session.Touch();
        Assert.Equal(1, session.Version);

        session.Close(Amounts(), Amounts((PaymentMethod.Cash, 200m)), 5m, null, "caissier.un", Now);

        Assert.Throws<InvalidOperationException>(session.Touch);
        Assert.Throws<InvalidOperationException>(() =>
            session.Close(Amounts(), Amounts((PaymentMethod.Cash, 200m)), 5m, null, "caissier.un", Now));
    }

    [Fact]
    public void Le_caissier_ne_valide_pas_sa_propre_session()
    {
        var session = NewSession();

        Assert.Throws<InvalidOperationException>(() => session.Validate("responsable", null, Now));

        session.Close(Amounts(), Amounts((PaymentMethod.Cash, 200m)), 5m, null, "caissier.un", Now);

        Assert.Throws<InvalidOperationException>(() => session.Validate("CAISSIER.UN", null, Now));

        session.Validate("responsable", "Comptage vérifié.", Now.AddMinutes(5));

        Assert.Equal(CashSessionStatus.Validated, session.Status);
        Assert.Equal("responsable", session.ValidatedBy);
        Assert.Throws<InvalidOperationException>(() => session.Validate("autre.responsable", null, Now));
    }

    [Fact]
    public void Un_encaissement_ne_change_pas_de_session()
    {
        var receipt = new CashReceipt(new DateOnly(2026, 12, 8), "HOTEL1", PaymentMethod.Cash, 50m);
        var first = Guid.NewGuid();

        receipt.AttachToCashSession(first);
        receipt.AttachToCashSession(first);

        Assert.Equal(first, receipt.CashSessionId);
        Assert.Throws<InvalidOperationException>(() => receipt.AttachToCashSession(Guid.NewGuid()));
    }

    [Fact]
    public void Une_caisse_normalise_son_code_et_refuse_un_seuil_negatif()
    {
        var register = new CashRegister("hotel1", " reception-1 ", "Caisse réception", 10m);

        Assert.Equal("RECEPTION-1", register.Code);
        Assert.Equal("HOTEL1", register.HotelUnitCode);
        Assert.True(register.IsActive);

        Assert.Throws<ArgumentException>(() => register.Update("Caisse", -1m, true));
    }
}
