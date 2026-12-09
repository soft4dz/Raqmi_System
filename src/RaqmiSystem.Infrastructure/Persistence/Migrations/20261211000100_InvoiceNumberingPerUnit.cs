using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Numérotation des factures et des avoirs PAR ÉTABLISSEMENT et par année (P1-2) :
    /// <c>FAC-{préfixe}-{année}-{séquence}</c> et <c>AV-{préfixe}-{année}-{séquence}</c>.
    ///
    /// - organization.hotel_units.document_prefix : préfixe choisi (nul = dérivé du code), unique ;
    /// - finance.invoices / finance.credit_notes.number_prefix : préfixe figé dans le numéro, nul
    ///   pour les pièces déjà émises, qui gardent leur numéro ;
    /// - l'unicité (année, séquence) devient (établissement, année, séquence) pour les pièces de la
    ///   série par établissement, et reste (année, séquence) pour les pièces de l'ancienne série,
    ///   chacune par un index filtré.
    ///
    /// Aucune reprise de données : rien n'est renuméroté. Le retour arrière échoue si deux
    /// établissements ont déjà émis la même séquence la même année (l'ancien index unique ne peut
    /// pas les tenir ensemble) ; c'est voulu, il ne doit pas confondre deux pièces légales.
    /// </summary>
    public partial class InvoiceNumberingPerUnit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_invoices_issued_year_sequence",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ux_credit_notes_issued_year_sequence",
                schema: "finance",
                table: "credit_notes");

            migrationBuilder.AddColumn<string>(
                name: "document_prefix",
                schema: "organization",
                table: "hotel_units",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "number_prefix",
                schema: "finance",
                table: "invoices",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "number_prefix",
                schema: "finance",
                table: "credit_notes",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_hotel_units_document_prefix",
                schema: "organization",
                table: "hotel_units",
                column: "document_prefix",
                unique: true,
                filter: "document_prefix IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_invoices_legacy_year_sequence",
                schema: "finance",
                table: "invoices",
                columns: new[] { "issued_year", "issued_sequence" },
                unique: true,
                filter: "number_prefix IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_invoices_unit_year_sequence",
                schema: "finance",
                table: "invoices",
                columns: new[] { "hotel_unit_code", "issued_year", "issued_sequence" },
                unique: true,
                filter: "number_prefix IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_credit_notes_legacy_year_sequence",
                schema: "finance",
                table: "credit_notes",
                columns: new[] { "issued_year", "issued_sequence" },
                unique: true,
                filter: "number_prefix IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_credit_notes_unit_year_sequence",
                schema: "finance",
                table: "credit_notes",
                columns: new[] { "hotel_unit_code", "issued_year", "issued_sequence" },
                unique: true,
                filter: "number_prefix IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_credit_notes_unit_year_sequence",
                schema: "finance",
                table: "credit_notes");

            migrationBuilder.DropIndex(
                name: "ux_credit_notes_legacy_year_sequence",
                schema: "finance",
                table: "credit_notes");

            migrationBuilder.DropIndex(
                name: "ux_invoices_unit_year_sequence",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ux_invoices_legacy_year_sequence",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ux_hotel_units_document_prefix",
                schema: "organization",
                table: "hotel_units");

            migrationBuilder.DropColumn(
                name: "number_prefix",
                schema: "finance",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "number_prefix",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "document_prefix",
                schema: "organization",
                table: "hotel_units");

            migrationBuilder.CreateIndex(
                name: "ux_credit_notes_issued_year_sequence",
                schema: "finance",
                table: "credit_notes",
                columns: new[] { "issued_year", "issued_sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_invoices_issued_year_sequence",
                schema: "finance",
                table: "invoices",
                columns: new[] { "issued_year", "issued_sequence" },
                unique: true);
        }
    }
}
