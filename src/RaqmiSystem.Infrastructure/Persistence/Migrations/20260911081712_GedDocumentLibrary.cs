using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GedDocumentLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stored_documents",
                schema: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    hotel_unit_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    tags = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    subject_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subject_reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    deposited_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    deposited_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    current_version_number = table.Column<int>(type: "integer", nullable: false),
                    retention_until = table.Column<DateOnly>(type: "date", nullable: true),
                    is_sealed = table.Column<bool>(type: "boolean", nullable: false),
                    sealed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    sealed_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    sealed_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sealed_version_number = table.Column<int>(type: "integer", nullable: true),
                    checked_out_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    checked_out_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    withdrawn_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    withdrawn_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    withdrawal_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stored_documents", x => x.id);
                    table.CheckConstraint("ck_stored_documents_seal", "(NOT is_sealed AND sealed_sha256 IS NULL) OR (is_sealed AND sealed_sha256 IS NOT NULL)");
                    table.CheckConstraint("ck_stored_documents_subject", "(subject_type IS NULL AND subject_id IS NULL AND subject_reference IS NULL) OR (subject_type IS NOT NULL AND subject_id IS NOT NULL AND subject_reference IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "document_versions",
                schema: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_number = table.Column<int>(type: "integer", nullable: false),
                    file_name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    declared_content_type = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    detected_content_type = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    uploaded_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_versions", x => x.id);
                    table.CheckConstraint("ck_document_versions_number", "version_number >= 1");
                    table.CheckConstraint("ck_document_versions_sha256", "length(sha256) = 64");
                    table.CheckConstraint("ck_document_versions_size_bytes", "size_bytes > 0");
                    table.ForeignKey(
                        name: "FK_document_versions_stored_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "documents",
                        principalTable: "stored_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "document_contents",
                schema: "documents",
                columns: table => new
                {
                    document_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    extracted_text = table.Column<string>(type: "text", nullable: true),
                    extraction = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    extracted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    extraction_method = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_contents", x => x.document_version_id);
                    table.ForeignKey(
                        name: "FK_document_contents_document_versions_document_version_id",
                        column: x => x.document_version_id,
                        principalSchema: "documents",
                        principalTable: "document_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_document_versions_document_number",
                schema: "documents",
                table: "document_versions",
                columns: new[] { "document_id", "version_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stored_documents_subject",
                schema: "documents",
                table: "stored_documents",
                columns: new[] { "subject_type", "subject_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stored_documents_unit_status",
                schema: "documents",
                table: "stored_documents",
                columns: new[] { "hotel_unit_code", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_stored_documents_reference",
                schema: "documents",
                table: "stored_documents",
                column: "reference",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_contents",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "document_versions",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "stored_documents",
                schema: "documents");
        }
    }
}
