using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.TechnicalMaintenance;
using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Infrastructure.TechnicalMaintenance;

public sealed class EquipmentConfiguration : IEntityTypeConfiguration<Equipment>
{
    public void Configure(EntityTypeBuilder<Equipment> b)
    {
        b.ToTable("maintenance_equipment", "technical_maintenance"); b.HasKey(x => x.Id);
        b.Property(x => x.HotelUnitCode).HasMaxLength(40).IsRequired();
        b.Property(x => x.Code).HasMaxLength(40).IsRequired();
        b.Property(x => x.Name).HasMaxLength(160).IsRequired();
        b.Property(x => x.Location).HasMaxLength(160).IsRequired();
        b.HasIndex(x => new { x.HotelUnitCode, x.Code }).IsUnique();
        b.HasOne<HotelUnit>().WithMany().HasForeignKey(x => x.HotelUnitCode).HasPrincipalKey(x => x.Code).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkOrderConfiguration : IEntityTypeConfiguration<WorkOrder>
{
    public void Configure(EntityTypeBuilder<WorkOrder> b)
    {
        b.ToTable("maintenance_work_orders", "technical_maintenance"); b.HasKey(x => x.Id);
        b.Property(x => x.HotelUnitCode).HasMaxLength(40).IsRequired();
        b.Property(x => x.Description).HasMaxLength(2000).IsRequired();
        b.Property(x => x.Technician).HasMaxLength(160);
        b.Property(x => x.Resolution).HasMaxLength(2000);
        b.Property(x => x.Version).IsConcurrencyToken();
        b.HasIndex(x => new { x.HotelUnitCode, x.Status, x.DueDate });
        b.HasIndex(x => x.EquipmentId).IsUnique()
            .HasFilter("\"IsPreventive\" = TRUE AND \"Status\" IN (0, 1, 2)");
        b.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
    }
}
