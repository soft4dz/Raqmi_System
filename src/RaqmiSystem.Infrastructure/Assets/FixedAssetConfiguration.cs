using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Assets;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Assets;

public sealed class FixedAssetConfiguration : IEntityTypeConfiguration<FixedAsset>
{
    public void Configure(EntityTypeBuilder<FixedAsset> builder)
    {
        builder.ToTable("fixed_assets", "assets");

        builder.HasKey(asset => asset.Id);
        builder.Property(asset => asset.Id).ValueGeneratedNever();

        builder.Property(asset => asset.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(asset => asset.Code).HasMaxLength(FixedAsset.CodeMaxLength).IsRequired();
        builder.Property(asset => asset.Label).HasMaxLength(FixedAsset.LabelMaxLength).IsRequired();
        builder.Property(asset => asset.Category).HasMaxLength(80).IsRequired();
        builder.Property(asset => asset.Note).HasMaxLength(FixedAsset.NoteMaxLength);
        builder.Property(asset => asset.DisposalReason).HasMaxLength(FixedAsset.NoteMaxLength);
        builder.Property(asset => asset.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(asset => asset.UpdatedBy).HasMaxLength(160);

        builder.Property(asset => asset.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(asset => asset.UpdatedAt).HasConversion(UtcInstant.Converter);

        // Deux decimales, comme partout ailleurs dans le produit : une valeur d'acquisition est un
        // montant, pas un flottant.
        builder.Property(asset => asset.AcquisitionValue).HasPrecision(18, 2);
        builder.Property(asset => asset.DisposalProceeds).HasPrecision(18, 2);

        builder.Property(asset => asset.Method).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(asset => asset.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        // Le code identifie le bien DANS son unite : deux hotels du groupe peuvent tous deux
        // numeroter leur premier vehicule « VEH-001 » sans se marcher dessus.
        builder.HasIndex(asset => new { asset.HotelUnitCode, asset.Code }).IsUnique();
        builder.HasIndex(asset => new { asset.HotelUnitCode, asset.Status });

        // AUCUNE colonne d'amortissement n'est stockee - ni annuite, ni cumul, ni valeur nette.
        // Le plan est derive de la valeur, de la duree, de la mise en service et de la date de
        // sortie ; l'ecrire creerait une seconde verite qui divergerait a la premiere correction.
    }
}
