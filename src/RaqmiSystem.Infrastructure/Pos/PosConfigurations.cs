using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Pos;

namespace RaqmiSystem.Infrastructure.Pos;

/// <summary>
/// Conversion des instants du module.
///
/// POURQUOI ELLE EXISTE. PostgreSQL stocke un <c>DateTimeOffset</c> nativement en
/// <c>timestamptz</c>, mais le fournisseur SQLite - celui sur lequel tourne l'essentiel de la
/// suite de tests - REFUSE de trier sur ce type. Sans conversion, lister les tickets par date
/// d'ouverture leve <c>NotSupportedException</c> en test alors que la meme requete fonctionne en
/// production : le defaut ne serait vu qu'apres la mise en service.
///
/// La conversion ramene l'instant a son UTC et le relit en UTC. Elle ne change RIEN au stockage
/// PostgreSQL (la colonne reste <c>timestamp with time zone</c>) et rien a la semantique : le
/// module n'a jamais eu besoin de l'offset d'origine, seulement de l'instant.
/// </summary>
internal static class PosInstant
{
    public static readonly ValueConverter<DateTimeOffset, DateTime> Converter = new(
        value => value.UtcDateTime,
        value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)));
}

public sealed class PosOutletConfiguration : IEntityTypeConfiguration<PosOutlet>
{
    public void Configure(EntityTypeBuilder<PosOutlet> builder)
    {
        builder.ToTable("pos_outlets", "pos");
        builder.HasKey(outlet => outlet.Id);

        // ValueGeneratedNever est PORTANT, pas decoratif : chaque entite du module s'attribue son
        // propre Id, et un enfant ajoute a un ticket deja persiste serait sinon decouvert par la
        // detection de changements avec sa cle DEJA renseignee - ce qu'EF lit comme "cette ligne
        // existe", en emettant un UPDATE contre une ligne jamais inseree. Meme raisonnement, et
        // meme convention, que JournalEntryLineConfiguration. Aucun impact de schema.
        builder.Property(outlet => outlet.Id).ValueGeneratedNever();

        builder.Property(outlet => outlet.Name).HasMaxLength(PosOutlet.NameMaxLength).IsRequired();
        builder.Property(outlet => outlet.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(outlet => outlet.WarehouseCode).HasMaxLength(40);

        builder.HasIndex(outlet => new { outlet.HotelUnitCode, outlet.Name }).IsUnique();

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasForeignKey(outlet => outlet.HotelUnitCode)
            .HasPrincipalKey(unit => unit.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PosTableConfiguration : IEntityTypeConfiguration<PosTable>
{
    public void Configure(EntityTypeBuilder<PosTable> builder)
    {
        builder.ToTable(
            "pos_tables",
            "pos",
            table => table.HasCheckConstraint("ck_pos_tables_number_positive", "\"Number\" > 0"));

        builder.HasKey(table => table.Id);
        builder.Property(table => table.Id).ValueGeneratedNever();

        builder.Property(table => table.Label).HasMaxLength(PosTable.LabelMaxLength).IsRequired();

        // Le numero est l'identite METIER de la table : il est saisi par le serveur, il figure sur
        // le ticket, et deux tables 12 dans la meme salle rendraient tout rapprochement impossible.
        builder.HasIndex(table => new { table.OutletId, table.Number }).IsUnique();

        builder.HasOne<PosOutlet>()
            .WithMany()
            .HasForeignKey(table => table.OutletId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PosProductConfiguration : IEntityTypeConfiguration<PosProduct>
{
    public void Configure(EntityTypeBuilder<PosProduct> builder)
    {
        builder.ToTable("pos_products", "pos");
        builder.HasKey(product => product.Id);
        builder.Property(product => product.Id).ValueGeneratedNever();

        builder.Property(product => product.Name).HasMaxLength(PosProduct.NameMaxLength).IsRequired();
        builder.Property(product => product.Price).HasPrecision(18, 2);
        builder.Property(product => product.VatRate).HasPrecision(5, 2);
        builder.Property(product => product.ArticleCode).HasMaxLength(40);

        builder.Property(product => product.Station)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(product => new { product.OutletId, product.Name }).IsUnique();
        builder.HasIndex(product => product.ArticleCode);

        builder.HasOne<PosOutlet>()
            .WithMany()
            .HasForeignKey(product => product.OutletId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PosOrderConfiguration : IEntityTypeConfiguration<PosOrder>
{
    public void Configure(EntityTypeBuilder<PosOrder> builder)
    {
        builder.ToTable("pos_orders", "pos");
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();

        builder.Property(order => order.TicketNumber).HasMaxLength(PosOrder.TicketNumberMaxLength).IsRequired();
        builder.Property(order => order.CancellationReason).HasMaxLength(PosOrder.CancellationReasonMaxLength);
        builder.Property(order => order.Version).IsConcurrencyToken();

        builder.Property(order => order.CreatedAt).HasConversion(PosInstant.Converter);
        builder.Property(order => order.ServedAt).HasConversion(PosInstant.Converter);
        builder.Property(order => order.SettledAt).HasConversion(PosInstant.Converter);
        builder.Property(order => order.CancelledAt).HasConversion(PosInstant.Converter);

        builder.Property(order => order.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        // Totaux derives des lignes : ils ne sont jamais stockes, pour qu'aucune colonne ne puisse
        // se desynchroniser des lignes qu'elle resume.
        builder.Ignore(order => order.Total);
        builder.Ignore(order => order.AmountPaid);
        builder.Ignore(order => order.Balance);
        builder.Ignore(order => order.IsClosed);

        builder.HasMany(order => order.Lines)
            .WithOne()
            .HasForeignKey(line => line.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(order => order.Payments)
            .WithOne()
            .HasForeignKey(payment => payment.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(order => order.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(order => order.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(order => order.OutletId);
        builder.HasIndex(order => new { order.OutletId, order.BusinessDate });

        // Le numero de ticket est la reference que le module donne a la tresorerie, au stock et au
        // folio : deux tickets homonymes rendraient ces trois rapprochements ambigus.
        builder.HasIndex(order => new { order.OutletId, order.TicketNumber }).IsUnique();

        // UNE SEULE ADDITION VIVANTE PAR TABLE, garantie par la base et non par une lecture
        // prealable : deux serveurs qui ouvrent la meme table au meme instant liraient tous deux
        // "libre". Filtre sur les etats vivants ; le comptoir (0) en est exclu, plusieurs ventes
        // simultanees y sont normales.
        builder.HasIndex(order => new { order.OutletId, order.TableNumber })
            .IsUnique()
            .HasFilter("\"TableNumber\" > 0 AND \"Status\" IN ('Open', 'Served')")
            .HasDatabaseName("ux_pos_orders_outlet_live_table");
    }
}

public sealed class PosOrderLineConfiguration : IEntityTypeConfiguration<PosOrderLine>
{
    public void Configure(EntityTypeBuilder<PosOrderLine> builder)
    {
        builder.ToTable(
            "pos_order_lines",
            "pos",
            table => table.HasCheckConstraint("ck_pos_order_lines_quantity_positive", "\"Quantity\" > 0"));

        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();

        builder.Property(line => line.Name).HasMaxLength(PosProduct.NameMaxLength).IsRequired();
        builder.Property(line => line.UnitPrice).HasPrecision(18, 2);
        builder.Property(line => line.VatRate).HasPrecision(5, 2);
        builder.Property(line => line.ArticleCode).HasMaxLength(40);
        builder.Property(line => line.Notes).HasMaxLength(PosOrderLine.NotesMaxLength);

        builder.Property(line => line.Station)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(line => line.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Ignore(line => line.LineTotal);

        builder.HasIndex(line => line.OrderId);

        builder.HasOne<PosProduct>()
            .WithMany()
            .HasForeignKey(line => line.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PosPaymentConfiguration : IEntityTypeConfiguration<PosPayment>
{
    public void Configure(EntityTypeBuilder<PosPayment> builder)
    {
        builder.ToTable(
            "pos_payments",
            "pos",
            table => table.HasCheckConstraint("ck_pos_payments_amount_positive", "\"Amount\" > 0"));

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();

        builder.Property(payment => payment.Amount).HasPrecision(18, 2);
        builder.Property(payment => payment.RecordedAt).HasConversion(PosInstant.Converter);
        builder.Property(payment => payment.RecordedBy).HasMaxLength(160).IsRequired();
        builder.Property(payment => payment.FolioSourceReference).HasMaxLength(PosPayment.ReferenceMaxLength);

        builder.Property(payment => payment.Kind)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(payment => payment.OrderId);
        builder.HasIndex(payment => payment.SessionId);

        builder.HasOne<PosCashSession>()
            .WithMany()
            .HasForeignKey(payment => payment.SessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PosCashSessionConfiguration : IEntityTypeConfiguration<PosCashSession>
{
    public void Configure(EntityTypeBuilder<PosCashSession> builder)
    {
        builder.ToTable(
            "pos_cash_sessions",
            "pos",
            table => table.HasCheckConstraint("ck_pos_cash_sessions_float_non_negative", "\"OpeningFloat\" >= 0"));

        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();

        builder.Property(session => session.OpeningFloat).HasPrecision(18, 2);
        builder.Property(session => session.OpenedAt).HasConversion(PosInstant.Converter);
        builder.Property(session => session.ClosedAt).HasConversion(PosInstant.Converter);
        builder.Property(session => session.CashCollected).HasPrecision(18, 2);
        builder.Property(session => session.CardCollected).HasPrecision(18, 2);
        builder.Property(session => session.CountedCash).HasPrecision(18, 2);
        builder.Property(session => session.Variance).HasPrecision(18, 2);
        builder.Property(session => session.OpenedBy).HasMaxLength(PosCashSession.ActorMaxLength).IsRequired();
        builder.Property(session => session.ClosedBy).HasMaxLength(PosCashSession.ActorMaxLength);
        builder.Property(session => session.ClosingNotes).HasMaxLength(PosCashSession.ClosingNotesMaxLength);

        builder.Property(session => session.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Ignore(session => session.ExpectedCash);
        builder.Ignore(session => session.IsOpen);

        // UNE SEULE CAISSE OUVERTE A LA FOIS PAR POINT DE VENTE. C'est la garantie de base du
        // controle de caisse : deux sessions ouvertes en parallele repartiraient les encaissements
        // entre elles au hasard des requetes, et aucun des deux Z ne voudrait plus rien dire.
        builder.HasIndex(session => session.OutletId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Open'")
            .HasDatabaseName("ux_pos_cash_sessions_open_outlet");

        builder.HasIndex(session => new { session.OutletId, session.BusinessDate });

        builder.HasOne<PosOutlet>()
            .WithMany()
            .HasForeignKey(session => session.OutletId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PosTicketSequenceConfiguration : IEntityTypeConfiguration<PosTicketSequence>
{
    public void Configure(EntityTypeBuilder<PosTicketSequence> builder)
    {
        builder.ToTable(
            "pos_ticket_sequences",
            "pos",
            table => table.HasCheckConstraint("ck_pos_ticket_sequences_non_negative", "\"LastNumber\" >= 0"));

        builder.HasKey(sequence => sequence.Id);
        builder.Property(sequence => sequence.Id).ValueGeneratedNever();

        // Jeton de concurrence : deux ouvertures simultanees ne peuvent pas allouer le meme
        // numero, la seconde echoue au commit et rejoue. Meme mecanique que JournalSequence.
        builder.Property(sequence => sequence.LastNumber).IsConcurrencyToken();

        builder.HasIndex(sequence => new { sequence.OutletId, sequence.BusinessDate }).IsUnique();

        builder.HasOne<PosOutlet>()
            .WithMany()
            .HasForeignKey(sequence => sequence.OutletId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
