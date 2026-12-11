using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Infrastructure.Approvals;

/// <summary>
/// Table <c>approvals.approval_delegations</c> (« Mes délégations », module 1.9).
///
/// Les règles qui ne dépendent que de la ligne sont reprises en base, pour qu'aucun chemin -
/// script, import, correction à la main - ne fasse exister une délégation que le domaine
/// refuserait : délégant et délégataire distincts, période dans l'ordre, rôle de validation
/// connu. La durée maximale reste au domaine : c'est une règle de gestion qui pourra bouger, et
/// une contrainte figerait le chiffre dans le schéma.
///
/// Les deux comptes sont des clés étrangères SANS cascade : une délégation est une trace (qui a
/// pu décider pour qui) et ne disparaît pas avec un compte. Les comptes, eux, se désactivent et
/// ne se suppriment pas.
/// </summary>
public sealed class ApprovalDelegationConfiguration : IEntityTypeConfiguration<ApprovalDelegation>
{
    public void Configure(EntityTypeBuilder<ApprovalDelegation> builder)
    {
        builder.ToTable("approval_delegations", "approvals", table =>
        {
            table.HasCheckConstraint(
                "ck_approval_delegations_distinct_accounts",
                "delegator_user_id <> delegate_user_id");

            table.HasCheckConstraint(
                "ck_approval_delegations_period",
                "ends_on >= starts_on");

            table.HasCheckConstraint(
                "ck_approval_delegations_role",
                "role IS NULL OR role IN ('" + string.Join("', '", ApprovalStep.AllowedRoles) + "')");
        });

        builder.HasKey(delegation => delegation.Id);

        builder.Property(delegation => delegation.Id).HasColumnName("id");
        builder.Property(delegation => delegation.CreatedAt).HasColumnName("created_at");
        builder.Property(delegation => delegation.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(delegation => delegation.UpdatedAt).HasColumnName("updated_at");
        builder.Property(delegation => delegation.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(delegation => delegation.DelegatorUserId).HasColumnName("delegator_user_id");
        builder.Property(delegation => delegation.DelegateUserId).HasColumnName("delegate_user_id");

        builder.Property(delegation => delegation.Role)
            .HasColumnName("role")
            .HasMaxLength(80);

        builder.Property(delegation => delegation.StartsOn).HasColumnName("starts_on");
        builder.Property(delegation => delegation.EndsOn).HasColumnName("ends_on");

        builder.Property(delegation => delegation.Reason)
            .HasColumnName("reason")
            .HasMaxLength(ApprovalDelegation.ReasonMaxLength);

        builder.Property(delegation => delegation.RevokedAt).HasColumnName("revoked_at");
        builder.Property(delegation => delegation.RevokedBy).HasColumnName("revoked_by").HasMaxLength(160);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(delegation => delegation.DelegatorUserId)
            .HasConstraintName("fk_approval_delegations_delegator")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(delegation => delegation.DelegateUserId)
            .HasConstraintName("fk_approval_delegations_delegate")
            .OnDelete(DeleteBehavior.Restrict);

        // Les deux questions posées à chaque décision et à chaque ouverture de l'écran : « que
        // m'a-t-on confié ? » et « qu'ai-je confié ? ».
        builder.HasIndex(delegation => new { delegation.DelegateUserId, delegation.EndsOn })
            .HasDatabaseName("ix_approval_delegations_delegate_ends_on");

        builder.HasIndex(delegation => new { delegation.DelegatorUserId, delegation.EndsOn })
            .HasDatabaseName("ix_approval_delegations_delegator_ends_on");
    }
}
