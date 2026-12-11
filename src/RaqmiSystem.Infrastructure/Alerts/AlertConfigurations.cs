using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Alerts;

/// <summary>
/// Table control.notifications : les faits signales a quelqu'un.
///
/// Schema « control », celui des anomalies, des instructions et des reclamations : une notification
/// est un registre de suivi interne, pas une donnee d'exploitation.
/// </summary>
public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications", "control");

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Id).ValueGeneratedNever();

        builder.Property(notification => notification.Recipient).HasMaxLength(160).IsRequired();
        builder.Property(notification => notification.Title)
            .HasMaxLength(Notification.TitleMaxLength).IsRequired();
        builder.Property(notification => notification.Body)
            .HasMaxLength(Notification.BodyMaxLength).IsRequired();
        builder.Property(notification => notification.SourceReference).HasMaxLength(40);
        builder.Property(notification => notification.HotelUnitCode).HasMaxLength(32);
        builder.Property(notification => notification.RaisedBy).HasMaxLength(160).IsRequired();
        builder.Property(notification => notification.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(notification => notification.UpdatedBy).HasMaxLength(160);

        builder.Property(notification => notification.Severity)
            .HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(notification => notification.SourceKind)
            .HasConversion<string>().HasMaxLength(24).IsRequired();

        builder.Property(notification => notification.RaisedAt).HasConversion(UtcInstant.Converter);
        builder.Property(notification => notification.ReadAt).HasConversion(UtcInstant.Converter);
        builder.Property(notification => notification.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(notification => notification.UpdatedAt).HasConversion(UtcInstant.Converter);

        // L'index de la seule question que pose la boite en s'ouvrant : « qu'est-ce que J'AI de
        // non lu ? ». Sans lui, chaque ouverture balaierait les notifications de tout le monde.
        builder.HasIndex(notification => new { notification.Recipient, notification.ReadAt })
            .HasDatabaseName("ix_notifications_recipient_read");
    }
}

/// <summary>
/// Table control.alert_dismissals : « cette alerte, je l'ai vue ».
/// </summary>
public sealed class AlertDismissalConfiguration : IEntityTypeConfiguration<AlertDismissal>
{
    public void Configure(EntityTypeBuilder<AlertDismissal> builder)
    {
        builder.ToTable("alert_dismissals", "control");

        builder.HasKey(dismissal => dismissal.Id);
        builder.Property(dismissal => dismissal.Id).ValueGeneratedNever();

        builder.Property(dismissal => dismissal.UserName).HasMaxLength(160).IsRequired();
        builder.Property(dismissal => dismissal.AlertKey)
            .HasMaxLength(AlertDismissal.KeyMaxLength).IsRequired();
        builder.Property(dismissal => dismissal.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(dismissal => dismissal.UpdatedBy).HasMaxLength(160);

        builder.Property(dismissal => dismissal.DismissedAt).HasConversion(UtcInstant.Converter);
        builder.Property(dismissal => dismissal.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(dismissal => dismissal.UpdatedAt).HasConversion(UtcInstant.Converter);

        // UN SEUL ECARTEMENT PAR PERSONNE ET PAR ALERTE. Deux lignes rendraient le report
        // indeterminé : la boite appliquerait celui que la base rend en premier, c'est-a-dire le
        // hasard.
        builder.HasIndex(dismissal => new { dismissal.UserName, dismissal.AlertKey })
            .HasDatabaseName("ux_alert_dismissals_user_key").IsUnique();
    }
}

/// <summary>
/// Table control.alert_preferences : le delai de prevenance par nature de source.
/// </summary>
public sealed class AlertPreferenceConfiguration : IEntityTypeConfiguration<AlertPreference>
{
    public void Configure(EntityTypeBuilder<AlertPreference> builder)
    {
        builder.ToTable("alert_preferences", "control", table =>
            table.HasCheckConstraint(
                "ck_alert_preferences_lead_days",
                $"lead_days >= 0 AND lead_days <= {AlertPreference.MaxLeadDays}"));

        builder.HasKey(preference => preference.Id);
        builder.Property(preference => preference.Id).ValueGeneratedNever();

        builder.Property(preference => preference.SourceKind)
            .HasColumnName("source_kind").HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(preference => preference.IsEnabled).HasColumnName("is_enabled").IsRequired();
        builder.Property(preference => preference.LeadDays).HasColumnName("lead_days").IsRequired();

        builder.Property(preference => preference.CreatedAt)
            .HasColumnName("created_at").HasConversion(UtcInstant.Converter);
        builder.Property(preference => preference.CreatedBy)
            .HasColumnName("created_by").HasMaxLength(160).IsRequired();
        builder.Property(preference => preference.UpdatedAt)
            .HasColumnName("updated_at").HasConversion(UtcInstant.Converter);
        builder.Property(preference => preference.UpdatedBy)
            .HasColumnName("updated_by").HasMaxLength(160);
        builder.Property(preference => preference.Id).HasColumnName("id");

        // Un reglage par nature, et un seul : deux lignes pour « contrats fournisseurs » donneraient
        // deux delais de prevenance, dont un seul serait applique.
        builder.HasIndex(preference => preference.SourceKind)
            .HasDatabaseName("ux_alert_preferences_source_kind").IsUnique();
    }
}
