using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Purchasing;

public sealed class TenderConfiguration : IEntityTypeConfiguration<Tender>
{
    public void Configure(EntityTypeBuilder<Tender> builder)
    {
        builder.ToTable("tenders", "purchasing");

        builder.HasKey(tender => tender.Id);
        builder.Property(tender => tender.Id).ValueGeneratedNever();

        builder.Property(tender => tender.Reference).HasMaxLength(Tender.ReferenceMaxLength).IsRequired();
        builder.Property(tender => tender.Title).HasMaxLength(Tender.TitleMaxLength).IsRequired();
        builder.Property(tender => tender.Description).HasMaxLength(Tender.DescriptionMaxLength);
        builder.Property(tender => tender.HotelUnitCode).HasMaxLength(32);
        builder.Property(tender => tender.ClosureReason).HasMaxLength(Tender.ReasonMaxLength);
        builder.Property(tender => tender.OpenedBy).HasMaxLength(160);
        builder.Property(tender => tender.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(tender => tender.UpdatedBy).HasMaxLength(160);

        builder.Property(tender => tender.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(tender => tender.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(tender => tender.PublishedAt).HasConversion(UtcInstant.Converter);
        builder.Property(tender => tender.OpenedAt).HasConversion(UtcInstant.Converter);
        builder.Property(tender => tender.ClosedAt).HasConversion(UtcInstant.Converter);

        builder.Property(tender => tender.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(tender => tender.Reference).IsUnique();
        builder.HasIndex(tender => new { tender.Status, tender.SubmissionDeadline });

        // L'OUVERTURE EST DATEE DES QU'ELLE A EU LIEU, ET JAMAIS AVANT. La contrainte dit
        // exactement l'invariant du domaine : les deux etats qui suivent l'ouverture portent une
        // date d'ouverture, les trois autres n'en portent pas. Une ligne qui violerait cela
        // rendrait des plis lisibles sans que personne n'ait ouvert quoi que ce soit.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_tenders_opened_at_matches_status",
            """
            ("Status" IN ('Ouvert', 'Attribue') AND "OpenedAt" IS NOT NULL)
            OR ("Status" NOT IN ('Ouvert', 'Attribue') AND "OpenedAt" IS NULL)
            """));

        builder.HasMany(tender => tender.Lots)
            .WithOne()
            .HasForeignKey(lot => lot.TenderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(tender => tender.Bids)
            .WithOne()
            .HasForeignKey(bid => bid.TenderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(tender => tender.Lots).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(tender => tender.Bids).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class TenderLotConfiguration : IEntityTypeConfiguration<TenderLot>
{
    public void Configure(EntityTypeBuilder<TenderLot> builder)
    {
        builder.ToTable("tender_lots", "purchasing");

        builder.HasKey(lot => lot.Id);
        builder.Property(lot => lot.Id).ValueGeneratedNever();

        builder.Property(lot => lot.Label).HasMaxLength(TenderLot.LabelMaxLength).IsRequired();
        builder.Property(lot => lot.Unit).HasMaxLength(TenderLot.UnitMaxLength).IsRequired();
        builder.Property(lot => lot.AwardedSupplierCode).HasMaxLength(40);
        builder.Property(lot => lot.Reason).HasMaxLength(Tender.ReasonMaxLength);

        builder.Property(lot => lot.Quantity).HasPrecision(18, 3);
        builder.Property(lot => lot.EstimatedAmount).HasPrecision(18, 2);
        builder.Property(lot => lot.AwardedAmount).HasPrecision(18, 2);

        builder.Property(lot => lot.Outcome).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(lot => lot.SettledAt).HasConversion(UtcInstant.Converter);

        builder.HasIndex(lot => new { lot.TenderId, lot.LotNumber }).IsUnique();

        // Une attribution porte TOUJOURS son attributaire et son montant ; une issue infructueuse
        // porte TOUJOURS son motif. La base refuse les demi-decisions.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_tender_lots_outcome_is_complete",
            """
            ("Outcome" = 'EnAttente' AND "AwardedSupplierCode" IS NULL AND "AwardedAmount" IS NULL)
            OR ("Outcome" = 'Attribue' AND "AwardedSupplierCode" IS NOT NULL AND "AwardedAmount" IS NOT NULL)
            OR ("Outcome" = 'Infructueux' AND "Reason" IS NOT NULL)
            """));
    }
}

public sealed class TenderBidConfiguration : IEntityTypeConfiguration<TenderBid>
{
    public void Configure(EntityTypeBuilder<TenderBid> builder)
    {
        builder.ToTable("tender_bids", "purchasing");

        builder.HasKey(bid => bid.Id);
        builder.Property(bid => bid.Id).ValueGeneratedNever();

        builder.Property(bid => bid.SupplierCode).HasMaxLength(40).IsRequired();
        builder.Property(bid => bid.Note).HasMaxLength(TenderBid.NoteMaxLength);
        builder.Property(bid => bid.RecordedBy).HasMaxLength(160).IsRequired();
        builder.Property(bid => bid.RecordedAt).HasConversion(UtcInstant.Converter);

        // UN SEUL PLI PAR FOURNISSEUR ET PAR CONSULTATION. Sans cet index, deux depots simultanes
        // du meme fournisseur passeraient tous les deux la verification du domaine et l'un des
        // deux chiffrages ferait foi au hasard de l'ordre de lecture.
        builder.HasIndex(bid => new { bid.TenderId, bid.SupplierCode }).IsUnique();

        builder.HasMany(bid => bid.Lines)
            .WithOne()
            .HasForeignKey(line => line.TenderBidId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(bid => bid.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class TenderBidLineConfiguration : IEntityTypeConfiguration<TenderBidLine>
{
    public void Configure(EntityTypeBuilder<TenderBidLine> builder)
    {
        builder.ToTable("tender_bid_lines", "purchasing");

        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.Amount).HasPrecision(18, 2);

        builder.HasIndex(line => new { line.TenderBidId, line.TenderLotId }).IsUnique();
        builder.HasIndex(line => line.TenderLotId);

        builder.ToTable(table => table.HasCheckConstraint(
            "ck_tender_bid_lines_amount_is_positive",
            """ "Amount" > 0 """));
    }
}
