using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TendersAndDevices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "integration");

            migrationBuilder.CreateTable(
                name: "devices",
                schema: "integration",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Vendor = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    Link = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Endpoint = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LastProbedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastProbeMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RetiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RetirementReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_devices", x => x.Id);
                    table.CheckConstraint("ck_devices_retirement_is_complete", "(\"State\" = 'Retire' AND \"RetiredAt\" IS NOT NULL AND \"RetirementReason\" IS NOT NULL)\nOR (\"State\" <> 'Retire' AND \"RetiredAt\" IS NULL AND \"RetirementReason\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "tenders",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SubmissionDeadline = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OpenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OpenedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosureReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenders", x => x.Id);
                    table.CheckConstraint("ck_tenders_opened_at_matches_status", "(\"Status\" IN ('Ouvert', 'Attribue') AND \"OpenedAt\" IS NOT NULL)\nOR (\"Status\" NOT IN ('Ouvert', 'Attribue') AND \"OpenedAt\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "device_events",
                schema: "integration",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Success = table.Column<bool>(type: "boolean", nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_device_events_devices_DeviceId",
                        column: x => x.DeviceId,
                        principalSchema: "integration",
                        principalTable: "devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tender_bids",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenderId = table.Column<Guid>(type: "uuid", nullable: false),
                    SupplierCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SubmittedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_bids", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tender_bids_tenders_TenderId",
                        column: x => x.TenderId,
                        principalSchema: "purchasing",
                        principalTable: "tenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tender_lots",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenderId = table.Column<Guid>(type: "uuid", nullable: false),
                    LotNumber = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EstimatedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AwardedSupplierCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    AwardedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AwardedToLowest = table.Column<bool>(type: "boolean", nullable: false),
                    SettledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_lots", x => x.Id);
                    table.CheckConstraint("ck_tender_lots_outcome_is_complete", "(\"Outcome\" = 'EnAttente' AND \"AwardedSupplierCode\" IS NULL AND \"AwardedAmount\" IS NULL)\nOR (\"Outcome\" = 'Attribue' AND \"AwardedSupplierCode\" IS NOT NULL AND \"AwardedAmount\" IS NOT NULL)\nOR (\"Outcome\" = 'Infructueux' AND \"Reason\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_tender_lots_tenders_TenderId",
                        column: x => x.TenderId,
                        principalSchema: "purchasing",
                        principalTable: "tenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tender_bid_lines",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenderBidId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenderLotId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DeliveryDays = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_bid_lines", x => x.Id);
                    table.CheckConstraint("ck_tender_bid_lines_amount_is_positive", " \"Amount\" > 0 ");
                    table.ForeignKey(
                        name: "FK_tender_bid_lines_tender_bids_TenderBidId",
                        column: x => x.TenderBidId,
                        principalSchema: "purchasing",
                        principalTable: "tender_bids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_device_events_DeviceId_OccurredAt",
                schema: "integration",
                table: "device_events",
                columns: new[] { "DeviceId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_devices_HotelUnitCode_Code",
                schema: "integration",
                table: "devices",
                columns: new[] { "HotelUnitCode", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_devices_HotelUnitCode_Kind_State",
                schema: "integration",
                table: "devices",
                columns: new[] { "HotelUnitCode", "Kind", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_tender_bid_lines_TenderBidId_TenderLotId",
                schema: "purchasing",
                table: "tender_bid_lines",
                columns: new[] { "TenderBidId", "TenderLotId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tender_bid_lines_TenderLotId",
                schema: "purchasing",
                table: "tender_bid_lines",
                column: "TenderLotId");

            migrationBuilder.CreateIndex(
                name: "IX_tender_bids_TenderId_SupplierCode",
                schema: "purchasing",
                table: "tender_bids",
                columns: new[] { "TenderId", "SupplierCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tender_lots_TenderId_LotNumber",
                schema: "purchasing",
                table: "tender_lots",
                columns: new[] { "TenderId", "LotNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tenders_Reference",
                schema: "purchasing",
                table: "tenders",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tenders_Status_SubmissionDeadline",
                schema: "purchasing",
                table: "tenders",
                columns: new[] { "Status", "SubmissionDeadline" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_events",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "tender_bid_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "tender_lots",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "devices",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "tender_bids",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "tenders",
                schema: "purchasing");
        }
    }
}
