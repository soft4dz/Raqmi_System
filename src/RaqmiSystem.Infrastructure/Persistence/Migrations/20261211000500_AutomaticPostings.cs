using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ecritures automatiques (P1-6) : reglages par unite et lien unique piece -> ecriture.
    /// Ecrite a la main : l'index unique filtre sur les liens ouverts est la cle d'idempotence, les
    /// contraintes de controle repetent en base ce que le domaine impose.
    /// </summary>
    public partial class AutomaticPostings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "automatic_posting_settings",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    PostImmediately = table.Column<bool>(type: "boolean", nullable: false),
                    CashJournalCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    BankJournalCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    CashAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CardAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ChequeAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    TransferAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    UnallocatedReceiptAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PurchaseJournalCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    SupplierAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PurchaseExpenseAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PurchaseVatAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_automatic_posting_settings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "automatic_postings",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SourceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    JournalEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    GeneratedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Closure = table.Column<int>(type: "integer", nullable: true),
                    ReversalEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_automatic_postings", x => x.Id);
                    table.CheckConstraint("ck_automatic_postings_amount", "\"Amount\" >= 0");
                    table.CheckConstraint("ck_automatic_postings_closure", "(\"Closure\" IS NULL AND \"ClosedAt\" IS NULL AND \"ReversalEntryId\" IS NULL) OR (COALESCE(\"Closure\", 0) IN (1, 3) AND \"ClosedAt\" IS NOT NULL AND \"ReversalEntryId\" IS NULL) OR (COALESCE(\"Closure\", 0) = 2 AND \"ClosedAt\" IS NOT NULL AND \"ReversalEntryId\" IS NOT NULL)");
                    table.CheckConstraint("ck_automatic_postings_source_type", "\"SourceType\" BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "fk_automatic_postings_journal_entry",
                        column: x => x.JournalEntryId,
                        principalSchema: "accounting",
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_automatic_postings_reversal_entry",
                        column: x => x.ReversalEntryId,
                        principalSchema: "accounting",
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_automatic_posting_settings_unit",
                schema: "accounting",
                table: "automatic_posting_settings",
                column: "HotelUnitCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_automatic_postings_reversal_entry",
                schema: "accounting",
                table: "automatic_postings",
                column: "ReversalEntryId");

            migrationBuilder.CreateIndex(
                name: "ix_automatic_postings_unit_date",
                schema: "accounting",
                table: "automatic_postings",
                columns: new[] { "HotelUnitCode", "SourceDate" });

            migrationBuilder.CreateIndex(
                name: "ux_automatic_postings_journal_entry",
                schema: "accounting",
                table: "automatic_postings",
                column: "JournalEntryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_automatic_postings_open_source",
                schema: "accounting",
                table: "automatic_postings",
                columns: new[] { "SourceType", "SourceId" },
                unique: true,
                filter: "\"Closure\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "automatic_postings",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "automatic_posting_settings",
                schema: "accounting");
        }
    }
}
