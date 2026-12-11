using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Droit de timbre de quittance sur les reglements en especes (P1-3, Code du timbre art. 100-I).
    /// finance.invoices : mode de reglement retenu, base et montant du droit, part contre-passee par
    /// les avoirs, droit determine au reglement. finance.credit_notes : droit contre-passe.
    /// fiscalite.stamp_duty_schedule : bareme parametrable (ligne unique) ; aucune ligne n'est
    /// inseree, le bareme LF 2025 s'applique tant qu'aucun administrateur ne l'a enregistre. Les
    /// factures et avoirs existants recoivent un droit nul : aucune reprise de donnees. Les droits
    /// du role applicatif sur le schema fiscalite couvrent deja la nouvelle table.
    /// </summary>
    public partial class StampDuty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "credited_stamp_duty",
                schema: "finance",
                table: "invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "settlement_method",
                schema: "finance",
                table: "invoices",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "stamp_duty_amount",
                schema: "finance",
                table: "invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "stamp_duty_applied_at_payment",
                schema: "finance",
                table: "invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "stamp_duty_base",
                schema: "finance",
                table: "invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "stamp_duty_amount",
                schema: "finance",
                table: "credit_notes",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "stamp_duty_schedule",
                schema: "fiscalite",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    singleton_key = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    exemption_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tranche_size = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    first_bracket_ceiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    first_bracket_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    second_bracket_ceiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    second_bracket_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    above_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    minimum_duty = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    maximum_duty = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    legal_reference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stamp_duty_schedule", x => x.id);
                    table.CheckConstraint("ck_stamp_duty_schedule_singleton", "singleton_key = 'GLOBAL'");
                });

            migrationBuilder.CreateIndex(
                name: "ux_stamp_duty_schedule_singleton_key",
                schema: "fiscalite",
                table: "stamp_duty_schedule",
                column: "singleton_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stamp_duty_schedule",
                schema: "fiscalite");

            migrationBuilder.DropColumn(
                name: "stamp_duty_amount",
                schema: "finance",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "credited_stamp_duty",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "settlement_method",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "stamp_duty_amount",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "stamp_duty_applied_at_payment",
                schema: "finance",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "stamp_duty_base",
                schema: "finance",
                table: "invoices");
        }
    }
}
