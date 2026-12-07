using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Facture d'avoir (P1-1, P1-15) : tables finance.credit_notes et finance.credit_note_lines,
    /// cumul credite sur la facture (credited_total_incl_vat, 0 pour l'existant), statut
    /// 'Credited' admis par ck_invoices_status, type 'CreditNote' admis dans l'archive documentaire.
    ///
    /// Ecrite a la main : dotnet ef est bloque sur le poste de developpement (Smart App Control).
    /// Le Designer reprend a l'identique le RaqmiDbContextModelSnapshot mis a jour dans le meme
    /// commit, comme le genere l'outil.
    /// </summary>
    public partial class CreditNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_status",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rendered_documents_type",
                schema: "documents",
                table: "rendered_documents");

            migrationBuilder.AddColumn<decimal>(
                name: "credited_total_incl_vat",
                schema: "finance",
                table: "invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "credit_notes",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    issued_year = table.Column<int>(type: "integer", nullable: false),
                    issued_sequence = table.Column<int>(type: "integer", nullable: false),
                    original_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_invoice_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    original_invoice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    customer_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    hotel_unit_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    credit_note_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    fully_credits_invoice = table.Column<bool>(type: "boolean", nullable: false),
                    total_excl_vat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_vat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_incl_vat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    issued_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    customer_name_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_nif_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_rc_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_ai_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_nis_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_address_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    issuer_name_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    issuer_nif_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    issuer_rc_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    issuer_ai_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    issuer_nis_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    issuer_address_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credit_notes", x => x.id);
                    table.CheckConstraint("ck_credit_notes_amounts", "CAST(total_excl_vat AS numeric) >= 0 AND CAST(total_vat AS numeric) >= 0 AND CAST(total_incl_vat AS numeric) > 0");
                    table.ForeignKey(
                        name: "FK_credit_notes_customers_customer_code",
                        column: x => x.customer_code,
                        principalSchema: "finance",
                        principalTable: "customers",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_hotel_units_hotel_unit_code",
                        column: x => x.hotel_unit_code,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credit_notes_invoices_original_invoice_id",
                        column: x => x.original_invoice_id,
                        principalSchema: "finance",
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "credit_note_lines",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    original_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_line_number = table.Column<int>(type: "integer", nullable: false),
                    designation = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    article_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    vat_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    line_total_excl_vat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    vat_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credit_note_lines", x => x.id);
                    table.CheckConstraint("ck_credit_note_lines_line_number_positive", "line_number >= 1");
                    table.ForeignKey(
                        name: "FK_credit_note_lines_credit_notes_credit_note_id",
                        column: x => x.credit_note_id,
                        principalSchema: "finance",
                        principalTable: "credit_notes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_credit_note_lines_invoice_lines_original_line_id",
                        column: x => x.original_line_id,
                        principalSchema: "finance",
                        principalTable: "invoice_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_status",
                schema: "finance",
                table: "invoices",
                sql: "status IN ('Draft', 'Issued', 'Paid', 'Cancelled', 'Credited')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rendered_documents_type",
                schema: "documents",
                table: "rendered_documents",
                sql: "type IN ('Invoice', 'CreditNote')");

            migrationBuilder.CreateIndex(
                name: "ix_credit_note_lines_credit_note_id",
                schema: "finance",
                table: "credit_note_lines",
                column: "credit_note_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_note_lines_original_line_id",
                schema: "finance",
                table: "credit_note_lines",
                column: "original_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_credit_note_date",
                schema: "finance",
                table: "credit_notes",
                column: "credit_note_date");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_customer_code",
                schema: "finance",
                table: "credit_notes",
                column: "customer_code");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_hotel_unit_code",
                schema: "finance",
                table: "credit_notes",
                column: "hotel_unit_code");

            migrationBuilder.CreateIndex(
                name: "ix_credit_notes_original_invoice_id",
                schema: "finance",
                table: "credit_notes",
                column: "original_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ux_credit_notes_issued_year_sequence",
                schema: "finance",
                table: "credit_notes",
                columns: new[] { "issued_year", "issued_sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_credit_notes_number",
                schema: "finance",
                table: "credit_notes",
                column: "number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "credit_note_lines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "credit_notes",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_status",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rendered_documents_type",
                schema: "documents",
                table: "rendered_documents");

            migrationBuilder.DropColumn(
                name: "credited_total_incl_vat",
                schema: "finance",
                table: "invoices");

            // Retour arriere : une facture 'Credited' n'existe pas dans l'ancien schema. Elle
            // redevient 'Issued' (son avoir disparait avec la table) plutot que de bloquer la
            // remise de la contrainte.
            migrationBuilder.Sql("UPDATE finance.invoices SET status = 'Issued' WHERE status = 'Credited';");
            migrationBuilder.Sql("DELETE FROM documents.rendered_documents WHERE type = 'CreditNote';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_status",
                schema: "finance",
                table: "invoices",
                sql: "status IN ('Draft', 'Issued', 'Paid', 'Cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rendered_documents_type",
                schema: "documents",
                table: "rendered_documents",
                sql: "type IN ('Invoice')");
        }
    }
}
