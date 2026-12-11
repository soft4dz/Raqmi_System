using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sessions de caisse (P1-13) : dans le schéma finance existant, les caisses
    /// (cash_registers), les sessions (cash_sessions : une seule ouverte par caisse et par
    /// caissier, index uniques filtrés), les lignes de comptage de clôture (cash_session_counts)
    /// et le rattachement d'un encaissement à sa session (cash_receipts.cash_session_id). Aucune
    /// reprise : les encaissements antérieurs restent sans session. Pas de nouveau schéma, donc
    /// rien à ajouter à deploy/postgres/create-app-role.sql (privilèges par défaut du schéma).
    /// </summary>
    public partial class CashSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cash_session_id",
                schema: "finance",
                table: "cash_receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cash_registers",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    hotel_unit_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    variance_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cash_registers", x => x.id);
                    table.CheckConstraint("ck_cash_registers_threshold", "variance_threshold >= 0");
                    table.ForeignKey(
                        name: "fk_cash_registers_hotel_unit",
                        column: x => x.hotel_unit_code,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_sessions",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cash_register_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hotel_unit_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    cashier_user_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    opening_float = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    variance_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    total_variance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    justification = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    validated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    validation_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cash_sessions", x => x.id);
                    table.CheckConstraint("ck_cash_sessions_closed", "status = 'Open' OR (closed_at IS NOT NULL AND closed_by IS NOT NULL AND total_variance IS NOT NULL AND variance_threshold IS NOT NULL)");
                    table.CheckConstraint("ck_cash_sessions_float", "opening_float >= 0");
                    table.CheckConstraint("ck_cash_sessions_status", "status IN ('Open', 'Closed', 'Validated')");
                    table.CheckConstraint("ck_cash_sessions_validated", "status <> 'Validated' OR (validated_at IS NOT NULL AND validated_by IS NOT NULL)");
                    table.CheckConstraint("ck_cash_sessions_validator", "validated_by IS NULL OR lower(validated_by) <> lower(cashier_user_name)");
                    table.ForeignKey(
                        name: "fk_cash_sessions_register",
                        column: x => x.cash_register_id,
                        principalSchema: "finance",
                        principalTable: "cash_registers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_session_counts",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cash_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    collected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    expected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    counted = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    variance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cash_session_counts", x => x.id);
                    table.CheckConstraint("ck_cash_session_counts_amounts", "collected >= 0 AND expected >= 0 AND counted >= 0");
                    table.CheckConstraint("ck_cash_session_counts_method", "method IN ('Cash', 'Card', 'Cheque', 'BankTransfer')");
                    table.CheckConstraint("ck_cash_session_counts_variance", "variance = counted - expected");
                    table.ForeignKey(
                        name: "fk_cash_session_counts_session",
                        column: x => x.cash_session_id,
                        principalSchema: "finance",
                        principalTable: "cash_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cash_receipts_cash_session_id",
                schema: "finance",
                table: "cash_receipts",
                column: "cash_session_id");

            migrationBuilder.CreateIndex(
                name: "ux_cash_registers_unit_code",
                schema: "finance",
                table: "cash_registers",
                columns: new[] { "hotel_unit_code", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_cash_session_counts_session_method",
                schema: "finance",
                table: "cash_session_counts",
                columns: new[] { "cash_session_id", "method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cash_sessions_unit_business_date",
                schema: "finance",
                table: "cash_sessions",
                columns: new[] { "hotel_unit_code", "business_date" });

            migrationBuilder.CreateIndex(
                name: "ux_cash_sessions_open_cashier",
                schema: "finance",
                table: "cash_sessions",
                column: "cashier_user_name",
                unique: true,
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ux_cash_sessions_open_register",
                schema: "finance",
                table: "cash_sessions",
                column: "cash_register_id",
                unique: true,
                filter: "status = 'Open'");

            migrationBuilder.AddForeignKey(
                name: "fk_cash_receipts_cash_session",
                schema: "finance",
                table: "cash_receipts",
                column: "cash_session_id",
                principalSchema: "finance",
                principalTable: "cash_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cash_receipts_cash_session",
                schema: "finance",
                table: "cash_receipts");

            migrationBuilder.DropTable(
                name: "cash_session_counts",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "cash_sessions",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "cash_registers",
                schema: "finance");

            migrationBuilder.DropIndex(
                name: "ix_cash_receipts_cash_session_id",
                schema: "finance",
                table: "cash_receipts");

            migrationBuilder.DropColumn(
                name: "cash_session_id",
                schema: "finance",
                table: "cash_receipts");
        }
    }
}
