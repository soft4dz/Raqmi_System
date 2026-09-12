using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountingFeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sales_centralisations",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    JournalEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceCount = table.Column<int>(type: "integer", nullable: false),
                    TotalExclVat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalVat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CentralisedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CentralisedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_centralisations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_sales_centralisations_journal_entries_JournalEntryId",
                        column: x => x.JournalEntryId,
                        principalSchema: "accounting",
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_posting_schemes",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    JournalCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CustomerAccountCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RevenueAccountVat0 = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RevenueAccountVat9 = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RevenueAccountVat19 = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    VatAccountVat9 = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    VatAccountVat19 = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_posting_schemes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sales_centralisations_HotelUnitCode_BusinessDate",
                schema: "accounting",
                table: "sales_centralisations",
                columns: new[] { "HotelUnitCode", "BusinessDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sales_centralisations_JournalEntryId",
                schema: "accounting",
                table: "sales_centralisations",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_sales_posting_schemes_HotelUnitCode",
                schema: "accounting",
                table: "sales_posting_schemes",
                column: "HotelUnitCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sales_centralisations",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "sales_posting_schemes",
                schema: "accounting");
        }
    }
}
