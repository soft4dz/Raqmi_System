using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Regulatory;

public sealed class RegulatoryTextConfiguration : IEntityTypeConfiguration<RegulatoryText>
{
    public void Configure(EntityTypeBuilder<RegulatoryText> builder)
    {
        builder.ToTable("regulatory_texts", "compliance");

        builder.HasKey(text => text.Id);
        builder.Property(text => text.Id).ValueGeneratedNever();

        builder.Property(text => text.Reference).HasMaxLength(RegulatoryText.ReferenceMaxLength).IsRequired();
        builder.Property(text => text.Title).HasMaxLength(RegulatoryText.TitleMaxLength).IsRequired();
        builder.Property(text => text.Source).HasMaxLength(RegulatoryText.SourceMaxLength).IsRequired();
        builder.Property(text => text.Summary).HasMaxLength(RegulatoryText.SummaryMaxLength);
        builder.Property(text => text.ImpactNote).HasMaxLength(RegulatoryText.SummaryMaxLength);
        builder.Property(text => text.Url).HasMaxLength(500);
        builder.Property(text => text.AssessedBy).HasMaxLength(160);
        builder.Property(text => text.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(text => text.UpdatedBy).HasMaxLength(160);
        builder.Property(text => text.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(text => text.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(text => text.AssessedAt).HasConversion(UtcInstant.Converter);

        builder.Property(text => text.Impact)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        // La reference officielle identifie le texte : deux lignes pour la meme loi feraient deux
        // registres paralleles, et une echeance rattachee a la mauvaise.
        builder.HasIndex(text => text.Reference).IsUnique();
        builder.HasIndex(text => text.Impact);
    }
}

public sealed class ComplianceDeadlineConfiguration : IEntityTypeConfiguration<ComplianceDeadline>
{
    public void Configure(EntityTypeBuilder<ComplianceDeadline> builder)
    {
        builder.ToTable("compliance_deadlines", "compliance");

        builder.HasKey(deadline => deadline.Id);
        builder.Property(deadline => deadline.Id).ValueGeneratedNever();

        builder.Property(deadline => deadline.Label).HasMaxLength(ComplianceDeadline.LabelMaxLength).IsRequired();
        builder.Property(deadline => deadline.Owner).HasMaxLength(160).IsRequired();
        builder.Property(deadline => deadline.HotelUnitCode).HasMaxLength(32);
        builder.Property(deadline => deadline.SettlementNote).HasMaxLength(ComplianceDeadline.NoteMaxLength);
        builder.Property(deadline => deadline.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(deadline => deadline.UpdatedBy).HasMaxLength(160);
        builder.Property(deadline => deadline.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(deadline => deadline.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.Property(deadline => deadline.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(deadline => deadline.RegulatoryTextId);
        builder.HasIndex(deadline => new { deadline.Status, deadline.DueOn });

        builder.HasOne<RegulatoryText>()
            .WithMany()
            .HasForeignKey(deadline => deadline.RegulatoryTextId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
