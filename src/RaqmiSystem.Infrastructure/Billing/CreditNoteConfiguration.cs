using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Infrastructure.Billing;

/// <summary>
/// Table finance.credit_notes : les factures d'avoir. Numerotation propre (AV-AAAA-NNNNNN),
/// protegee comme celle des factures par deux index uniques ; l'avoir est toujours emis, son
/// numero n'est donc jamais nul. Lien obligatoire vers la facture corrigee, sans cascade : une
/// piece legale ne disparait pas avec une autre.
/// </summary>
public sealed class CreditNoteConfiguration : IEntityTypeConfiguration<CreditNote>
{
    public void Configure(EntityTypeBuilder<CreditNote> builder)
    {
        builder.ToTable("credit_notes", "finance", table =>
        {
            table.HasCheckConstraint(
                "ck_credit_notes_amounts",
                "CAST(total_excl_vat AS numeric) >= 0 AND CAST(total_vat AS numeric) >= 0 AND CAST(total_incl_vat AS numeric) > 0");
        });

        builder.HasKey(note => note.Id);

        builder.Property(note => note.Id).HasColumnName("id");
        builder.Property(note => note.CreatedAt).HasColumnName("created_at");
        builder.Property(note => note.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(note => note.UpdatedAt).HasColumnName("updated_at");
        builder.Property(note => note.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(note => note.Number).HasColumnName("number").HasMaxLength(30).IsRequired();
        builder.Property(note => note.NumberPrefix).HasColumnName("number_prefix").HasMaxLength(HotelUnit.DocumentPrefixMaxLength);
        builder.Property(note => note.IssuedYear).HasColumnName("issued_year");
        builder.Property(note => note.IssuedSequence).HasColumnName("issued_sequence");

        builder.Property(note => note.OriginalInvoiceId).HasColumnName("original_invoice_id").IsRequired();
        builder.Property(note => note.OriginalInvoiceNumber).HasColumnName("original_invoice_number").HasMaxLength(30).IsRequired();
        builder.Property(note => note.OriginalInvoiceDate).HasColumnName("original_invoice_date");

        builder.Property(note => note.CustomerCode).HasColumnName("customer_code").HasMaxLength(40).IsRequired();
        builder.Property(note => note.HotelUnitCode).HasColumnName("hotel_unit_code").HasMaxLength(40).IsRequired();
        builder.Property(note => note.CreditNoteDate).HasColumnName("credit_note_date");
        builder.Property(note => note.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(note => note.FullyCreditsInvoice).HasColumnName("fully_credits_invoice");

        builder.Property(note => note.TotalExclVat).HasColumnName("total_excl_vat").HasPrecision(18, 2);
        builder.Property(note => note.TotalVat).HasColumnName("total_vat").HasPrecision(18, 2);
        builder.Property(note => note.TotalInclVat).HasColumnName("total_incl_vat").HasPrecision(18, 2);

        // Droit de timbre contre-passe (P1-3), hors TVA.
        builder.Property(note => note.StampDutyAmount).HasColumnName("stamp_duty_amount").HasPrecision(18, 2);
        builder.Ignore(note => note.TotalToRefund);

        builder.Property(note => note.IssuedAt).HasColumnName("issued_at");
        builder.Property(note => note.IssuedBy).HasColumnName("issued_by").HasMaxLength(160).IsRequired();

        // Longueurs identiques aux instantanes de finance.invoices, dont ils sont recopies.
        builder.Property(note => note.CustomerNameSnapshot).HasColumnName("customer_name_snapshot").HasMaxLength(200).IsRequired();
        builder.Property(note => note.CustomerNifSnapshot).HasColumnName("customer_nif_snapshot").HasMaxLength(20);
        builder.Property(note => note.CustomerRcSnapshot).HasColumnName("customer_rc_snapshot").HasMaxLength(20);
        builder.Property(note => note.CustomerAiSnapshot).HasColumnName("customer_ai_snapshot").HasMaxLength(20);
        builder.Property(note => note.CustomerNisSnapshot).HasColumnName("customer_nis_snapshot").HasMaxLength(20);
        builder.Property(note => note.CustomerAddressSnapshot).HasColumnName("customer_address_snapshot").HasMaxLength(200);
        builder.Property(note => note.IssuerNameSnapshot).HasColumnName("issuer_name_snapshot").HasMaxLength(200);
        builder.Property(note => note.IssuerNifSnapshot).HasColumnName("issuer_nif_snapshot").HasMaxLength(20);
        builder.Property(note => note.IssuerRcSnapshot).HasColumnName("issuer_rc_snapshot").HasMaxLength(20);
        builder.Property(note => note.IssuerAiSnapshot).HasColumnName("issuer_ai_snapshot").HasMaxLength(20);
        builder.Property(note => note.IssuerNisSnapshot).HasColumnName("issuer_nis_snapshot").HasMaxLength(20);
        builder.Property(note => note.IssuerAddressSnapshot).HasColumnName("issuer_address_snapshot").HasMaxLength(200);

        builder.HasIndex(note => note.Number)
            .IsUnique()
            .HasDatabaseName("ux_credit_notes_number");

        // Garde de concurrence de la numerotation, comme ux_invoices_unit_year_sequence : une serie
        // par etablissement et par annee d'emission.
        builder.HasIndex(note => new { note.HotelUnitCode, note.IssuedYear, note.IssuedSequence })
            .IsUnique()
            .HasFilter("number_prefix IS NOT NULL")
            .HasDatabaseName("ux_credit_notes_unit_year_sequence");

        // Les avoirs emis avant la serie par etablissement gardent l'unicite de l'ancienne serie
        // unique par annee.
        builder.HasIndex(note => new { note.IssuedYear, note.IssuedSequence })
            .IsUnique()
            .HasFilter("number_prefix IS NULL")
            .HasDatabaseName("ux_credit_notes_legacy_year_sequence");

        builder.HasIndex(note => note.OriginalInvoiceId)
            .HasDatabaseName("ix_credit_notes_original_invoice_id");

        builder.HasIndex(note => note.CreditNoteDate)
            .HasDatabaseName("ix_credit_notes_credit_note_date");

        builder.HasIndex(note => note.CustomerCode)
            .HasDatabaseName("ix_credit_notes_customer_code");

        builder.HasIndex(note => note.HotelUnitCode)
            .HasDatabaseName("ix_credit_notes_hotel_unit_code");

        builder.HasOne<Invoice>()
            .WithMany()
            .HasForeignKey(note => note.OriginalInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Customer>()
            .WithMany()
            .HasPrincipalKey(customer => customer.Code)
            .HasForeignKey(note => note.CustomerCode)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasPrincipalKey(unit => unit.Code)
            .HasForeignKey(note => note.HotelUnitCode)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(note => note.Lines)
            .WithOne()
            .HasForeignKey(line => line.CreditNoteId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(note => note.Lines)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class CreditNoteLineConfiguration : IEntityTypeConfiguration<CreditNoteLine>
{
    public void Configure(EntityTypeBuilder<CreditNoteLine> builder)
    {
        // Pas de contrainte numerique IN (...) sur le taux, pour la meme raison que
        // invoice_lines : SQLite stocke les decimaux en TEXT.
        builder.ToTable("credit_note_lines", "finance", table =>
        {
            table.HasCheckConstraint(
                "ck_credit_note_lines_line_number_positive",
                "line_number >= 1");
        });

        builder.HasKey(line => line.Id);

        builder.Property(line => line.Id).HasColumnName("id");
        builder.Property(line => line.CreditNoteId).HasColumnName("credit_note_id").IsRequired();
        builder.Property(line => line.LineNumber).HasColumnName("line_number");
        builder.Property(line => line.OriginalLineId).HasColumnName("original_line_id");
        builder.Property(line => line.OriginalLineNumber).HasColumnName("original_line_number");
        builder.Property(line => line.Designation).HasColumnName("designation").HasMaxLength(300).IsRequired();
        builder.Property(line => line.ArticleCode).HasColumnName("article_code").HasMaxLength(40);
        builder.Property(line => line.Quantity).HasColumnName("quantity").HasPrecision(18, 3);
        builder.Property(line => line.UnitPrice).HasColumnName("unit_price").HasPrecision(18, 2);
        builder.Property(line => line.VatRate).HasColumnName("vat_rate").HasPrecision(5, 2);
        builder.Property(line => line.LineTotalExclVat).HasColumnName("line_total_excl_vat").HasPrecision(18, 2);
        builder.Property(line => line.VatAmount).HasColumnName("vat_amount").HasPrecision(18, 2);

        builder.Ignore(line => line.LineTotalInclVat);

        builder.HasIndex(line => line.CreditNoteId)
            .HasDatabaseName("ix_credit_note_lines_credit_note_id");

        // Le cumul credite d'une ligne de facture se lit par cet index.
        builder.HasIndex(line => line.OriginalLineId)
            .HasDatabaseName("ix_credit_note_lines_original_line_id");

        builder.HasOne<InvoiceLine>()
            .WithMany()
            .HasForeignKey(line => line.OriginalLineId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
