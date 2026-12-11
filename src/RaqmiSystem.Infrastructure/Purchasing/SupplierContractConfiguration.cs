using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Purchasing;

public sealed class SupplierContractConfiguration : IEntityTypeConfiguration<SupplierContract>
{
    public void Configure(EntityTypeBuilder<SupplierContract> builder)
    {
        builder.ToTable("supplier_contracts", "purchasing");

        builder.HasKey(contract => contract.Id);
        builder.Property(contract => contract.Id).ValueGeneratedNever();

        builder.Property(contract => contract.Reference).HasMaxLength(SupplierContract.ReferenceMaxLength).IsRequired();
        builder.Property(contract => contract.Subject).HasMaxLength(SupplierContract.SubjectMaxLength).IsRequired();
        builder.Property(contract => contract.HotelUnitCode).HasMaxLength(32);
        builder.Property(contract => contract.Note).HasMaxLength(SupplierContract.NoteMaxLength);
        builder.Property(contract => contract.ClosureReason).HasMaxLength(SupplierContract.NoteMaxLength);
        builder.Property(contract => contract.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(contract => contract.UpdatedBy).HasMaxLength(160);

        builder.Property(contract => contract.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(contract => contract.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.Property(contract => contract.AnnualAmount).HasPrecision(18, 2);

        builder.Property(contract => contract.Renewal).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(contract => contract.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(contract => contract.Reference).IsUnique();
        builder.HasIndex(contract => new { contract.Status, contract.EndDate });
        builder.HasIndex(contract => contract.SupplierId);

        // RESTRICT et non CASCADE : supprimer un fournisseur ne doit pas emporter silencieusement
        // ses contrats. Un contrat est un engagement - il se termine ou se resilie, il ne
        // disparait pas parce qu'on a nettoye un referentiel.
        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(contract => contract.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
