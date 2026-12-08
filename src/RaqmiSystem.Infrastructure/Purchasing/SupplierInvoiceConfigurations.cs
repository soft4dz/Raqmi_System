using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Purchasing;

public sealed class SupplierInvoiceConfiguration : IEntityTypeConfiguration<SupplierInvoice>
{
    public void Configure(EntityTypeBuilder<SupplierInvoice> builder)
    {
        builder.ToTable("supplier_invoices", "purchasing");

        builder.HasKey(invoice => invoice.Id);
        builder.Property(invoice => invoice.Id).ValueGeneratedNever();

        builder.Property(invoice => invoice.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(invoice => invoice.Reference)
            .HasMaxLength(SupplierInvoice.ReferenceMaxLength).IsRequired();
        builder.Property(invoice => invoice.SupplierCode).HasMaxLength(40).IsRequired();
        builder.Property(invoice => invoice.SupplierNumber)
            .HasMaxLength(SupplierInvoice.SupplierNumberMaxLength).IsRequired();

        builder.Property(invoice => invoice.VarianceJustification).HasMaxLength(SupplierInvoice.NoteMaxLength);
        builder.Property(invoice => invoice.ClosureReason).HasMaxLength(SupplierInvoice.NoteMaxLength);

        builder.Property(invoice => invoice.ReceivedBy).HasMaxLength(160).IsRequired();
        builder.Property(invoice => invoice.ApprovedBy).HasMaxLength(160);
        builder.Property(invoice => invoice.ClosedBy).HasMaxLength(160);
        builder.Property(invoice => invoice.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(invoice => invoice.UpdatedBy).HasMaxLength(160);

        builder.Property(invoice => invoice.ReceivedAt).HasConversion(UtcInstant.Converter);
        builder.Property(invoice => invoice.ApprovedAt).HasConversion(UtcInstant.Converter);
        builder.Property(invoice => invoice.ClosedAt).HasConversion(UtcInstant.Converter);
        builder.Property(invoice => invoice.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(invoice => invoice.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.Property(invoice => invoice.DeclaredTotalExclVat).HasPrecision(18, 2);
        builder.Property(invoice => invoice.DeclaredVatAmount).HasPrecision(18, 2);

        builder.Property(invoice => invoice.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(invoice => invoice.Reference).IsUnique();

        // LA GARDE ANTI-DOUBLON, ET C'EST LA PLUS IMPORTANTE DU MODULE. Payer deux fois la meme
        // facture ne se voit pas le jour meme ; l'index l'empeche a l'instant de l'ecriture, y
        // compris entre deux postes qui saisissent en meme temps.
        //
        // FILTRE SUR LES VIVANTES : une facture annulee libere son numero, sinon une faute de
        // frappe interdirait a jamais de saisir la vraie facture du fournisseur.
        builder.HasIndex(invoice => new { invoice.SupplierCode, invoice.SupplierNumber },
                "ux_supplier_invoices_live_number")
            .IsUnique()
            .HasFilter("\"Status\" <> 'Annulee'");

        builder.HasIndex(invoice => new { invoice.Status, invoice.DueDate });
        builder.HasIndex(invoice => invoice.PurchaseOrderId);
        builder.HasIndex(invoice => invoice.HotelUnitCode);
    }
}

public sealed class SupplierInvoiceLineConfiguration : IEntityTypeConfiguration<SupplierInvoiceLine>
{
    public void Configure(EntityTypeBuilder<SupplierInvoiceLine> builder)
    {
        builder.ToTable("supplier_invoice_lines", "purchasing");

        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.Designation)
            .HasMaxLength(SupplierInvoiceLine.DesignationMaxLength).IsRequired();

        builder.Property(line => line.Quantity).HasPrecision(18, 3);
        builder.Property(line => line.UnitPrice).HasPrecision(18, 2);
        builder.Property(line => line.VatRate).HasPrecision(5, 2);
        builder.Property(line => line.LineTotalExclVat).HasPrecision(18, 2);
        builder.Property(line => line.VatAmount).HasPrecision(18, 2);

        // CASCADE ICI, contrairement au fournisseur : une ligne n'existe que par sa facture, elle
        // n'a aucun sens sans elle. Une correction d'en-tete remplace d'ailleurs toutes les lignes.
        builder.HasOne<SupplierInvoice>()
            .WithMany()
            .HasForeignKey(line => line.SupplierInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        // RESTRICT vers la ligne de commande : le rattachement est la preuve du rapprochement.
        // Le perdre transformerait retroactivement une ligne rapprochee en ligne hors commande.
        builder.HasOne<PurchaseOrderLine>()
            .WithMany()
            .HasForeignKey(line => line.PurchaseOrderLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(line => line.SupplierInvoiceId);

        // C'EST L'INDEX DU RAPPROCHEMENT CUMULATIF : « qu'a-t-on deja facture sur cette ligne de
        // commande, toutes factures confondues ? » se lit par la, a chaque affichage.
        builder.HasIndex(line => line.PurchaseOrderLineId);
    }
}
