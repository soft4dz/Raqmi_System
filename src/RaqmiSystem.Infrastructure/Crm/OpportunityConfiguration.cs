using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Crm;

public sealed class OpportunityConfiguration : IEntityTypeConfiguration<Opportunity>
{
    public void Configure(EntityTypeBuilder<Opportunity> builder)
    {
        builder.ToTable("opportunities", "crm");

        builder.HasKey(opportunity => opportunity.Id);
        builder.Property(opportunity => opportunity.Id).ValueGeneratedNever();

        builder.Property(opportunity => opportunity.Reference).HasMaxLength(Opportunity.ReferenceMaxLength).IsRequired();
        builder.Property(opportunity => opportunity.Title).HasMaxLength(Opportunity.TitleMaxLength).IsRequired();
        builder.Property(opportunity => opportunity.ProspectName).HasMaxLength(200).IsRequired();
        builder.Property(opportunity => opportunity.CustomerCode).HasMaxLength(40);
        builder.Property(opportunity => opportunity.HotelUnitCode).HasMaxLength(32);
        builder.Property(opportunity => opportunity.Owner).HasMaxLength(160).IsRequired();
        builder.Property(opportunity => opportunity.NextAction).HasMaxLength(Opportunity.NoteMaxLength);
        builder.Property(opportunity => opportunity.LostReason).HasMaxLength(Opportunity.NoteMaxLength);
        builder.Property(opportunity => opportunity.ClosedBy).HasMaxLength(160);
        builder.Property(opportunity => opportunity.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(opportunity => opportunity.UpdatedBy).HasMaxLength(160);

        builder.Property(opportunity => opportunity.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(opportunity => opportunity.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(opportunity => opportunity.StageChangedAt).HasConversion(UtcInstant.Converter);
        builder.Property(opportunity => opportunity.ClosedAt).HasConversion(UtcInstant.Converter);

        builder.Property(opportunity => opportunity.EstimatedAmount).HasPrecision(18, 2);

        builder.Property(opportunity => opportunity.Stage).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(opportunity => opportunity.Reference).IsUnique();
        builder.HasIndex(opportunity => new { opportunity.Stage, opportunity.NextActionOn });
        builder.HasIndex(opportunity => opportunity.CustomerCode);

        // PAS de cle etrangere vers le client : une affaire naît souvent avant la fiche client, et
        // l'exiger obligerait a creer des fiches pour des prospects qui ne signeront jamais. Le
        // code est indexe pour le rapprochement, sans contrainte.
    }
}
