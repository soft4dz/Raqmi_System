using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Audit;

namespace RaqmiSystem.Infrastructure.Persistence.Configurations;

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("audit_logs", "audit");

        builder.HasKey(auditLog => auditLog.Id);

        builder.Property(auditLog => auditLog.Id).HasColumnName("id");
        builder.Property(auditLog => auditLog.UserId).HasColumnName("user_id");

        builder.Property(auditLog => auditLog.UserName)
            .HasColumnName("user_name")
            .HasMaxLength(160);

        builder.Property(auditLog => auditLog.Action)
            .HasColumnName("action")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(auditLog => auditLog.EntityName)
            .HasColumnName("entity_name")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(auditLog => auditLog.EntityId)
            .HasColumnName("entity_id")
            .HasMaxLength(120);

        builder.Property(auditLog => auditLog.IpAddress)
            .HasColumnName("ip_address")
            .HasMaxLength(80);

        builder.Property(auditLog => auditLog.DetailsJson)
            .HasColumnName("details_json")
            .HasColumnType("jsonb");

        // CONVERTISSEUR AJOUTE APRES COUP : audit_logs.occurred_at etait le SEUL DateTimeOffset du
        // depot a ne pas l'avoir. Consequence exacte de ce que le commentaire d'UtcInstant annonce :
        // le fournisseur SQLite refuse de TRIER et meme de COMPARER sur ce type, donc toute requete
        // du journal d'audit - y compris AuditQueryService.GetAsync, qui ordonne par cette colonne -
        // echouait en test tout en fonctionnant en production.
        //
        // Aucun changement de stockage : Npgsql ecrit un DateTime UTC en « timestamp with time
        // zone », exactement comme il ecrivait le DateTimeOffset. La migration generee est vide.
        builder.Property(auditLog => auditLog.OccurredAt)
            .HasColumnName("occurred_at")
            .HasConversion(UtcInstant.Converter);

        builder.HasIndex(auditLog => auditLog.OccurredAt);
        builder.HasIndex(auditLog => auditLog.UserId);
        builder.HasIndex(auditLog => auditLog.Action);
    }
}
