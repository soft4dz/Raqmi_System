using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Messaging;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Messaging;

/// <summary>
/// Schéma <c>messaging</c> (module 1.10) : conversations, participants, messages et liens vers la
/// GED.
///
/// Les règles qui ne regardent que la ligne sont reprises en base, pour qu'aucun chemin (script,
/// import, correction à la main) ne fasse exister ce que le domaine refuserait : un dossier lié
/// en entier ou pas du tout, un rang à partir de 1 et unique dans sa conversation, un texte
/// présent tant que le message n'est pas retiré, et effacé quand il l'est.
///
/// Les instants passent par <see cref="UtcInstant"/> : la liste se trie par dernier message, et
/// le fournisseur SQLite des tests refuse de trier un DateTimeOffset.
///
/// Les comptes sont des clés étrangères SANS cascade : un compte se désactive, il ne se supprime
/// pas, et un message garde son auteur. La conversation, elle, emporte ses participants et ses
/// messages : seule la purge de conservation la supprime, et elle la supprime en entier.
/// </summary>
public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations", "messaging", table =>
        {
            table.HasCheckConstraint(
                "ck_conversations_linked_subject",
                "(linked_subject_type IS NULL AND linked_subject_id IS NULL AND linked_subject_reference IS NULL) "
                + "OR (linked_subject_type IS NOT NULL AND linked_subject_id IS NOT NULL AND linked_subject_reference IS NOT NULL)");

            table.HasCheckConstraint(
                "ck_conversations_message_count",
                "message_count >= 0");
        });

        builder.HasKey(conversation => conversation.Id);

        builder.Property(conversation => conversation.Id).HasColumnName("id");
        builder.Property(conversation => conversation.CreatedAt)
            .HasColumnName("created_at").HasConversion(UtcInstant.Converter);
        builder.Property(conversation => conversation.CreatedBy).HasColumnName("created_by").HasMaxLength(160);
        builder.Property(conversation => conversation.UpdatedAt)
            .HasColumnName("updated_at").HasConversion(UtcInstant.Converter);
        builder.Property(conversation => conversation.UpdatedBy).HasColumnName("updated_by").HasMaxLength(160);

        builder.Property(conversation => conversation.Subject)
            .HasColumnName("subject")
            .HasMaxLength(Conversation.SubjectMaxLength);

        builder.Property(conversation => conversation.LinkedSubjectType)
            .HasColumnName("linked_subject_type")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(conversation => conversation.LinkedSubjectId).HasColumnName("linked_subject_id");

        builder.Property(conversation => conversation.LinkedSubjectReference)
            .HasColumnName("linked_subject_reference")
            .HasMaxLength(Conversation.LinkedReferenceMaxLength);

        builder.Property(conversation => conversation.MessageCount).HasColumnName("message_count");

        builder.Property(conversation => conversation.LastMessageAt)
            .HasColumnName("last_message_at").HasConversion(UtcInstant.Converter);

        // « Discuter de ce dossier » : retrouver la conversation d'un dossier.
        builder.HasIndex(conversation => new { conversation.LinkedSubjectType, conversation.LinkedSubjectId })
            .HasDatabaseName("ix_conversations_linked_subject");

        // La purge de conservation part du dernier message.
        builder.HasIndex(conversation => conversation.LastMessageAt)
            .HasDatabaseName("ix_conversations_last_message_at");
    }
}

public sealed class ConversationParticipantConfiguration : IEntityTypeConfiguration<ConversationParticipant>
{
    public void Configure(EntityTypeBuilder<ConversationParticipant> builder)
    {
        builder.ToTable("participants", "messaging", table =>
        {
            table.HasCheckConstraint(
                "ck_participants_last_read_sequence",
                "last_read_sequence >= 0");
        });

        builder.HasKey(participant => participant.Id);

        builder.Property(participant => participant.Id).HasColumnName("id");
        builder.Property(participant => participant.ConversationId).HasColumnName("conversation_id");
        builder.Property(participant => participant.UserId).HasColumnName("user_id");
        builder.Property(participant => participant.JoinedAt)
            .HasColumnName("joined_at").HasConversion(UtcInstant.Converter);
        builder.Property(participant => participant.LastReadSequence).HasColumnName("last_read_sequence");
        builder.Property(participant => participant.LastReadAt)
            .HasColumnName("last_read_at").HasConversion(UtcInstant.Converter);

        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(participant => participant.ConversationId)
            .HasConstraintName("fk_participants_conversation")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(participant => participant.UserId)
            .HasConstraintName("fk_participants_user")
            .OnDelete(DeleteBehavior.Restrict);

        // Un compte figure une fois par conversation.
        builder.HasIndex(participant => new { participant.ConversationId, participant.UserId })
            .HasDatabaseName("ux_participants_conversation_user")
            .IsUnique();

        // La question posée toutes les 60 s : « mes conversations ».
        builder.HasIndex(participant => participant.UserId)
            .HasDatabaseName("ix_participants_user");
    }
}

public sealed class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.ToTable("messages", "messaging", table =>
        {
            table.HasCheckConstraint(
                "ck_messages_sequence",
                "sequence > 0");

            // Le texte est là tant que le message n'est pas retiré, et seulement tant qu'il ne
            // l'est pas : retirer efface, et rien n'efface sans retirer.
            table.HasCheckConstraint(
                "ck_messages_body_or_withdrawn",
                "(withdrawn_at IS NULL AND body IS NOT NULL) OR (withdrawn_at IS NOT NULL AND body IS NULL)");
        });

        builder.HasKey(message => message.Id);

        builder.Property(message => message.Id).HasColumnName("id");
        builder.Property(message => message.ConversationId).HasColumnName("conversation_id");
        builder.Property(message => message.Sequence).HasColumnName("sequence");
        builder.Property(message => message.AuthorUserId).HasColumnName("author_user_id");
        builder.Property(message => message.Body)
            .HasColumnName("body")
            .HasMaxLength(ConversationMessage.BodyMaxLength);
        builder.Property(message => message.SentAt)
            .HasColumnName("sent_at").HasConversion(UtcInstant.Converter);
        builder.Property(message => message.WithdrawnAt)
            .HasColumnName("withdrawn_at").HasConversion(UtcInstant.Converter);

        builder.Ignore(message => message.IsWithdrawn);

        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(message => message.ConversationId)
            .HasConstraintName("fk_messages_conversation")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(message => message.AuthorUserId)
            .HasConstraintName("fk_messages_author")
            .OnDelete(DeleteBehavior.Restrict);

        // Le rang est unique dans sa conversation : deux envois simultanés ne prennent pas le même.
        builder.HasIndex(message => new { message.ConversationId, message.Sequence })
            .HasDatabaseName("ux_messages_conversation_sequence")
            .IsUnique();

        builder.HasIndex(message => message.AuthorUserId)
            .HasDatabaseName("ix_messages_author");
    }
}

public sealed class ConversationMessageDocumentConfiguration : IEntityTypeConfiguration<ConversationMessageDocument>
{
    public void Configure(EntityTypeBuilder<ConversationMessageDocument> builder)
    {
        builder.ToTable("message_documents", "messaging");

        builder.HasKey(link => new { link.MessageId, link.DocumentId });

        builder.Property(link => link.MessageId).HasColumnName("message_id");
        builder.Property(link => link.DocumentId).HasColumnName("document_id");
        builder.Property(link => link.DocumentReference)
            .HasColumnName("document_reference")
            .HasMaxLength(24)
            .IsRequired();
        builder.Property(link => link.DocumentTitle)
            .HasColumnName("document_title")
            .HasMaxLength(200)
            .IsRequired();

        builder.HasOne<ConversationMessage>()
            .WithMany()
            .HasForeignKey(link => link.MessageId)
            .HasConstraintName("fk_message_documents_message")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
