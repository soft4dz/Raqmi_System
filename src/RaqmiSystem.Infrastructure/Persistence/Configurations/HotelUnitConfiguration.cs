using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Infrastructure.Persistence.Configurations;

public sealed class HotelUnitConfiguration : IEntityTypeConfiguration<HotelUnit>
{
    public void Configure(EntityTypeBuilder<HotelUnit> builder)
    {
        builder.ToTable("hotel_units", "organization", table =>
        {
            table.HasCheckConstraint(
                "ck_hotel_units_display_order_non_negative",
                "display_order >= 0");

            // Les deux listes recopient les énumérations du domaine : la base refuse ce que le
            // code ne connaît pas, et un type ajouté au C# sans l'être ici se voit au premier test.
            table.HasCheckConstraint(
                "ck_hotel_units_unit_type",
                "unit_type IN ('Hotel', 'Residence', 'BeachClub', 'Marina', 'Restaurant', 'Shop', "
                + "'Office', 'Warehouse', 'School', 'Clinic', 'Other')");

            table.HasCheckConstraint(
                "ck_hotel_units_sector",
                "sector IN ('Hospitality', 'Retail', 'Services', 'Manufacturing', 'Education', 'Health', 'Other')");
        });

        builder.HasKey(unit => unit.Id);

        builder.Property(unit => unit.Id).HasColumnName("id");
        builder.Property(unit => unit.CreatedAt).HasColumnName("created_at");
        builder.Property(unit => unit.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(unit => unit.UpdatedAt).HasColumnName("updated_at");
        builder.Property(unit => unit.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(unit => unit.Code)
            .HasColumnName("code")
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(unit => unit.Name)
            .HasColumnName("name")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(unit => unit.UnitType)
            .HasColumnName("unit_type")
            .HasConversion<string>()
            .HasMaxLength(40)
            .IsRequired();

        // Non nulle, avec une valeur par défaut en base : la migration qui ajoute la colonne
        // remplit les unités existantes - toutes hôtelières - sans script de reprise.
        builder.Property(unit => unit.Sector)
            .HasColumnName("sector")
            .HasConversion<string>()
            .HasMaxLength(40)
            .HasDefaultValue(BusinessSector.Hospitality)
            .IsRequired();

        builder.Property(unit => unit.DisplayOrder)
            .HasColumnName("display_order");

        // Nul = préfixe dérivé du code (HotelUnit.EffectiveDocumentPrefix). Deux établissements ne
        // choisissent pas le même préfixe : leurs numéros de pièces se confondraient.
        builder.Property(unit => unit.DocumentPrefix)
            .HasColumnName("document_prefix")
            .HasMaxLength(HotelUnit.DocumentPrefixMaxLength);

        builder.Ignore(unit => unit.EffectiveDocumentPrefix);

        builder.HasIndex(unit => unit.DocumentPrefix)
            .IsUnique()
            .HasFilter("document_prefix IS NOT NULL")
            .HasDatabaseName("ux_hotel_units_document_prefix");

        builder.Property(unit => unit.IsActive)
            .HasColumnName("is_active");

        // No separate unique index on Code here: DailyRevenueConfiguration's
        // HasPrincipalKey(unit => unit.Code) already forces EF to create an alternate-key
        // unique constraint on this column (AK_hotel_units_code). Adding another explicit
        // HasIndex(...).IsUnique() would just duplicate that enforcement and its
        // index-maintenance cost on every insert/update.
        builder.HasIndex(unit => unit.DisplayOrder);
    }
}
