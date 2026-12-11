using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Ged;

/// <summary>
/// Table documents.stored_documents.
///
/// MEME SCHEMA QUE LES PIECES EMISES, TABLES DISTINCTES. <c>rendered_documents</c> archive ce que
/// le serveur a PRODUIT et ne se re-rend jamais ; <c>stored_documents</c> garde ce qu'un humain a
/// DEPOSE et qui evolue par versions. Les deux sont des documents, leurs regles sont opposees, et
/// les melanger dans une table ferait perdre l'une des deux.
///
/// Nommage snake_case explicite, comme le reste du schema <c>documents</c> : quelqu'un qui ecrit
/// du SQL contre ce schema ne doit pas avoir a deviner quelle table suit quelle convention.
/// </summary>
public sealed class StoredDocumentConfiguration : IEntityTypeConfiguration<StoredDocument>
{
    public void Configure(EntityTypeBuilder<StoredDocument> builder)
    {
        builder.ToTable("stored_documents", "documents", table =>
        {
            // Un lien se donne EN ENTIER ou pas du tout. Le domaine le refuse deja ; la base le
            // refuse aussi, parce qu'une insertion directe en SQL ne passe pas par le domaine.
            table.HasCheckConstraint(
                "ck_stored_documents_subject",
                "(subject_type IS NULL AND subject_id IS NULL AND subject_reference IS NULL) "
                + "OR (subject_type IS NOT NULL AND subject_id IS NOT NULL AND subject_reference IS NOT NULL)");

            // Une piece scellee porte forcement l'empreinte de ce qu'elle scelle.
            //
            // Ecrit avec NOT et AND plutot qu'avec « = 0 » : sous PostgreSQL la colonne est un
            // BOOLEEN, qui ne se compare pas a un entier ; sous SQLite c'est un entier, dont NOT et
            // AND lisent correctement la valeur de verite. Cette forme-la passe des deux cotes, et
            // les tests construisent le schema sous SQLite.
            table.HasCheckConstraint(
                "ck_stored_documents_seal",
                "(NOT is_sealed AND sealed_sha256 IS NULL) OR (is_sealed AND sealed_sha256 IS NOT NULL)");
        });

        builder.HasKey(document => document.Id);
        builder.Property(document => document.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(document => document.HotelUnitCode).HasColumnName("hotel_unit_code").HasMaxLength(32);
        builder.Property(document => document.Reference)
            .HasColumnName("reference").HasMaxLength(StoredDocument.ReferenceMaxLength).IsRequired();
        builder.Property(document => document.Title)
            .HasColumnName("title").HasMaxLength(StoredDocument.TitleMaxLength).IsRequired();
        builder.Property(document => document.Category)
            .HasColumnName("category").HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(document => document.Tags)
            .HasColumnName("tags").HasMaxLength(StoredDocument.TagsMaxLength);

        builder.Property(document => document.SubjectType)
            .HasColumnName("subject_type").HasConversion<string>().HasMaxLength(32);
        builder.Property(document => document.SubjectId).HasColumnName("subject_id");
        builder.Property(document => document.SubjectReference)
            .HasColumnName("subject_reference").HasMaxLength(40);

        builder.Property(document => document.Status)
            .HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(document => document.DepositedAt)
            .HasColumnName("deposited_at").HasConversion(UtcInstant.Converter).IsRequired();
        builder.Property(document => document.CreatedByActor)
            .HasColumnName("deposited_by").HasMaxLength(160).IsRequired();
        builder.Property(document => document.CurrentVersionNumber)
            .HasColumnName("current_version_number").IsRequired();
        builder.Property(document => document.RetentionUntil).HasColumnName("retention_until");

        builder.Property(document => document.IsSealed).HasColumnName("is_sealed").IsRequired();
        builder.Property(document => document.SealedAt)
            .HasColumnName("sealed_at").HasConversion(UtcInstant.Converter);
        builder.Property(document => document.SealedBy).HasColumnName("sealed_by").HasMaxLength(160);
        builder.Property(document => document.SealedSha256).HasColumnName("sealed_sha256").HasMaxLength(64);
        builder.Property(document => document.SealedVersionNumber).HasColumnName("sealed_version_number");

        builder.Property(document => document.CheckedOutBy).HasColumnName("checked_out_by").HasMaxLength(160);
        builder.Property(document => document.CheckedOutAt)
            .HasColumnName("checked_out_at").HasConversion(UtcInstant.Converter);

        builder.Property(document => document.WithdrawnAt)
            .HasColumnName("withdrawn_at").HasConversion(UtcInstant.Converter);
        builder.Property(document => document.WithdrawnBy).HasColumnName("withdrawn_by").HasMaxLength(160);
        builder.Property(document => document.WithdrawalReason)
            .HasColumnName("withdrawal_reason").HasMaxLength(StoredDocument.NoteMaxLength);

        builder.Property(document => document.CreatedAt)
            .HasColumnName("created_at").HasConversion(UtcInstant.Converter);
        builder.Property(document => document.CreatedBy).HasColumnName("created_by").HasMaxLength(160).IsRequired();
        builder.Property(document => document.UpdatedAt)
            .HasColumnName("updated_at").HasConversion(UtcInstant.Converter);
        builder.Property(document => document.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        // La reference est ce par quoi on designe une piece : deux lignes sous le meme numero
        // feraient deux conversations differentes sur le meme document.
        builder.HasIndex(document => document.Reference)
            .HasDatabaseName("ux_stored_documents_reference").IsUnique();

        // L'index de la question que pose chaque ecran metier : « quelles pieces pour cet objet ? ».
        builder.HasIndex(document => new { document.SubjectType, document.SubjectId })
            .HasDatabaseName("ix_stored_documents_subject");

        builder.HasIndex(document => new { document.HotelUnitCode, document.Status })
            .HasDatabaseName("ix_stored_documents_unit_status");
    }
}

/// <summary>
/// Table documents.document_versions : les metadonnees d'un versement, SANS les octets.
/// </summary>
public sealed class DocumentVersionConfiguration : IEntityTypeConfiguration<DocumentVersion>
{
    public void Configure(EntityTypeBuilder<DocumentVersion> builder)
    {
        builder.ToTable("document_versions", "documents", table =>
        {
            table.HasCheckConstraint("ck_document_versions_size_bytes", "size_bytes > 0");

            // length() existe sous PostgreSQL comme sous SQLite : une empreinte tronquee ne rentre pas.
            table.HasCheckConstraint("ck_document_versions_sha256", "length(sha256) = 64");

            table.HasCheckConstraint("ck_document_versions_number", "version_number >= 1");
        });

        builder.HasKey(version => version.Id);
        builder.Property(version => version.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(version => version.DocumentId).HasColumnName("document_id").IsRequired();
        builder.Property(version => version.VersionNumber).HasColumnName("version_number").IsRequired();
        builder.Property(version => version.FileName)
            .HasColumnName("file_name").HasMaxLength(DocumentVersion.FileNameMaxLength).IsRequired();
        builder.Property(version => version.DeclaredContentType)
            .HasColumnName("declared_content_type").HasMaxLength(DocumentVersion.ContentTypeMaxLength).IsRequired();
        builder.Property(version => version.DetectedContentType)
            .HasColumnName("detected_content_type").HasMaxLength(DocumentVersion.ContentTypeMaxLength);
        builder.Property(version => version.SizeBytes).HasColumnName("size_bytes").IsRequired();
        builder.Property(version => version.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
        builder.Property(version => version.Note).HasColumnName("note").HasMaxLength(DocumentVersion.NoteMaxLength);
        builder.Property(version => version.UploadedAt)
            .HasColumnName("uploaded_at").HasConversion(UtcInstant.Converter).IsRequired();
        builder.Property(version => version.UploadedBy)
            .HasColumnName("uploaded_by").HasMaxLength(160).IsRequired();

        // Deux versions numero 3 sur la meme piece rendraient l'historique inexploitable, et la
        // course entre deux versements simultanes se reglerait au hasard de l'ordre d'ecriture.
        builder.HasIndex(version => new { version.DocumentId, version.VersionNumber })
            .HasDatabaseName("ux_document_versions_document_number").IsUnique();

        builder.HasOne<StoredDocument>()
            .WithMany()
            .HasForeignKey(version => version.DocumentId)
            // Aucune cascade de suppression : rien ne se supprime dans ce module, et une cascade
            // serait une porte ouverte vers exactement ce que le module refuse.
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Table documents.document_contents : les octets et le texte extrait.
///
/// TABLE SEPAREE PAR NECESSITE, pas par gout. Entity Framework materialise toutes les colonnes
/// scalaires d'une entite : si ces deux colonnes vivaient sur <c>document_versions</c>, afficher
/// l'historique d'une piece tirerait tous ses fichiers - jusqu'a 50 Mo chacun - pour n'afficher
/// que des dates et des noms.
/// </summary>
public sealed class DocumentContentConfiguration : IEntityTypeConfiguration<DocumentContent>
{
    public void Configure(EntityTypeBuilder<DocumentContent> builder)
    {
        builder.ToTable("document_contents", "documents");

        // La cle primaire EST la cle etrangere : une version, un contenu, jamais deux.
        builder.HasKey(content => content.DocumentVersionId);
        builder.Property(content => content.DocumentVersionId)
            .HasColumnName("document_version_id").ValueGeneratedNever();

        // Aucun type de colonne force : bytea sous Npgsql, BLOB sous SQLite. C'est le meme choix
        // que rendered_documents, et c'est ce qui permet aux tests de construire le schema.
        builder.Property(content => content.Content).HasColumnName("content").IsRequired();

        builder.Property(content => content.ExtractedText).HasColumnName("extracted_text");
        builder.Property(content => content.Extraction)
            .HasColumnName("extraction").HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(content => content.ExtractedAt)
            .HasColumnName("extracted_at").HasConversion(UtcInstant.Converter);
        builder.Property(content => content.ExtractionMethod)
            .HasColumnName("extraction_method").HasMaxLength(120);

        builder.Ignore(content => content.ExtractedLength);

        builder.HasOne<DocumentVersion>()
            .WithOne()
            .HasForeignKey<DocumentContent>(content => content.DocumentVersionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
