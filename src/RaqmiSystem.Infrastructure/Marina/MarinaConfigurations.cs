using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Marina;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Marina;

public sealed class BerthConfiguration : IEntityTypeConfiguration<Berth>
{
    public void Configure(EntityTypeBuilder<Berth> builder)
    {
        builder.ToTable(
            "berths",
            "marina",
            table => table.HasCheckConstraint(
                "ck_berths_dimensions_positive",
                "\"MaxLengthMeters\" > 0 AND \"MaxBeamMeters\" > 0 AND \"MaxDraftMeters\" > 0"));

        builder.HasKey(berth => berth.Id);

        // ValueGeneratedNever : les entites de ce lot s'attribuent leur propre Id. Sans cela, un
        // enfant decouvert par la detection de changements avec sa cle deja renseignee est lu par
        // EF comme « cette ligne existe » et produit un UPDATE contre une ligne jamais inseree.
        // Meme convention que JournalEntryLineConfiguration.
        builder.Property(berth => berth.Id).ValueGeneratedNever();

        builder.Property(berth => berth.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(berth => berth.Code).HasMaxLength(Berth.CodeMaxLength).IsRequired();
        builder.Property(berth => berth.Label).HasMaxLength(Berth.LabelMaxLength).IsRequired();
        builder.Property(berth => berth.MaxLengthMeters).HasPrecision(6, 2);
        builder.Property(berth => berth.MaxBeamMeters).HasPrecision(6, 2);
        builder.Property(berth => berth.MaxDraftMeters).HasPrecision(6, 2);
        builder.Property(berth => berth.MonthlyRate).HasPrecision(18, 2);
        builder.Property(berth => berth.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(berth => berth.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(berth => berth.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(berth => berth.UpdatedBy).HasMaxLength(160);

        builder.HasIndex(berth => new { berth.HotelUnitCode, berth.Code }).IsUnique();

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasForeignKey(berth => berth.HotelUnitCode)
            .HasPrincipalKey(unit => unit.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class VesselConfiguration : IEntityTypeConfiguration<Vessel>
{
    public void Configure(EntityTypeBuilder<Vessel> builder)
    {
        builder.ToTable(
            "vessels",
            "marina",
            table => table.HasCheckConstraint(
                "ck_vessels_dimensions_positive",
                "\"LengthMeters\" > 0 AND \"BeamMeters\" > 0 AND \"DraftMeters\" > 0"));

        builder.HasKey(vessel => vessel.Id);
        builder.Property(vessel => vessel.Id).ValueGeneratedNever();

        builder.Property(vessel => vessel.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(vessel => vessel.Registration).HasMaxLength(Vessel.RegistrationMaxLength).IsRequired();
        builder.Property(vessel => vessel.Name).HasMaxLength(Vessel.NameMaxLength).IsRequired();
        builder.Property(vessel => vessel.OwnerName).HasMaxLength(Vessel.NameMaxLength).IsRequired();
        builder.Property(vessel => vessel.OwnerPhone).HasMaxLength(40);
        builder.Property(vessel => vessel.LengthMeters).HasPrecision(6, 2);
        builder.Property(vessel => vessel.BeamMeters).HasPrecision(6, 2);
        builder.Property(vessel => vessel.DraftMeters).HasPrecision(6, 2);
        builder.Property(vessel => vessel.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(vessel => vessel.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(vessel => vessel.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(vessel => vessel.UpdatedBy).HasMaxLength(160);

        // L'immatriculation EST l'identite du bateau : deux bateaux homonymes sont normaux, deux
        // immatriculations identiques dans le meme port ne le sont pas.
        builder.HasIndex(vessel => new { vessel.HotelUnitCode, vessel.Registration }).IsUnique();

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasForeignKey(vessel => vessel.HotelUnitCode)
            .HasPrincipalKey(unit => unit.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BerthAssignmentConfiguration : IEntityTypeConfiguration<BerthAssignment>
{
    public void Configure(EntityTypeBuilder<BerthAssignment> builder)
    {
        builder.ToTable(
            "berth_assignments",
            "marina",
            table => table.HasCheckConstraint("ck_berth_assignments_period", "\"ToDate\" > \"FromDate\""));

        builder.HasKey(assignment => assignment.Id);
        builder.Property(assignment => assignment.Id).ValueGeneratedNever();

        builder.Property(assignment => assignment.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(assignment => assignment.MonthlyRate).HasPrecision(18, 2);
        builder.Property(assignment => assignment.Notes).HasMaxLength(BerthAssignment.NotesMaxLength);
        builder.Property(assignment => assignment.ClosureReason).HasMaxLength(BerthAssignment.NotesMaxLength);
        builder.Property(assignment => assignment.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(assignment => assignment.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(assignment => assignment.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(assignment => assignment.UpdatedBy).HasMaxLength(160);

        builder.Property(assignment => assignment.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(assignment => assignment.BerthId);
        builder.HasIndex(assignment => assignment.VesselId);

        // CE QUE CET INDEX GARANTIT, ET CE QU'IL NE GARANTIT PAS. Il interdit deux contrats
        // ACTIFS commencant le meme jour sur le meme emplacement - le cas du double clic et de la
        // double saisie simultanee. Il ne peut PAS exprimer le chevauchement general (« du 1er au
        // 30 » contre « du 15 au 45 ») : cela demanderait une contrainte d'exclusion PostgreSQL
        // sur un type intervalle, qu'EF ne sait pas decrire et que SQLite ne connait pas.
        //
        // Le chevauchement general est donc garanti par la LECTURE EN TRANSACTION SERIALIZABLE de
        // MarinaService : deux transactions concurrentes qui lisent toutes deux « libre » ne
        // peuvent pas valider toutes les deux, la seconde echoue en erreur de serialisation et
        // rejoue. C'est une vraie garantie, pas un controle applicatif optimiste - mais elle vit
        // dans le service, et il fallait le dire ici plutot que de laisser croire a un index qui
        // ferait plus qu'il ne fait.
        builder.HasIndex(assignment => new { assignment.BerthId, assignment.FromDate })
            .IsUnique()
            .HasFilter("\"Status\" = 'Active'")
            .HasDatabaseName("ux_berth_assignments_active_start");

        builder.HasOne<Berth>()
            .WithMany()
            .HasForeignKey(assignment => assignment.BerthId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Vessel>()
            .WithMany()
            .HasForeignKey(assignment => assignment.VesselId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
