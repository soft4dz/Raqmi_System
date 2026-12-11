using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Infrastructure.Persistence.Configurations;

/// <summary>
/// Table <c>security.user_favorites</c> (« Mes favoris ») : une ligne par couple compte-écran, et
/// c'est la clé primaire elle-même qui interdit d'épingler deux fois le même écran.
///
/// La position n'est PAS unique : réordonner la liste réécrit plusieurs positions dans la même
/// transaction, et une contrainte d'unicité vérifiée ligne à ligne refuserait l'échange de deux
/// favoris. Le service, seul à écrire, numérote toujours de 0 à n-1.
///
/// L'identifiant d'écran n'est pas une clé étrangère : l'arbre fonctionnel vit dans le code, pas en
/// base. Un écran disparu d'une version à l'autre reste en base comme un favori masqué.
/// </summary>
public sealed class UserFavoriteConfiguration : IEntityTypeConfiguration<UserFavorite>
{
    public void Configure(EntityTypeBuilder<UserFavorite> builder)
    {
        builder.ToTable("user_favorites", "security");

        builder.HasKey(favorite => new { favorite.UserId, favorite.ScreenId });

        builder.Property(favorite => favorite.UserId).HasColumnName("user_id");

        builder.Property(favorite => favorite.ScreenId)
            .HasColumnName("screen_id")
            .HasMaxLength(UserFavorite.ScreenIdMaxLength)
            .IsRequired();

        builder.Property(favorite => favorite.Position).HasColumnName("position");

        builder.Property(favorite => favorite.CreatedAt).HasColumnName("created_at");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(favorite => favorite.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
