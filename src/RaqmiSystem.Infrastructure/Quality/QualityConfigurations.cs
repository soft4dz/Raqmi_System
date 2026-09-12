using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Quality;

public sealed class CustomerComplaintConfiguration : IEntityTypeConfiguration<CustomerComplaint>
{
    public void Configure(EntityTypeBuilder<CustomerComplaint> builder)
    {
        // Schema « control », celui des anomalies et des instructions de direction. Une
        // reclamation est le pendant client d'une anomalie ; les separer par un schema
        // laisserait croire a deux natures differentes de registre de controle.
        builder.ToTable("customer_complaints", "control");

        builder.HasKey(complaint => complaint.Id);
        builder.Property(complaint => complaint.Id).ValueGeneratedNever();

        builder.Property(complaint => complaint.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(complaint => complaint.Reference)
            .HasMaxLength(CustomerComplaint.ReferenceMaxLength).IsRequired();
        builder.Property(complaint => complaint.Title)
            .HasMaxLength(CustomerComplaint.TitleMaxLength).IsRequired();
        builder.Property(complaint => complaint.Description)
            .HasMaxLength(CustomerComplaint.TextMaxLength).IsRequired();
        builder.Property(complaint => complaint.CustomerCode).HasMaxLength(40);
        builder.Property(complaint => complaint.ReservationNumber).HasMaxLength(24);
        builder.Property(complaint => complaint.ReceivedBy).HasMaxLength(160).IsRequired();
        builder.Property(complaint => complaint.Assignee).HasMaxLength(160);
        builder.Property(complaint => complaint.FirstResponseBy).HasMaxLength(160);
        builder.Property(complaint => complaint.FirstResponseNote).HasMaxLength(CustomerComplaint.NoteMaxLength);
        builder.Property(complaint => complaint.ResolvedBy).HasMaxLength(160);
        builder.Property(complaint => complaint.Resolution).HasMaxLength(CustomerComplaint.NoteMaxLength);
        builder.Property(complaint => complaint.RootCauseNote).HasMaxLength(CustomerComplaint.NoteMaxLength);
        builder.Property(complaint => complaint.GestureNote).HasMaxLength(CustomerComplaint.NoteMaxLength);
        builder.Property(complaint => complaint.ClosedBy).HasMaxLength(160);
        builder.Property(complaint => complaint.ClosureNote).HasMaxLength(CustomerComplaint.NoteMaxLength);
        builder.Property(complaint => complaint.AnomalyReference).HasMaxLength(24);
        builder.Property(complaint => complaint.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(complaint => complaint.UpdatedBy).HasMaxLength(160);

        // Le geste commercial est de l'argent : meme precision que partout ailleurs dans le
        // produit. L'arrondir differemment ici rendrait le total des gestes incomparable au
        // chiffre d'affaires qu'il vient reduire.
        builder.Property(complaint => complaint.GestureAmount).HasPrecision(18, 2);

        builder.Property(complaint => complaint.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.ReceivedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.AssignedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.FirstRespondedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.ResolvedAt).HasConversion(UtcInstant.Converter);
        builder.Property(complaint => complaint.ClosedAt).HasConversion(UtcInstant.Converter);

        builder.Property(complaint => complaint.Source).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(complaint => complaint.Category).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(complaint => complaint.Status).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(complaint => complaint.RootCause).HasConversion<string>().HasMaxLength(24);

        // Le numero de reclamation est ce par quoi on en parle au client : deux lignes sous le
        // meme numero feraient deux conversations differentes sur la meme reference.
        builder.HasIndex(complaint => complaint.Reference).IsUnique();
        builder.HasIndex(complaint => new { complaint.HotelUnitCode, complaint.Status });

        // L'index de la seule question que l'ecran pose en s'ouvrant : qui attend encore une
        // reponse, et depuis quand.
        builder.HasIndex(complaint => new { complaint.Status, complaint.FirstRespondedAt });

        // La periode d'analyse porte sur la date de RECEPTION, pas de traitement.
        builder.HasIndex(complaint => complaint.ReceivedAt);
    }
}
