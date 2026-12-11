using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Integrations;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Integrations;

public sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices", "integration");

        builder.HasKey(device => device.Id);
        builder.Property(device => device.Id).ValueGeneratedNever();

        builder.Property(device => device.Code).HasMaxLength(Device.CodeMaxLength).IsRequired();
        builder.Property(device => device.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(device => device.Label).HasMaxLength(Device.LabelMaxLength).IsRequired();
        builder.Property(device => device.Vendor).HasMaxLength(Device.VendorMaxLength);
        builder.Property(device => device.Location).HasMaxLength(Device.LocationMaxLength);
        builder.Property(device => device.Endpoint).HasMaxLength(Device.EndpointMaxLength).IsRequired();
        builder.Property(device => device.LastProbeMessage).HasMaxLength(Device.ReasonMaxLength);
        builder.Property(device => device.RetirementReason).HasMaxLength(Device.ReasonMaxLength);
        builder.Property(device => device.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(device => device.UpdatedBy).HasMaxLength(160);

        builder.Property(device => device.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(device => device.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(device => device.LastProbedAt).HasConversion(UtcInstant.Converter);
        builder.Property(device => device.RetiredAt).HasConversion(UtcInstant.Converter);

        builder.Property(device => device.Kind).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(device => device.Link).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(device => device.State).HasConversion<string>().HasMaxLength(16).IsRequired();

        // LE CODE EST UNIQUE PAR UNITE, pas globalement : « IMP-CUISINE » a du sens dans chaque
        // hotel du groupe, et exiger « IMP-CUISINE-HTL02 » obligerait chaque etablissement a
        // connaitre les autres pour nommer ses propres imprimantes.
        builder.HasIndex(device => new { device.HotelUnitCode, device.Code }).IsUnique();
        builder.HasIndex(device => new { device.HotelUnitCode, device.Kind, device.State });

        // Un retrait porte TOUJOURS sa date et son motif : un materiel « retire » sans dire
        // pourquoi ni quand ne se distingue plus d'une erreur de saisie.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_devices_retirement_is_complete",
            """
            ("State" = 'Retire' AND "RetiredAt" IS NOT NULL AND "RetirementReason" IS NOT NULL)
            OR ("State" <> 'Retire' AND "RetiredAt" IS NULL AND "RetirementReason" IS NULL)
            """));
    }
}

public sealed class DeviceEventConfiguration : IEntityTypeConfiguration<DeviceEvent>
{
    public void Configure(EntityTypeBuilder<DeviceEvent> builder)
    {
        builder.ToTable("device_events", "integration");

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();

        builder.Property(entry => entry.Message).HasMaxLength(DeviceEvent.MessageMaxLength).IsRequired();
        builder.Property(entry => entry.RecordedBy).HasMaxLength(160).IsRequired();
        builder.Property(entry => entry.OccurredAt).HasConversion(UtcInstant.Converter);
        builder.Property(entry => entry.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();

        // La main courante se lit toujours du plus recent au plus ancien, materiel par materiel.
        builder.HasIndex(entry => new { entry.DeviceId, entry.OccurredAt });

        // CASCADE ici, contrairement au reste du depot : la main courante d'un materiel n'a aucun
        // sens sans lui. Mais un materiel ne se supprime pas - il se retire (voir Device.Retire) -
        // donc ce chemin ne s'emprunte qu'a la purge d'une unite entiere.
        builder.HasOne<Device>()
            .WithMany()
            .HasForeignKey(entry => entry.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
