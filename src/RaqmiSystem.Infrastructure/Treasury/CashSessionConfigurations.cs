using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Infrastructure.Treasury;

/// <summary>Caisses (postes d'encaissement) : finance.cash_registers (P1-13).</summary>
public sealed class CashRegisterConfiguration : IEntityTypeConfiguration<CashRegister>
{
    public void Configure(EntityTypeBuilder<CashRegister> builder)
    {
        builder.ToTable("cash_registers", "finance", table =>
        {
            table.HasCheckConstraint("ck_cash_registers_threshold", "variance_threshold >= 0");
        });

        builder.HasKey(register => register.Id);

        builder.Property(register => register.Id).HasColumnName("id");
        builder.Property(register => register.CreatedAt).HasColumnName("created_at");
        builder.Property(register => register.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(register => register.UpdatedAt).HasColumnName("updated_at");
        builder.Property(register => register.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(register => register.HotelUnitCode)
            .HasColumnName("hotel_unit_code")
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(register => register.Code)
            .HasColumnName("code")
            .HasMaxLength(CashRegister.CodeMaxLength)
            .IsRequired();

        builder.Property(register => register.Label)
            .HasColumnName("label")
            .HasMaxLength(CashRegister.LabelMaxLength)
            .IsRequired();

        builder.Property(register => register.VarianceThreshold)
            .HasColumnName("variance_threshold")
            .HasPrecision(18, 2);

        builder.Property(register => register.IsActive).HasColumnName("is_active");

        // Un code de caisse est unique DANS son unite : « RECEPTION » existe dans chaque hotel.
        builder.HasIndex(register => new { register.HotelUnitCode, register.Code })
            .IsUnique()
            .HasDatabaseName("ux_cash_registers_unit_code");

        builder.HasOne<HotelUnit>()
            .WithMany()
            .HasPrincipalKey(unit => unit.Code)
            .HasForeignKey(register => register.HotelUnitCode)
            .HasConstraintName("fk_cash_registers_hotel_unit")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Sessions de caisse : finance.cash_sessions (P1-13).</summary>
public sealed class CashSessionConfiguration : IEntityTypeConfiguration<CashSession>
{
    public void Configure(EntityTypeBuilder<CashSession> builder)
    {
        builder.ToTable("cash_sessions", "finance", table =>
        {
            table.HasCheckConstraint("ck_cash_sessions_float", "opening_float >= 0");
            table.HasCheckConstraint("ck_cash_sessions_status", "status IN ('Open', 'Closed', 'Validated')");

            // Une session close porte toujours sa cloture ; une session validee, son valideur.
            table.HasCheckConstraint(
                "ck_cash_sessions_closed",
                "status = 'Open' OR (closed_at IS NOT NULL AND closed_by IS NOT NULL AND total_variance IS NOT NULL AND variance_threshold IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_cash_sessions_validated",
                "status <> 'Validated' OR (validated_at IS NOT NULL AND validated_by IS NOT NULL)");

            // Separation des taches, tenue aussi par la base : le caissier ne valide pas sa caisse.
            table.HasCheckConstraint(
                "ck_cash_sessions_validator",
                "validated_by IS NULL OR lower(validated_by) <> lower(cashier_user_name)");
        });

        builder.HasKey(session => session.Id);

        builder.Property(session => session.Id).HasColumnName("id");
        builder.Property(session => session.CreatedAt).HasColumnName("created_at");
        builder.Property(session => session.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(session => session.UpdatedAt).HasColumnName("updated_at");
        builder.Property(session => session.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(session => session.CashRegisterId).HasColumnName("cash_register_id");

        builder.Property(session => session.HotelUnitCode)
            .HasColumnName("hotel_unit_code")
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(session => session.CashierUserName)
            .HasColumnName("cashier_user_name")
            .HasMaxLength(CashSession.ActorMaxLength)
            .IsRequired();

        builder.Property(session => session.BusinessDate).HasColumnName("business_date");

        builder.Property(session => session.OpeningFloat)
            .HasColumnName("opening_float")
            .HasPrecision(18, 2);

        builder.Property(session => session.OpenedAt).HasColumnName("opened_at");

        builder.Property(session => session.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(session => session.ClosedAt).HasColumnName("closed_at");
        builder.Property(session => session.ClosedBy).HasColumnName("closed_by").HasMaxLength(CashSession.ActorMaxLength);

        builder.Property(session => session.VarianceThreshold)
            .HasColumnName("variance_threshold")
            .HasPrecision(18, 2);

        builder.Property(session => session.TotalVariance)
            .HasColumnName("total_variance")
            .HasPrecision(18, 2);

        builder.Property(session => session.Justification)
            .HasColumnName("justification")
            .HasMaxLength(CashSession.JustificationMaxLength);

        builder.Property(session => session.ValidatedAt).HasColumnName("validated_at");
        builder.Property(session => session.ValidatedBy).HasColumnName("validated_by").HasMaxLength(CashSession.ActorMaxLength);

        builder.Property(session => session.ValidationNotes)
            .HasColumnName("validation_notes")
            .HasMaxLength(CashSession.NotesMaxLength);

        // Jeton de concurrence portable (SQLite comme PostgreSQL) : un encaissement rattache et
        // une cloture simultanes ne peuvent pas aboutir tous les deux.
        builder.Property(session => session.Version)
            .HasColumnName("version")
            .IsConcurrencyToken();

        builder.Ignore(session => session.IsOpen);

        // UNE SEULE SESSION OUVERTE PAR CAISSE, et UNE SEULE PAR CAISSIER. Ce sont les deux
        // garanties de base du controle : deux sessions sur le meme tiroir se partageraient les
        // encaissements au hasard des requetes, et un caissier tenant deux caisses ne saurait
        // plus dans laquelle il encaisse. Tenues par la base, pas seulement par le service : deux
        // ouvertures simultanees se heurtent ici, la seconde recoit un 409.
        builder.HasIndex(session => session.CashRegisterId)
            .IsUnique()
            .HasFilter("status = 'Open'")
            .HasDatabaseName("ux_cash_sessions_open_register");

        builder.HasIndex(session => session.CashierUserName)
            .IsUnique()
            .HasFilter("status = 'Open'")
            .HasDatabaseName("ux_cash_sessions_open_cashier");

        builder.HasIndex(session => new { session.HotelUnitCode, session.BusinessDate })
            .HasDatabaseName("ix_cash_sessions_unit_business_date");

        builder.HasOne<CashRegister>()
            .WithMany()
            .HasForeignKey(session => session.CashRegisterId)
            .HasConstraintName("fk_cash_sessions_register")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Lignes de comptage d'une cloture : finance.cash_session_counts (P1-13).</summary>
public sealed class CashSessionCountConfiguration : IEntityTypeConfiguration<CashSessionCount>
{
    public void Configure(EntityTypeBuilder<CashSessionCount> builder)
    {
        builder.ToTable("cash_session_counts", "finance", table =>
        {
            table.HasCheckConstraint(
                "ck_cash_session_counts_method",
                "method IN ('Cash', 'Card', 'Cheque', 'BankTransfer')");
            table.HasCheckConstraint(
                "ck_cash_session_counts_amounts",
                "collected >= 0 AND expected >= 0 AND counted >= 0");
            table.HasCheckConstraint(
                "ck_cash_session_counts_variance",
                "variance = counted - expected");
        });

        builder.HasKey(count => count.Id);

        builder.Property(count => count.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(count => count.CashSessionId).HasColumnName("cash_session_id");

        builder.Property(count => count.Method)
            .HasColumnName("method")
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(count => count.Collected).HasColumnName("collected").HasPrecision(18, 2);
        builder.Property(count => count.Expected).HasColumnName("expected").HasPrecision(18, 2);
        builder.Property(count => count.Counted).HasColumnName("counted").HasPrecision(18, 2);
        builder.Property(count => count.Variance).HasColumnName("variance").HasPrecision(18, 2);

        builder.HasIndex(count => new { count.CashSessionId, count.Method })
            .IsUnique()
            .HasDatabaseName("ux_cash_session_counts_session_method");

        builder.HasOne<CashSession>()
            .WithMany()
            .HasForeignKey(count => count.CashSessionId)
            .HasConstraintName("fk_cash_session_counts_session")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
