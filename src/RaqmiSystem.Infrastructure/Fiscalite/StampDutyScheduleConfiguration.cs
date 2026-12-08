using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Fiscalite;

namespace RaqmiSystem.Infrastructure.Fiscalite;

/// <summary>
/// Bareme du droit de timbre (P1-3) : ligne unique, meme garde que sifec_config (cle singleton
/// figee par contrainte de verification et index unique).
/// </summary>
public sealed class StampDutyScheduleConfiguration : IEntityTypeConfiguration<StampDutySchedule>
{
    public void Configure(EntityTypeBuilder<StampDutySchedule> builder)
    {
        builder.ToTable("stamp_duty_schedule", "fiscalite", table =>
        {
            table.HasCheckConstraint("ck_stamp_duty_schedule_singleton", "singleton_key = 'GLOBAL'");
        });

        builder.HasKey(schedule => schedule.Id);

        builder.Property(schedule => schedule.Id).HasColumnName("id");
        FiscaliteAudit.Apply(builder);

        builder.Property(schedule => schedule.SingletonKey).HasColumnName("singleton_key").HasMaxLength(10).IsRequired();
        builder.Property(schedule => schedule.IsEnabled).HasColumnName("is_enabled");
        builder.Property(schedule => schedule.ExemptionThreshold).HasColumnName("exemption_threshold").HasPrecision(18, 2);
        builder.Property(schedule => schedule.TrancheSize).HasColumnName("tranche_size").HasPrecision(18, 2);
        builder.Property(schedule => schedule.FirstBracketCeiling).HasColumnName("first_bracket_ceiling").HasPrecision(18, 2);
        builder.Property(schedule => schedule.FirstBracketRate).HasColumnName("first_bracket_rate").HasPrecision(18, 4);
        builder.Property(schedule => schedule.SecondBracketCeiling).HasColumnName("second_bracket_ceiling").HasPrecision(18, 2);
        builder.Property(schedule => schedule.SecondBracketRate).HasColumnName("second_bracket_rate").HasPrecision(18, 4);
        builder.Property(schedule => schedule.AboveRate).HasColumnName("above_rate").HasPrecision(18, 4);
        builder.Property(schedule => schedule.MinimumDuty).HasColumnName("minimum_duty").HasPrecision(18, 2);
        builder.Property(schedule => schedule.MaximumDuty).HasColumnName("maximum_duty").HasPrecision(18, 2);
        builder.Property(schedule => schedule.LegalReference)
            .HasColumnName("legal_reference")
            .HasMaxLength(StampDutySchedule.LegalReferenceMaxLength)
            .IsRequired();

        builder.HasIndex(schedule => schedule.SingletonKey)
            .IsUnique()
            .HasDatabaseName("ux_stamp_duty_schedule_singleton_key");
    }
}
