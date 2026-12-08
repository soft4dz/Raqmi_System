using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.DataProtection;

public sealed class ProcessingActivityConfiguration : IEntityTypeConfiguration<ProcessingActivity>
{
    public void Configure(EntityTypeBuilder<ProcessingActivity> builder)
    {
        builder.ToTable(
            "processing_activities",
            "compliance",
            table => table.HasCheckConstraint(
                "ck_processing_activities_retention",
                "\"RetentionMonths\" BETWEEN 1 AND 600"));

        builder.HasKey(activity => activity.Id);
        builder.Property(activity => activity.Id).ValueGeneratedNever();

        builder.Property(activity => activity.Code).HasMaxLength(ProcessingActivity.CodeMaxLength).IsRequired();
        builder.Property(activity => activity.Name).HasMaxLength(ProcessingActivity.NameMaxLength).IsRequired();
        builder.Property(activity => activity.Purpose).HasMaxLength(ProcessingActivity.TextMaxLength).IsRequired();
        builder.Property(activity => activity.DataCategories).HasMaxLength(ProcessingActivity.TextMaxLength).IsRequired();
        builder.Property(activity => activity.Recipients).HasMaxLength(ProcessingActivity.TextMaxLength);
        builder.Property(activity => activity.Owner).HasMaxLength(160).IsRequired();
        builder.Property(activity => activity.HotelUnitCode).HasMaxLength(32);
        builder.Property(activity => activity.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(activity => activity.UpdatedBy).HasMaxLength(160);
        builder.Property(activity => activity.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(activity => activity.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.Property(activity => activity.LegalBasis).HasConversion<string>().HasMaxLength(30).IsRequired();

        builder.Ignore(activity => activity.RequiresConsent);

        builder.HasIndex(activity => activity.Code).IsUnique();
    }
}

public sealed class ConsentRecordConfiguration : IEntityTypeConfiguration<ConsentRecord>
{
    public void Configure(EntityTypeBuilder<ConsentRecord> builder)
    {
        builder.ToTable(
            "consent_records",
            "compliance",
            table => table.HasCheckConstraint(
                "ck_consent_records_withdrawal_after_grant",
                "\"WithdrawnOn\" IS NULL OR \"WithdrawnOn\" >= \"GivenOn\""));

        builder.HasKey(consent => consent.Id);
        builder.Property(consent => consent.Id).ValueGeneratedNever();

        builder.Property(consent => consent.ActivityCode).HasMaxLength(ProcessingActivity.CodeMaxLength).IsRequired();
        builder.Property(consent => consent.SubjectReference).HasMaxLength(ConsentRecord.SubjectMaxLength).IsRequired();
        builder.Property(consent => consent.SubjectName).HasMaxLength(ProcessingActivity.NameMaxLength).IsRequired();
        builder.Property(consent => consent.Channel).HasMaxLength(ConsentRecord.ChannelMaxLength).IsRequired();
        builder.Property(consent => consent.WithdrawalNote).HasMaxLength(ProcessingActivity.TextMaxLength);
        builder.Property(consent => consent.HotelUnitCode).HasMaxLength(32);
        builder.Property(consent => consent.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(consent => consent.UpdatedBy).HasMaxLength(160);
        builder.Property(consent => consent.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(consent => consent.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.Ignore(consent => consent.IsActive);

        builder.HasIndex(consent => consent.ActivityCode);

        // UN SEUL CONSENTEMENT EN COURS par personne et par traitement. Les consentements RETIRES
        // ne sont pas comptes par ce filtre : c'est voulu, une personne peut consentir a nouveau
        // apres s'etre retractee, et l'historique des deux doit rester lisible.
        builder.HasIndex(consent => new { consent.ActivityCode, consent.SubjectReference })
            .IsUnique()
            .HasFilter("\"WithdrawnOn\" IS NULL")
            .HasDatabaseName("ux_consent_records_active_subject");

        builder.HasOne<ProcessingActivity>()
            .WithMany()
            .HasForeignKey(consent => consent.ActivityCode)
            .HasPrincipalKey(activity => activity.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
