using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Directives;

public sealed class DirectionInstructionConfiguration : IEntityTypeConfiguration<DirectionInstruction>
{
    public void Configure(EntityTypeBuilder<DirectionInstruction> builder)
    {
        builder.ToTable("instructions", "control");

        builder.HasKey(instruction => instruction.Id);
        builder.Property(instruction => instruction.Id).ValueGeneratedNever();

        builder.Property(instruction => instruction.HotelUnitCode).HasMaxLength(32);
        builder.Property(instruction => instruction.Title).HasMaxLength(DirectionInstruction.TitleMaxLength).IsRequired();
        builder.Property(instruction => instruction.Body).HasMaxLength(DirectionInstruction.BodyMaxLength).IsRequired();
        builder.Property(instruction => instruction.ClosureNote).HasMaxLength(DirectionInstruction.NoteMaxLength);
        builder.Property(instruction => instruction.IssuedBy).HasMaxLength(160);
        builder.Property(instruction => instruction.ClosedBy).HasMaxLength(160);
        builder.Property(instruction => instruction.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(instruction => instruction.UpdatedBy).HasMaxLength(160);
        builder.Property(instruction => instruction.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(instruction => instruction.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(instruction => instruction.IssuedAt).HasConversion(UtcInstant.Converter);
        builder.Property(instruction => instruction.ClosedAt).HasConversion(UtcInstant.Converter);

        builder.Property(instruction => instruction.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(instruction => instruction.Priority).HasConversion<string>().HasMaxLength(20).IsRequired();

        // Totaux et retard sont derives : jamais stockes, donc jamais desynchronises.
        builder.Ignore(instruction => instruction.AcknowledgementCount);

        builder.HasMany(instruction => instruction.Acknowledgements)
            .WithOne()
            .HasForeignKey(acknowledgement => acknowledgement.InstructionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(instruction => instruction.Acknowledgements).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(instruction => new { instruction.Status, instruction.DueOn });
    }
}

public sealed class InstructionAcknowledgementConfiguration : IEntityTypeConfiguration<InstructionAcknowledgement>
{
    public void Configure(EntityTypeBuilder<InstructionAcknowledgement> builder)
    {
        builder.ToTable("instruction_acknowledgements", "control");

        builder.HasKey(acknowledgement => acknowledgement.Id);
        builder.Property(acknowledgement => acknowledgement.Id).ValueGeneratedNever();

        builder.Property(acknowledgement => acknowledgement.Actor).HasMaxLength(160).IsRequired();
        builder.Property(acknowledgement => acknowledgement.AcknowledgedAt).HasConversion(UtcInstant.Converter);

        // UNE SEULE FOIS PAR PERSONNE, garanti par la base et non par une lecture prealable : deux
        // clics rapides sur le meme bouton gonfleraient sinon le compteur de lecteurs, qui est
        // precisement ce que le dirigeant regarde.
        builder.HasIndex(acknowledgement => new { acknowledgement.InstructionId, acknowledgement.Actor })
            .IsUnique()
            .HasDatabaseName("ux_instruction_acknowledgements_actor");
    }
}
