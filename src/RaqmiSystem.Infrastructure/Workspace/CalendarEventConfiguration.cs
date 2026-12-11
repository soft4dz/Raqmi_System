using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Workspace;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Workspace;

/// <summary>
/// Table <c>workspace.calendar_events</c> (module 1.11) : les événements personnels de « Mon
/// agenda ». Première table du schéma <c>workspace</c> : « Mon espace » n'en avait aucune.
///
/// Les règles qui ne regardent que la ligne sont reprises en base : une fin jamais avant le
/// début, un rappel borné, une journée entière qui dure. La durée maximale (trente et un jours)
/// reste au domaine : l'écrire en SQL portable entre PostgreSQL et SQLite n'apprendrait rien de
/// plus.
///
/// Les instants passent par <see cref="UtcInstant"/> : l'agenda se lit par intervalle, et le
/// fournisseur SQLite des tests refuse de comparer un DateTimeOffset.
///
/// Le compte est une clé étrangère SANS cascade : un compte se désactive, il ne se supprime pas.
/// </summary>
public sealed class CalendarEventConfiguration : IEntityTypeConfiguration<CalendarEvent>
{
    public void Configure(EntityTypeBuilder<CalendarEvent> builder)
    {
        builder.ToTable("calendar_events", "workspace", table =>
        {
            table.HasCheckConstraint(
                "ck_calendar_events_period",
                "ends_at >= starts_at");

            table.HasCheckConstraint(
                "ck_calendar_events_all_day",
                "NOT is_all_day OR ends_at > starts_at");

            table.HasCheckConstraint(
                "ck_calendar_events_reminder",
                $"reminder_minutes_before IS NULL OR (reminder_minutes_before >= 0 AND reminder_minutes_before <= {CalendarEvent.MaxReminderMinutes})");
        });

        builder.HasKey(calendarEvent => calendarEvent.Id);

        builder.Property(calendarEvent => calendarEvent.Id).HasColumnName("id");
        builder.Property(calendarEvent => calendarEvent.CreatedAt)
            .HasColumnName("created_at").HasConversion(UtcInstant.Converter);
        builder.Property(calendarEvent => calendarEvent.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(calendarEvent => calendarEvent.UpdatedAt)
            .HasColumnName("updated_at").HasConversion(UtcInstant.Converter);
        builder.Property(calendarEvent => calendarEvent.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(calendarEvent => calendarEvent.OwnerUserId).HasColumnName("owner_user_id");

        builder.Property(calendarEvent => calendarEvent.Title)
            .HasColumnName("title")
            .HasMaxLength(CalendarEvent.TitleMaxLength)
            .IsRequired();

        builder.Property(calendarEvent => calendarEvent.StartsAt)
            .HasColumnName("starts_at").HasConversion(UtcInstant.Converter);
        builder.Property(calendarEvent => calendarEvent.EndsAt)
            .HasColumnName("ends_at").HasConversion(UtcInstant.Converter);

        builder.Property(calendarEvent => calendarEvent.IsAllDay).HasColumnName("is_all_day");

        builder.Property(calendarEvent => calendarEvent.Location)
            .HasColumnName("location")
            .HasMaxLength(CalendarEvent.LocationMaxLength);

        builder.Property(calendarEvent => calendarEvent.Note)
            .HasColumnName("note")
            .HasMaxLength(CalendarEvent.NoteMaxLength);

        builder.Property(calendarEvent => calendarEvent.ReminderMinutesBefore).HasColumnName("reminder_minutes_before");

        builder.Ignore(calendarEvent => calendarEvent.ReminderAt);
        builder.Ignore(calendarEvent => calendarEvent.ReminderVisibleUntil);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(calendarEvent => calendarEvent.OwnerUserId)
            .HasConstraintName("fk_calendar_events_owner")
            .OnDelete(DeleteBehavior.Restrict);

        // La seule question posée à cette table : « mes événements entre telle et telle date ».
        builder.HasIndex(calendarEvent => new { calendarEvent.OwnerUserId, calendarEvent.StartsAt })
            .HasDatabaseName("ix_calendar_events_owner_starts_at");
    }
}
