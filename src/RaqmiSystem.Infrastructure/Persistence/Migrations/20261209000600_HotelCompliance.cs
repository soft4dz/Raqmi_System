using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HotelCompliance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "police_records",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReservationNumber = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    LastName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    FirstName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    BirthDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BirthPlace = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Nationality = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    DocumentKind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DocumentNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Residence = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ComingFrom = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ArrivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DepartedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    IsCancelled = table.Column<bool>(type: "boolean", nullable: false),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AmendmentCount = table.Column<int>(type: "integer", nullable: false),
                    AmendedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AmendedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_police_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_police_records_reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalSchema: "lodging",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tourist_tax_assessments",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReservationNumber = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TariffId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountPerPersonPerNight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxablePersons = table.Column<int>(type: "integer", nullable: false),
                    Nights = table.Column<int>(type: "integer", nullable: false),
                    ArrivalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DepartureDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceReference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    AssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AssessedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tourist_tax_assessments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tourist_tax_assessments_reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalSchema: "lodging",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tourist_tax_tariffs",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    AmountPerPersonPerNight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxesChildren = table.Column<bool>(type: "boolean", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tourist_tax_tariffs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_police_records_HotelUnitCode_ArrivedOn",
                schema: "compliance",
                table: "police_records",
                columns: new[] { "HotelUnitCode", "ArrivedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_police_records_ReservationId",
                schema: "compliance",
                table: "police_records",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_police_records_ReservationId_DocumentNumber",
                schema: "compliance",
                table: "police_records",
                columns: new[] { "ReservationId", "DocumentNumber" },
                unique: true,
                filter: "\"IsCancelled\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_tourist_tax_assessments_HotelUnitCode_DepartureDate",
                schema: "compliance",
                table: "tourist_tax_assessments",
                columns: new[] { "HotelUnitCode", "DepartureDate" });

            migrationBuilder.CreateIndex(
                name: "IX_tourist_tax_assessments_ReservationId",
                schema: "compliance",
                table: "tourist_tax_assessments",
                column: "ReservationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tourist_tax_tariffs_HotelUnitCode_EffectiveFrom",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                columns: new[] { "HotelUnitCode", "EffectiveFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "police_records",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "tourist_tax_assessments",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "tourist_tax_tariffs",
                schema: "compliance");
        }
    }
}
