using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// « Messagerie interne » (module 1.10) : nouveau schéma messaging - conversations,
    /// participants (marque de lecture), messages et liens vers la GED. Aucune reprise de données.
    /// Les droits du rôle applicatif sur ce schéma sont dans deploy/postgres/create-app-role.sql.
    /// </summary>
    public partial class Messaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "messaging");

            migrationBuilder.CreateTable(
                name: "conversations",
                schema: "messaging",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    linked_subject_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    linked_subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    linked_subject_reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    message_count = table.Column<int>(type: "integer", nullable: false),
                    last_message_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conversations", x => x.id);
                    table.CheckConstraint("ck_conversations_linked_subject", "(linked_subject_type IS NULL AND linked_subject_id IS NULL AND linked_subject_reference IS NULL) OR (linked_subject_type IS NOT NULL AND linked_subject_id IS NOT NULL AND linked_subject_reference IS NOT NULL)");
                    table.CheckConstraint("ck_conversations_message_count", "message_count >= 0");
                });

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "messaging",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    author_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_messages", x => x.id);
                    table.CheckConstraint("ck_messages_body_or_withdrawn", "(withdrawn_at IS NULL AND body IS NOT NULL) OR (withdrawn_at IS NOT NULL AND body IS NULL)");
                    table.CheckConstraint("ck_messages_sequence", "sequence > 0");
                    table.ForeignKey(
                        name: "fk_messages_author",
                        column: x => x.author_user_id,
                        principalSchema: "security",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_messages_conversation",
                        column: x => x.conversation_id,
                        principalSchema: "messaging",
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "participants",
                schema: "messaging",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    joined_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_read_sequence = table.Column<int>(type: "integer", nullable: false),
                    last_read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_participants", x => x.id);
                    table.CheckConstraint("ck_participants_last_read_sequence", "last_read_sequence >= 0");
                    table.ForeignKey(
                        name: "fk_participants_conversation",
                        column: x => x.conversation_id,
                        principalSchema: "messaging",
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_participants_user",
                        column: x => x.user_id,
                        principalSchema: "security",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "message_documents",
                schema: "messaging",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    document_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_documents", x => new { x.message_id, x.document_id });
                    table.ForeignKey(
                        name: "fk_message_documents_message",
                        column: x => x.message_id,
                        principalSchema: "messaging",
                        principalTable: "messages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_last_message_at",
                schema: "messaging",
                table: "conversations",
                column: "last_message_at");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_linked_subject",
                schema: "messaging",
                table: "conversations",
                columns: new[] { "linked_subject_type", "linked_subject_id" });

            migrationBuilder.CreateIndex(
                name: "ix_messages_author",
                schema: "messaging",
                table: "messages",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_messages_conversation_sequence",
                schema: "messaging",
                table: "messages",
                columns: new[] { "conversation_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_participants_user",
                schema: "messaging",
                table: "participants",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_participants_conversation_user",
                schema: "messaging",
                table: "participants",
                columns: new[] { "conversation_id", "user_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "message_documents",
                schema: "messaging");

            migrationBuilder.DropTable(
                name: "participants",
                schema: "messaging");

            migrationBuilder.DropTable(
                name: "messages",
                schema: "messaging");

            migrationBuilder.DropTable(
                name: "conversations",
                schema: "messaging");
        }
    }
}
