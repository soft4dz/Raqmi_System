using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Tests;

/// <summary>
/// Droit de timbre de quittance sur les reglements en especes (P1-3) : le bareme du Code du timbre
/// (art. 100-I, LF 2025), son application a la facture (declaree payable en especes a l'emission ou
/// reglee en especes) et sa contre-passation par la facture d'avoir. Le droit n'est jamais de la
/// TVA : HT, TVA et TTC de la facture n'en sont pas modifies.
/// </summary>
public sealed class StampDutyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Theory]
    [InlineData("0", "0")]
    [InlineData("300", "0")]          // jusqu'a 300 DA : aucun droit
    [InlineData("301", "5")]          // 4 tranches x 1 DA = 4, porte au minimum de 5 DA
    [InlineData("1190", "12")]        // 12 tranches (fraction comptee) x 1 DA
    [InlineData("30000", "300")]      // 300 tranches x 1 DA
    [InlineData("30000.01", "451.5")] // 301 tranches x 1,5 DA
    [InlineData("100000", "1500")]    // 1 000 tranches x 1,5 DA
    [InlineData("100000.01", "2002")] // 1 001 tranches x 2 DA
    [InlineData("1000000", "20000")]  // plus de plafond depuis la LF 2025
    public void Le_bareme_par_defaut_est_celui_de_l_article_100_I(string amount, string expected)
    {
        var schedule = StampDutySchedule.CreateDefault();

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            schedule.ComputeForCashPayment(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Le_bareme_est_parametrable_taux_minimum_et_plafond()
    {
        var schedule = StampDutySchedule.CreateDefault();

        schedule.Update(true, 300m, 100m, 30_000m, 1m, 100_000m, 1.5m, 2m, 5m, 10_000m, null);

        Assert.Equal(10_000m, schedule.ComputeForCashPayment(1_000_000m));
        Assert.Equal(StampDutySchedule.DefaultLegalReference, schedule.LegalReference);

        schedule.Update(true, 0m, 100m, 30_000m, 2m, 100_000m, 3m, 4m, 50m, null, "Bareme de test");

        Assert.Equal(50m, schedule.ComputeForCashPayment(100m));
        Assert.Equal(1_800m, schedule.ComputeForCashPayment(60_000m)); // 600 tranches x 3 DA
        Assert.Equal("Bareme de test", schedule.LegalReference);

        schedule.Update(false, 300m, 100m, 30_000m, 1m, 100_000m, 1.5m, 2m, 5m, null, null);

        Assert.Equal(0m, schedule.ComputeForCashPayment(50_000m));
        Assert.Equal(750m, schedule.ComputeDuty(50_000m));
    }

    [Fact]
    public void Un_bareme_incoherent_est_refuse()
    {
        var schedule = StampDutySchedule.CreateDefault();

        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Update(true, 300m, 0m, 30_000m, 1m, 100_000m, 1.5m, 2m, 5m, null, null));
        Assert.Throws<ArgumentException>(() => schedule.Update(true, 300m, 100m, 30_000m, 1m, 20_000m, 1.5m, 2m, 5m, null, null));
        Assert.Throws<ArgumentException>(() => schedule.Update(true, 300m, 100m, 30_000m, -1m, 100_000m, 1.5m, 2m, 5m, null, null));
        Assert.Throws<ArgumentException>(() => schedule.Update(true, 300m, 100m, 30_000m, 1m, 100_000m, 1.5m, 2m, 5m, 4m, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Update(true, 300m, 100m, 30_000m, 1m, 100_000m, 1.5m, 2m, -5m, null, null));
    }

    [Fact]
    public void Une_facture_declaree_payable_en_especes_porte_son_droit_hors_TVA()
    {
        var invoice = IssuedInvoice(PaymentMethod.Cash);

        // 2 x 20 000 HT a 9 % = 43 600 TTC : 436 tranches x 1,5 DA = 654 DA.
        Assert.Equal(40_000m, invoice.TotalExclVat);
        Assert.Equal(3_600m, invoice.TotalVat);
        Assert.Equal(43_600m, invoice.TotalInclVat);
        Assert.Equal(PaymentMethod.Cash, invoice.SettlementMethod);
        Assert.Equal(43_600m, invoice.StampDutyBase);
        Assert.Equal(654m, invoice.StampDutyAmount);
        Assert.Equal(44_254m, invoice.TotalToPay);
        Assert.Equal(44_254m, invoice.AmountDueWithStampDuty);
        Assert.False(invoice.StampDutyAppliedAtPayment);
    }

    [Fact]
    public void Un_autre_mode_de_reglement_ne_porte_aucun_droit()
    {
        var invoice = IssuedInvoice(PaymentMethod.Card);

        Assert.Equal(0m, invoice.StampDutyAmount);
        Assert.Equal(invoice.TotalInclVat, invoice.TotalToPay);

        invoice.RecordSettlement(PaymentMethod.Card, StampDutySchedule.CreateDefault());

        Assert.Equal(0m, invoice.StampDutyAmount);
        Assert.Equal(PaymentMethod.Card, invoice.SettlementMethod);
    }

    [Fact]
    public void Une_facture_emise_payable_en_especes_ne_se_regle_pas_par_carte()
    {
        var invoice = IssuedInvoice(PaymentMethod.Cash);

        Assert.Throws<InvalidOperationException>(() =>
            invoice.RecordSettlement(PaymentMethod.Card, StampDutySchedule.CreateDefault()));

        // Le reglement en especes garde le droit fige a l'emission.
        invoice.RecordSettlement(PaymentMethod.Cash, StampDutySchedule.CreateDefault());
        Assert.Equal(654m, invoice.StampDutyAmount);
        Assert.False(invoice.StampDutyAppliedAtPayment);
    }

    [Fact]
    public void Un_reglement_en_especes_determine_le_droit_et_l_annulation_de_l_encaissement_le_fait_tomber()
    {
        var invoice = IssuedInvoice(null);
        Assert.Equal(0m, invoice.StampDutyAmount);

        invoice.RecordSettlement(PaymentMethod.Cash, StampDutySchedule.CreateDefault());

        Assert.Equal(654m, invoice.StampDutyAmount);
        Assert.Equal(43_600m, invoice.StampDutyBase);
        Assert.True(invoice.StampDutyAppliedAtPayment);

        var receiptId = Guid.NewGuid();
        invoice.MarkPaid("caissier", Now);
        invoice.AttachCashReceipt(receiptId);
        invoice.ReopenAfterReceiptCancelled(receiptId);

        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.Equal(0m, invoice.StampDutyAmount);
        Assert.Null(invoice.SettlementMethod);

        // Reglee ensuite par carte : aucun droit.
        invoice.RecordSettlement(PaymentMethod.Card, StampDutySchedule.CreateDefault());
        Assert.Equal(0m, invoice.StampDutyAmount);
    }

    [Fact]
    public void Le_droit_d_une_facture_partiellement_avoiree_avant_reglement_porte_sur_le_reste_du()
    {
        var invoice = IssuedInvoice(null);

        CreditNote.IssueAgainst(invoice, [], [new CreditedQuantity(1, 1m)], "Une nuit annulee", Today, 2026, 1, "comptable", Now);
        Assert.Equal(21_800m, invoice.AmountDue);

        invoice.RecordSettlement(PaymentMethod.Cash, StampDutySchedule.CreateDefault());

        // 21 800 DA : 218 tranches x 1 DA.
        Assert.Equal(21_800m, invoice.StampDutyBase);
        Assert.Equal(218m, invoice.StampDutyAmount);
        Assert.Equal(22_018m, invoice.AmountDueWithStampDuty);
    }

    [Fact]
    public void L_avoir_contre_passe_le_droit_selon_la_somme_nette_et_le_solde_en_totalite()
    {
        var invoice = IssuedInvoice(PaymentMethod.Cash);
        var schedule = StampDutySchedule.CreateDefault();

        var first = CreditNote.IssueAgainst(
            invoice, [], [new CreditedQuantity(1, 1m)], "Une nuit annulee", Today, 2026, 1, "comptable", Now, stampDutySchedule: schedule);

        // Reste du 21 800 DA : le droit restant est celui du bareme sur 21 800 (218 DA), l'avoir
        // contre-passe 654 - 218 = 436 DA.
        Assert.Equal(21_800m, first.TotalInclVat);
        Assert.Equal(436m, first.StampDutyAmount);
        Assert.Equal(22_236m, first.TotalToRefund);
        Assert.Equal(436m, invoice.CreditedStampDuty);
        Assert.Equal(218m, invoice.StampDutyDue);
        Assert.Equal(22_018m, invoice.AmountDueWithStampDuty);

        // La facture elle-meme ne change pas : la piece imprimee reste vraie.
        Assert.Equal(654m, invoice.StampDutyAmount);
        Assert.Equal(44_254m, invoice.TotalToPay);

        var second = CreditNote.IssueAgainst(
            invoice, first.Lines, null, "Sejour annule", Today, 2026, 2, "comptable", Now, stampDutySchedule: schedule);

        Assert.Equal(218m, second.StampDutyAmount);
        Assert.Equal(0m, invoice.StampDutyDue);
        Assert.Equal(0m, invoice.AmountDueWithStampDuty);
        Assert.Equal(first.StampDutyAmount + second.StampDutyAmount, invoice.StampDutyAmount);
        Assert.Equal(InvoiceStatus.Credited, invoice.Status);
    }

    [Fact]
    public void Un_avoir_sur_une_facture_sans_droit_ne_contre_passe_rien()
    {
        var invoice = IssuedInvoice(PaymentMethod.BankTransfer);

        var note = CreditNote.IssueAgainst(invoice, [], null, "Annulation", Today, 2026, 1, "comptable", Now);

        Assert.Equal(0m, note.StampDutyAmount);
        Assert.Equal(note.TotalInclVat, note.TotalToRefund);
        Assert.Equal(0m, invoice.CreditedStampDuty);
    }

    [Fact]
    public void Modifier_les_lignes_d_un_brouillon_efface_le_droit_declare()
    {
        var invoice = DraftInvoice();
        invoice.DeclareSettlementMethod(PaymentMethod.Cash, StampDutySchedule.CreateDefault());
        Assert.Equal(654m, invoice.StampDutyAmount);

        invoice.ReplaceLines([new InvoiceLine("Petit dejeuner", 1m, 500m, 9m)]);

        Assert.Equal(0m, invoice.StampDutyAmount);
        Assert.Null(invoice.SettlementMethod);
    }

    [Fact]
    public void Le_mode_de_reglement_ne_se_declare_plus_apres_l_emission()
    {
        var invoice = IssuedInvoice(null);

        Assert.Throws<InvalidOperationException>(() =>
            invoice.DeclareSettlementMethod(PaymentMethod.Cash, StampDutySchedule.CreateDefault()));
    }

    private static Invoice DraftInvoice()
    {
        var invoice = new Invoice("CLIENT-TIMBRE", "EL-MANAR", new DateOnly(2026, 12, 8));

        invoice.ReplaceLines([new InvoiceLine("Hebergement chambre double", 2m, 20_000m, 9m)]);
        invoice.CaptureCustomerSnapshot("Client timbre", null, null, null, null, "Alger");
        invoice.CaptureIssuerSnapshot(
            "Hotel El Manar Spa",
            "098765432112345",
            "16/00-1234567B99",
            "16012345678",
            "543211234509876",
            "Boulevard des Martyrs");

        return invoice;
    }

    private static Invoice IssuedInvoice(PaymentMethod? settlementMethod)
    {
        var invoice = DraftInvoice();
        invoice.DeclareSettlementMethod(settlementMethod, StampDutySchedule.CreateDefault());
        invoice.Issue(2026, 7, "emetteur", Now);
        return invoice;
    }
}
