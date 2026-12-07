using RaqmiSystem.Domain.Billing;

namespace RaqmiSystem.Tests;

/// <summary>
/// Regles de domaine de la FACTURE D'AVOIR (P1-1) : une facture emise ne s'annule pas, elle se
/// corrige par un avoir numerote dans sa propre sequence, total ou partiel, jamais au-dela de ce
/// qui reste a crediter, et dont le cumul retombe au centime sur la facture.
/// </summary>
public sealed class CreditNoteTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Fact]
    public void A_total_credit_note_reverses_the_whole_invoice_and_makes_it_no_longer_due()
    {
        var invoice = IssuedInvoice();

        var note = CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), null, "Sejour annule par le client", Today, 2026, 1, "comptable", Now);

        Assert.Equal("AV-2026-000001", note.Number);
        Assert.Equal(invoice.Id, note.OriginalInvoiceId);
        Assert.Equal("FAC-2026-000007", note.OriginalInvoiceNumber);
        Assert.Equal(invoice.InvoiceDate, note.OriginalInvoiceDate);
        Assert.Equal("Sejour annule par le client", note.Reason);
        Assert.True(note.FullyCreditsInvoice);

        Assert.Equal(invoice.TotalExclVat, note.TotalExclVat);
        Assert.Equal(invoice.TotalVat, note.TotalVat);
        Assert.Equal(invoice.TotalInclVat, note.TotalInclVat);
        Assert.Equal(2, note.Lines.Count);
        Assert.All(note.Lines, line => Assert.True(line.LineTotalExclVat > 0m));

        Assert.Equal(InvoiceStatus.Credited, invoice.Status);
        Assert.Equal(invoice.TotalInclVat, invoice.CreditedTotalInclVat);
        Assert.Equal(0m, invoice.AmountDue);

        // L'avoir nomme les memes parties que la facture corrigee.
        Assert.Equal("Sonatrach Spa", note.CustomerNameSnapshot);
        Assert.Equal("098765432112345", note.CustomerNifSnapshot);
        Assert.Equal("Hotel El Manar Spa", note.IssuerNameSnapshot);
    }

    [Fact]
    public void A_partial_credit_note_credits_the_requested_quantity_and_leaves_the_rest_due()
    {
        var invoice = IssuedInvoice();

        // Une nuit sur deux de la ligne 1 (12 500 HT a 9 %).
        var note = CreditNote.IssueAgainst(
            invoice,
            Array.Empty<CreditNoteLine>(),
            new[] { new CreditedQuantity(1, 1m) },
            "Une nuit non consommee",
            Today, 2026, 1, "comptable", Now);

        var line = Assert.Single(note.Lines);
        Assert.Equal(1, line.OriginalLineNumber);
        Assert.Equal(1m, line.Quantity);
        Assert.Equal(12_500.00m, line.UnitPrice);
        Assert.Equal(9m, line.VatRate);
        Assert.Equal(12_500.00m, line.LineTotalExclVat);
        Assert.Equal(1_125.00m, line.VatAmount);

        Assert.False(note.FullyCreditsInvoice);
        Assert.Equal(13_625.00m, note.TotalInclVat);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.Equal(13_625.00m, invoice.CreditedTotalInclVat);
        Assert.Equal(invoice.TotalInclVat - 13_625.00m, invoice.AmountDue);
    }

    [Fact]
    public void Successive_partial_credit_notes_close_the_invoice_to_the_cent()
    {
        // 3 x 1 850,50 a 19 % : HT 5 551,50, TVA 1 054,785 arrondie a 1 054,79. Chaque tiers
        // vaut 351,595 -> 351,60 de TVA ; la derniere part prend exactement le reste (351,59).
        var invoice = IssuedInvoice(new InvoiceLine("Restauration", 3m, 1_850.50m, 19m));
        var credited = new List<CreditNoteLine>();

        for (var sequence = 1; sequence <= 3; sequence++)
        {
            var note = CreditNote.IssueAgainst(
                invoice, credited, new[] { new CreditedQuantity(1, 1m) }, "Repas non servi",
                Today, 2026, sequence, "comptable", Now);

            credited.AddRange(note.Lines);
            Assert.Equal(sequence == 3, note.FullyCreditsInvoice);
        }

        Assert.Equal(new[] { 351.60m, 351.60m, 351.59m }, credited.Select(line => line.VatAmount));
        Assert.Equal(invoice.TotalExclVat, credited.Sum(line => line.LineTotalExclVat));
        Assert.Equal(invoice.TotalVat, credited.Sum(line => line.VatAmount));
        Assert.Equal(InvoiceStatus.Credited, invoice.Status);
        Assert.Equal(0m, invoice.AmountDue);
    }

    [Fact]
    public void Crediting_more_than_what_remains_is_refused_and_changes_nothing()
    {
        var invoice = IssuedInvoice();

        Assert.Throws<InvalidOperationException>(() => CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), new[] { new CreditedQuantity(1, 3m) }, "Trop",
            Today, 2026, 1, "comptable", Now));

        var first = CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), new[] { new CreditedQuantity(1, 2m) }, "Hebergement",
            Today, 2026, 1, "comptable", Now);

        // La ligne 1 est soldee : un nouvel avoir sur elle est refuse.
        Assert.Throws<InvalidOperationException>(() => CreditNote.IssueAgainst(
            invoice, first.Lines, new[] { new CreditedQuantity(1, 0.5m) }, "Encore",
            Today, 2026, 2, "comptable", Now));

        Assert.Equal(first.TotalInclVat, invoice.CreditedTotalInclVat);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public void A_fully_credited_invoice_refuses_another_total_credit_note()
    {
        var invoice = IssuedInvoice();
        var first = CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), null, "Total", Today, 2026, 1, "comptable", Now);

        Assert.Throws<InvalidOperationException>(() => CreditNote.IssueAgainst(
            invoice, first.Lines, null, "Encore", Today, 2026, 2, "comptable", Now));
    }

    [Fact]
    public void Invalid_requests_are_refused()
    {
        var invoice = IssuedInvoice();
        var none = Array.Empty<CreditNoteLine>();

        // Motif obligatoire.
        Assert.Throws<ArgumentException>(() => CreditNote.IssueAgainst(
            invoice, none, null, "   ", Today, 2026, 1, "comptable", Now));

        // Ligne inconnue, ligne en double, quantite nulle ou trop precise.
        Assert.Throws<ArgumentException>(() => CreditNote.IssueAgainst(
            invoice, none, new[] { new CreditedQuantity(9, 1m) }, "Motif", Today, 2026, 1, "comptable", Now));
        Assert.Throws<ArgumentException>(() => CreditNote.IssueAgainst(
            invoice, none, new[] { new CreditedQuantity(1, 1m), new CreditedQuantity(1, 1m) }, "Motif", Today, 2026, 1, "comptable", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreditNote.IssueAgainst(
            invoice, none, new[] { new CreditedQuantity(1, 0m) }, "Motif", Today, 2026, 1, "comptable", Now));
        Assert.Throws<ArgumentException>(() => CreditNote.IssueAgainst(
            invoice, none, new[] { new CreditedQuantity(1, 0.0001m) }, "Motif", Today, 2026, 1, "comptable", Now));

        Assert.Equal(0m, invoice.CreditedTotalInclVat);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public void A_draft_cannot_receive_a_credit_note()
    {
        var draft = DraftInvoice();

        Assert.Throws<InvalidOperationException>(() => CreditNote.IssueAgainst(
            draft, Array.Empty<CreditNoteLine>(), null, "Motif", Today, 2026, 1, "comptable", Now));
    }

    [Fact]
    public void A_paid_invoice_can_be_credited_and_stays_paid()
    {
        var invoice = IssuedInvoice();
        invoice.MarkPaid("caisse", Now);

        var note = CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), null, "Geste commercial apres reglement",
            Today, 2026, 1, "comptable", Now);

        Assert.True(note.FullyCreditsInvoice);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(invoice.TotalInclVat, invoice.CreditedTotalInclVat);
    }

    [Fact]
    public void A_paid_and_fully_credited_invoice_is_not_due_again_when_its_receipt_is_cancelled()
    {
        var invoice = IssuedInvoice();
        var receiptId = Guid.NewGuid();
        invoice.MarkPaid("caisse", Now);
        invoice.AttachCashReceipt(receiptId);

        CreditNote.IssueAgainst(
            invoice, Array.Empty<CreditNoteLine>(), null, "Avoir total", Today, 2026, 1, "comptable", Now);

        invoice.ReopenAfterReceiptCancelled(receiptId);

        Assert.Equal(InvoiceStatus.Credited, invoice.Status);
        Assert.Equal(0m, invoice.AmountDue);
    }

    [Fact]
    public void Credit_note_numbers_have_their_own_format()
    {
        Assert.Equal("AV-2026-000042", CreditNote.FormatNumber(2026, 42));
        Assert.Equal("FAC-2026-000042", Invoice.FormatNumber(2026, 42));
    }

    private static Invoice DraftInvoice(params InvoiceLine[] lines)
    {
        var invoice = new Invoice("SONATRACH-DZ", "EL-MANAR", new DateOnly(2026, 11, 20));

        invoice.ReplaceLines(lines.Length > 0
            ? lines
            : new[]
            {
                new InvoiceLine("Hebergement chambre double", 2m, 12_500.00m, 9m),
                new InvoiceLine("Restauration", 3m, 1_850.50m, 19m)
            });

        invoice.CaptureCustomerSnapshot("Sonatrach Spa", "098765432112345", null, null, null, "Hydra");
        invoice.CaptureIssuerSnapshot(
            "Hotel El Manar Spa",
            "098765432112345",
            "16/00-1234567B99",
            "16012345678",
            "543211234509876",
            "Boulevard des Martyrs");

        return invoice;
    }

    private static Invoice IssuedInvoice(params InvoiceLine[] lines)
    {
        var invoice = DraftInvoice(lines);
        invoice.Issue(2026, 7, "emetteur", Now);
        return invoice;
    }
}
