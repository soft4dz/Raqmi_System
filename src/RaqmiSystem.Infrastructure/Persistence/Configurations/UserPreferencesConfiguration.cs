using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Infrastructure.Persistence.Configurations;

/// <summary>
/// Table <c>security.user_preferences</c> (« Mes préférences ») : une ligne par compte, la clé
/// primaire EST l'identifiant du compte. Les énumérations sont stockées en clair, comme partout
/// dans le dépôt ; une préférence nulle veut dire « le compte n'impose rien ».
///
/// L'unité par défaut n'est PAS une clé étrangère vers les unités : une unité désactivée ou une
/// affectation retirée ne doit ni bloquer l'administration ni effacer la préférence en silence.
/// Le service la remplace à la lecture par la première unité permise, et le dit.
/// </summary>
public sealed class UserPreferencesConfiguration : IEntityTypeConfiguration<UserPreferences>
{
    public void Configure(EntityTypeBuilder<UserPreferences> builder)
    {
        builder.ToTable("user_preferences", "security");

        builder.HasKey(preferences => preferences.UserId);

        builder.Property(preferences => preferences.UserId).HasColumnName("user_id");

        builder.Property(preferences => preferences.HomeScreenKey)
            .HasColumnName("home_screen_key")
            .HasMaxLength(UserPreferences.HomeScreenKeyMaxLength);

        builder.Property(preferences => preferences.DefaultUnitCode)
            .HasColumnName("default_unit_code")
            .HasMaxLength(UserPreferences.DefaultUnitCodeMaxLength);

        builder.Property(preferences => preferences.Appearance)
            .HasColumnName("appearance")
            .HasConversion<string>()
            .HasMaxLength(16);

        builder.Property(preferences => preferences.Density)
            .HasColumnName("density")
            .HasConversion<string>()
            .HasMaxLength(16);

        builder.Property(preferences => preferences.NumberFormat)
            .HasColumnName("number_format")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(preferences => preferences.MutedAlertKindCodes)
            .HasColumnName("muted_alert_kinds")
            .HasMaxLength(UserPreferences.MutedAlertKindsMaxLength)
            .IsRequired();

        builder.Property(preferences => preferences.CreatedAt).HasColumnName("created_at");
        builder.Property(preferences => preferences.UpdatedAt).HasColumnName("updated_at");

        builder.Ignore(preferences => preferences.MutedAlertKinds);

        builder.HasOne<User>()
            .WithOne()
            .HasForeignKey<UserPreferences>(preferences => preferences.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
