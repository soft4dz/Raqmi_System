using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Accounting;

public sealed class AutomaticPostingSettingsConfiguration : IEntityTypeConfiguration<AutomaticPostingSettings>
{
    public void Configure(EntityTypeBuilder<AutomaticPostingSettings> builder)
    {
        builder.ToTable("automatic_posting_settings", "accounting");

        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();

        builder.Property(row => row.HotelUnitCode).HasMaxLength(32);
        builder.Property(row => row.CashJournalCode).HasMaxLength(AutomaticPostingSettings.JournalCodeMaxLength);
        builder.Property(row => row.BankJournalCode).HasMaxLength(AutomaticPostingSettings.JournalCodeMaxLength);
        builder.Property(row => row.PurchaseJournalCode).HasMaxLength(AutomaticPostingSettings.JournalCodeMaxLength);
        builder.Property(row => row.CashAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.CardAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.ChequeAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.TransferAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.UnallocatedReceiptAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.SupplierAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.PurchaseExpenseAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.PurchaseVatAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.StampDutyAccountCode).HasMaxLength(AutomaticPostingSettings.AccountCodeMaxLength);
        builder.Property(row => row.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(row => row.UpdatedBy).HasMaxLength(160);
        builder.Property(row => row.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.UpdatedAt).HasConversion(UtcInstant.Converter);

        // Un seul jeu de reglages par unite, un seul pour le groupe (unite nulle) : deux reglages
        // concurrents feraient dependre le compte debite de l'ordre de lecture.
        builder.HasIndex(row => row.HotelUnitCode)
            .IsUnique()
            .HasDatabaseName("ux_automatic_posting_settings_unit");
    }
}

public sealed class AutomaticPostingConfiguration : IEntityTypeConfiguration<AutomaticPosting>
{
    public void Configure(EntityTypeBuilder<AutomaticPosting> builder)
    {
        builder.ToTable("automatic_postings", "accounting", table =>
        {
            table.HasCheckConstraint("ck_automatic_postings_source_type", "\"SourceType\" BETWEEN 1 AND 4");
            table.HasCheckConstraint("ck_automatic_postings_amount", "\"Amount\" >= 0");

            // Un lien ouvert n'a ni date de cloture ni contre-passation ; un lien clos a sa date ;
            // seule une contre-passation (2) nomme une ecriture de cloture.
            table.HasCheckConstraint(
                "ck_automatic_postings_closure",
                "(\"Closure\" IS NULL AND \"ClosedAt\" IS NULL AND \"ReversalEntryId\" IS NULL) "
                + "OR (COALESCE(\"Closure\", 0) IN (1, 3) AND \"ClosedAt\" IS NOT NULL AND \"ReversalEntryId\" IS NULL) "
                + "OR (COALESCE(\"Closure\", 0) = 2 AND \"ClosedAt\" IS NOT NULL AND \"ReversalEntryId\" IS NOT NULL)");
        });

        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();

        builder.Property(row => row.SourceNumber).HasMaxLength(AutomaticPosting.SourceNumberMaxLength).IsRequired();
        builder.Property(row => row.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(row => row.Amount).HasPrecision(18, 2);
        builder.Property(row => row.GeneratedBy).HasMaxLength(160).IsRequired();
        builder.Property(row => row.ClosedBy).HasMaxLength(160);
        builder.Property(row => row.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(row => row.UpdatedBy).HasMaxLength(160);
        builder.Property(row => row.GeneratedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.ClosedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Ignore(row => row.IsOpen);

        // LA CLE D'IDEMPOTENCE : une piece n'a qu'un lien OUVERT. Le filtre laisse les liens clos
        // en historique - une piece dont le brouillon a ete abandonne a la main peut etre
        // regeneree, sans jamais coexister avec une seconde ecriture vivante.
        builder.HasIndex(row => new { row.SourceType, row.SourceId })
            .IsUnique()
            .HasFilter("\"Closure\" IS NULL")
            .HasDatabaseName("ux_automatic_postings_open_source");

        // Une ecriture ne sert qu'une piece.
        builder.HasIndex(row => row.JournalEntryId)
            .IsUnique()
            .HasDatabaseName("ux_automatic_postings_journal_entry");

        builder.HasIndex(row => new { row.HotelUnitCode, row.SourceDate })
            .HasDatabaseName("ix_automatic_postings_unit_date");

        builder.HasIndex(row => row.ReversalEntryId)
            .HasDatabaseName("ix_automatic_postings_reversal_entry");

        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(row => row.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_automatic_postings_journal_entry");

        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(row => row.ReversalEntryId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_automatic_postings_reversal_entry");
    }
}
