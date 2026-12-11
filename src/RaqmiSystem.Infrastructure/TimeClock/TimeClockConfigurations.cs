using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.TimeClock;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.TimeClock;

public sealed class TimeClockDeviceConfiguration : IEntityTypeConfiguration<TimeClockDevice>
{
    public void Configure(EntityTypeBuilder<TimeClockDevice> builder)
    {
        builder.ToTable("time_clock_devices", "timeclock");

        builder.HasKey(device => device.Id);
        builder.Property(device => device.Id).ValueGeneratedNever();

        builder.Property(device => device.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(device => device.Code).HasMaxLength(TimeClockDevice.CodeMaxLength).IsRequired();
        builder.Property(device => device.Label).HasMaxLength(TimeClockDevice.LabelMaxLength).IsRequired();
        builder.Property(device => device.Location).HasMaxLength(TimeClockDevice.LabelMaxLength);
        builder.Property(device => device.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(device => device.UpdatedBy).HasMaxLength(160);
        builder.Property(device => device.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(device => device.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(device => device.LastImportAt).HasConversion(UtcInstant.Converter);

        builder.HasIndex(device => device.Code).IsUnique();

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasForeignKey(device => device.HotelUnitCode)
            .HasPrincipalKey(unit => unit.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ClockingImportConfiguration : IEntityTypeConfiguration<ClockingImport>
{
    public void Configure(EntityTypeBuilder<ClockingImport> builder)
    {
        builder.ToTable(
            "clocking_imports",
            "timeclock",
            table => table.HasCheckConstraint(
                "ck_clocking_imports_counts",
                "\"TotalRows\" >= 0 AND \"MatchedRows\" >= 0 AND \"RejectedRows\" >= 0 AND \"DuplicateRows\" >= 0"));

        builder.HasKey(import => import.Id);
        builder.Property(import => import.Id).ValueGeneratedNever();

        builder.Property(import => import.DeviceCode).HasMaxLength(TimeClockDevice.CodeMaxLength).IsRequired();
        builder.Property(import => import.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(import => import.Source).HasMaxLength(ClockingImport.SourceMaxLength).IsRequired();
        builder.Property(import => import.ImportedBy).HasMaxLength(160).IsRequired();
        builder.Property(import => import.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(import => import.UpdatedBy).HasMaxLength(160);
        builder.Property(import => import.ImportedAt).HasConversion(UtcInstant.Converter);
        builder.Property(import => import.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(import => import.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.HasIndex(import => import.ImportedAt);
    }
}

public sealed class ClockingRecordConfiguration : IEntityTypeConfiguration<ClockingRecord>
{
    public void Configure(EntityTypeBuilder<ClockingRecord> builder)
    {
        builder.ToTable("clocking_records", "timeclock");

        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedNever();

        builder.Property(record => record.DeviceCode).HasMaxLength(TimeClockDevice.CodeMaxLength).IsRequired();
        builder.Property(record => record.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(record => record.BadgeNumber).HasMaxLength(ClockingRecord.BadgeMaxLength).IsRequired();
        builder.Property(record => record.EmployeeNumber).HasMaxLength(60);
        builder.Property(record => record.StampedAt).HasConversion(UtcInstant.Converter);

        builder.Property(record => record.Direction).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(record => record.Rejection).HasConversion<string>().HasMaxLength(30).IsRequired();

        builder.Ignore(record => record.IsMatched);

        builder.HasIndex(record => new { record.BusinessDate, record.DeviceCode });
        builder.HasIndex(record => record.ImportId);

        // L'IDEMPOTENCE DU MODULE TIENT DANS CET INDEX. Un fichier de badgeuse se reimporte sans
        // cesse - reseau coupe, operateur qui recommence, boitier qui renvoie la journee entiere.
        // Le triplet (badgeuse, badge, instant) identifie UN passage et un seul. Sans lui, chaque
        // reimport doublerait les heures travaillees du mois, et la paie avec.
        //
        // Le service ecarte deja les doublons connus AVANT d'ecrire, pour n'ecarter que la ligne
        // fautive plutot que de faire echouer le lot entier ; cet index reste la garantie contre
        // deux imports SIMULTANES, que nulle lecture prealable ne peut couvrir.
        builder.HasIndex(record => new { record.DeviceCode, record.BadgeNumber, record.StampedAt })
            .IsUnique()
            .HasDatabaseName("ux_clocking_records_device_badge_stamp");

        builder.HasOne<ClockingImport>()
            .WithMany()
            .HasForeignKey(record => record.ImportId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
