using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Anomalies;

public sealed class AnomalyReportConfiguration : IEntityTypeConfiguration<AnomalyReport>
{
    public void Configure(EntityTypeBuilder<AnomalyReport> builder)
    {
        // Schema « control », deja celui des instructions de direction : les deux sont des
        // registres de controle interne, et ouvrir un schema par module finirait par en compter
        // autant que de tables.
        builder.ToTable("anomaly_reports", "control");

        builder.HasKey(anomaly => anomaly.Id);
        builder.Property(anomaly => anomaly.Id).ValueGeneratedNever();

        builder.Property(anomaly => anomaly.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(anomaly => anomaly.Reference).HasMaxLength(AnomalyReport.ReferenceMaxLength).IsRequired();
        builder.Property(anomaly => anomaly.Title).HasMaxLength(AnomalyReport.TitleMaxLength).IsRequired();
        builder.Property(anomaly => anomaly.Description).HasMaxLength(AnomalyReport.TextMaxLength).IsRequired();
        builder.Property(anomaly => anomaly.Location).HasMaxLength(200);
        builder.Property(anomaly => anomaly.SourceReference).HasMaxLength(120);
        builder.Property(anomaly => anomaly.DeclaredBy).HasMaxLength(160).IsRequired();
        builder.Property(anomaly => anomaly.Assignee).HasMaxLength(160);
        builder.Property(anomaly => anomaly.CorrectionNote).HasMaxLength(AnomalyReport.NoteMaxLength);
        builder.Property(anomaly => anomaly.CorrectedBy).HasMaxLength(160);
        builder.Property(anomaly => anomaly.ClosureNote).HasMaxLength(AnomalyReport.NoteMaxLength);
        builder.Property(anomaly => anomaly.ClosedBy).HasMaxLength(160);
        builder.Property(anomaly => anomaly.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(anomaly => anomaly.UpdatedBy).HasMaxLength(160);

        builder.Property(anomaly => anomaly.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(anomaly => anomaly.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(anomaly => anomaly.DeclaredAt).HasConversion(UtcInstant.Converter);
        builder.Property(anomaly => anomaly.AssignedAt).HasConversion(UtcInstant.Converter);
        builder.Property(anomaly => anomaly.CorrectedAt).HasConversion(UtcInstant.Converter);
        builder.Property(anomaly => anomaly.ClosedAt).HasConversion(UtcInstant.Converter);

        builder.Property(anomaly => anomaly.Source).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(anomaly => anomaly.Severity).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(anomaly => anomaly.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        // Le numero d'anomalie est ce par quoi on en parle : deux lignes sous le meme numero
        // feraient deux conversations differentes sur la meme reference.
        builder.HasIndex(anomaly => anomaly.Reference).IsUnique();
        builder.HasIndex(anomaly => new { anomaly.HotelUnitCode, anomaly.Status });
        builder.HasIndex(anomaly => new { anomaly.Status, anomaly.DueOn });
    }
}
