using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Accounting;

public sealed class SalesPostingSchemeConfiguration : IEntityTypeConfiguration<SalesPostingScheme>
{
    public void Configure(EntityTypeBuilder<SalesPostingScheme> builder)
    {
        builder.ToTable("sales_posting_schemes", "accounting");

        builder.HasKey(scheme => scheme.Id);
        builder.Property(scheme => scheme.Id).ValueGeneratedNever();

        builder.Property(scheme => scheme.HotelUnitCode).HasMaxLength(32);
        builder.Property(scheme => scheme.JournalCode).HasMaxLength(10).IsRequired();
        builder.Property(scheme => scheme.CustomerAccountCode)
            .HasMaxLength(SalesPostingScheme.AccountCodeMaxLength).IsRequired();
        builder.Property(scheme => scheme.RevenueAccountVat0).HasMaxLength(SalesPostingScheme.AccountCodeMaxLength);
        builder.Property(scheme => scheme.RevenueAccountVat9).HasMaxLength(SalesPostingScheme.AccountCodeMaxLength);
        builder.Property(scheme => scheme.RevenueAccountVat19).HasMaxLength(SalesPostingScheme.AccountCodeMaxLength);
        builder.Property(scheme => scheme.VatAccountVat9).HasMaxLength(SalesPostingScheme.AccountCodeMaxLength);
        builder.Property(scheme => scheme.VatAccountVat19).HasMaxLength(SalesPostingScheme.AccountCodeMaxLength);
        builder.Property(scheme => scheme.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(scheme => scheme.UpdatedBy).HasMaxLength(160);
        builder.Property(scheme => scheme.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(scheme => scheme.UpdatedAt).HasConversion(UtcInstant.Converter);

        // UN SEUL schema par unite, et un seul pour le groupe (unite nulle). Deux schemas
        // concurrents pour la meme unite feraient dependre le compte credite de l'ordre de
        // lecture - autrement dit du hasard.
        builder.HasIndex(scheme => scheme.HotelUnitCode).IsUnique();

        // PAS de cle etrangere vers le plan de comptes : l'existence des comptes est verifiee par
        // IAccountingService a la creation de l'ecriture, la ou le message d'erreur peut etre
        // utile. Une contrainte ici ferait echouer l'enregistrement du schema sur une violation
        // de cle, sans dire lequel des cinq comptes est en cause.
    }
}

public sealed class SalesCentralisationConfiguration : IEntityTypeConfiguration<SalesCentralisation>
{
    public void Configure(EntityTypeBuilder<SalesCentralisation> builder)
    {
        builder.ToTable("sales_centralisations", "accounting");

        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();

        builder.Property(row => row.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(row => row.CentralisedBy).HasMaxLength(160).IsRequired();
        builder.Property(row => row.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(row => row.UpdatedBy).HasMaxLength(160);
        builder.Property(row => row.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(row => row.CentralisedAt).HasConversion(UtcInstant.Converter);

        builder.Property(row => row.TotalExclVat).HasPrecision(18, 2);
        builder.Property(row => row.TotalVat).HasPrecision(18, 2);

        // LA CLE D'IDEMPOTENCE DU MODULE : une journee d'une unite ne se centralise qu'une fois.
        // Sans cet index, un double clic compterait le chiffre d'affaires deux fois.
        builder.HasIndex(row => new { row.HotelUnitCode, row.BusinessDate }).IsUnique();

        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(row => row.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
