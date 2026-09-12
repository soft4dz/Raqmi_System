using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AutonomousModules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "marina");

            migrationBuilder.EnsureSchema(
                name: "timeclock");

            migrationBuilder.EnsureSchema(
                name: "compliance");

            migrationBuilder.CreateTable(
                name: "berths",
                schema: "marina",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    MaxLengthMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    MaxBeamMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    MaxDraftMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    MonthlyRate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_berths", x => x.Id);
                    table.CheckConstraint("ck_berths_dimensions_positive", "\"MaxLengthMeters\" > 0 AND \"MaxBeamMeters\" > 0 AND \"MaxDraftMeters\" > 0");
                    table.ForeignKey(
                        name: "FK_berths_hotel_units_HotelUnitCode",
                        column: x => x.HotelUnitCode,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clocking_imports",
                schema: "timeclock",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Source = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ImportedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TotalRows = table.Column<int>(type: "integer", nullable: false),
                    MatchedRows = table.Column<int>(type: "integer", nullable: false),
                    RejectedRows = table.Column<int>(type: "integer", nullable: false),
                    DuplicateRows = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clocking_imports", x => x.Id);
                    table.CheckConstraint("ck_clocking_imports_counts", "\"TotalRows\" >= 0 AND \"MatchedRows\" >= 0 AND \"RejectedRows\" >= 0 AND \"DuplicateRows\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "instructions",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    Priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IssuedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ClosureNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instructions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "processing_activities",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    LegalBasis = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    DataCategories = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Recipients = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RetentionMonths = table.Column<int>(type: "integer", nullable: false),
                    Owner = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_processing_activities", x => x.Id);
                    table.UniqueConstraint("AK_processing_activities_Code", x => x.Code);
                    table.CheckConstraint("ck_processing_activities_retention", "\"RetentionMonths\" BETWEEN 1 AND 600");
                });

            migrationBuilder.CreateTable(
                name: "regulatory_texts",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Source = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    PublishedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Impact = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ImpactNote = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    AssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AssessedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_regulatory_texts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "time_clock_devices",
                schema: "timeclock",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    LastImportAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_time_clock_devices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_time_clock_devices_hotel_units_HotelUnitCode",
                        column: x => x.HotelUnitCode,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vessels",
                schema: "marina",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Registration = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    OwnerName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    OwnerPhone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    LengthMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    BeamMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    DraftMeters = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vessels", x => x.Id);
                    table.CheckConstraint("ck_vessels_dimensions_positive", "\"LengthMeters\" > 0 AND \"BeamMeters\" > 0 AND \"DraftMeters\" > 0");
                    table.ForeignKey(
                        name: "FK_vessels_hotel_units_HotelUnitCode",
                        column: x => x.HotelUnitCode,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clocking_records",
                schema: "timeclock",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BadgeNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    StampedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmployeeNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Rejection = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clocking_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_clocking_records_clocking_imports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "timeclock",
                        principalTable: "clocking_imports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "instruction_acknowledgements",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InstructionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Actor = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    AcknowledgedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instruction_acknowledgements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_instruction_acknowledgements_instructions_InstructionId",
                        column: x => x.InstructionId,
                        principalSchema: "control",
                        principalTable: "instructions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "consent_records",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActivityCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SubjectReference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SubjectName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Channel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    GivenOn = table.Column<DateOnly>(type: "date", nullable: false),
                    WithdrawnOn = table.Column<DateOnly>(type: "date", nullable: true),
                    WithdrawalNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consent_records", x => x.Id);
                    table.CheckConstraint("ck_consent_records_withdrawal_after_grant", "\"WithdrawnOn\" IS NULL OR \"WithdrawnOn\" >= \"GivenOn\"");
                    table.ForeignKey(
                        name: "FK_consent_records_processing_activities_ActivityCode",
                        column: x => x.ActivityCode,
                        principalSchema: "compliance",
                        principalTable: "processing_activities",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "compliance_deadlines",
                schema: "compliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RegulatoryTextId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Owner = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SettledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    SettlementNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_compliance_deadlines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_compliance_deadlines_regulatory_texts_RegulatoryTextId",
                        column: x => x.RegulatoryTextId,
                        principalSchema: "compliance",
                        principalTable: "regulatory_texts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "berth_assignments",
                schema: "marina",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BerthId = table.Column<Guid>(type: "uuid", nullable: false),
                    VesselId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MonthlyRate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EndedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ClosureReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_berth_assignments", x => x.Id);
                    table.CheckConstraint("ck_berth_assignments_period", "\"ToDate\" > \"FromDate\"");
                    table.ForeignKey(
                        name: "FK_berth_assignments_berths_BerthId",
                        column: x => x.BerthId,
                        principalSchema: "marina",
                        principalTable: "berths",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_berth_assignments_vessels_VesselId",
                        column: x => x.VesselId,
                        principalSchema: "marina",
                        principalTable: "vessels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_berth_assignments_BerthId",
                schema: "marina",
                table: "berth_assignments",
                column: "BerthId");

            migrationBuilder.CreateIndex(
                name: "IX_berth_assignments_VesselId",
                schema: "marina",
                table: "berth_assignments",
                column: "VesselId");

            migrationBuilder.CreateIndex(
                name: "ux_berth_assignments_active_start",
                schema: "marina",
                table: "berth_assignments",
                columns: new[] { "BerthId", "FromDate" },
                unique: true,
                filter: "\"Status\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_berths_HotelUnitCode_Code",
                schema: "marina",
                table: "berths",
                columns: new[] { "HotelUnitCode", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_clocking_imports_ImportedAt",
                schema: "timeclock",
                table: "clocking_imports",
                column: "ImportedAt");

            migrationBuilder.CreateIndex(
                name: "IX_clocking_records_BusinessDate_DeviceCode",
                schema: "timeclock",
                table: "clocking_records",
                columns: new[] { "BusinessDate", "DeviceCode" });

            migrationBuilder.CreateIndex(
                name: "IX_clocking_records_ImportId",
                schema: "timeclock",
                table: "clocking_records",
                column: "ImportId");

            migrationBuilder.CreateIndex(
                name: "ux_clocking_records_device_badge_stamp",
                schema: "timeclock",
                table: "clocking_records",
                columns: new[] { "DeviceCode", "BadgeNumber", "StampedAt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_compliance_deadlines_RegulatoryTextId",
                schema: "compliance",
                table: "compliance_deadlines",
                column: "RegulatoryTextId");

            migrationBuilder.CreateIndex(
                name: "IX_compliance_deadlines_Status_DueOn",
                schema: "compliance",
                table: "compliance_deadlines",
                columns: new[] { "Status", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_consent_records_ActivityCode",
                schema: "compliance",
                table: "consent_records",
                column: "ActivityCode");

            migrationBuilder.CreateIndex(
                name: "ux_consent_records_active_subject",
                schema: "compliance",
                table: "consent_records",
                columns: new[] { "ActivityCode", "SubjectReference" },
                unique: true,
                filter: "\"WithdrawnOn\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_instruction_acknowledgements_actor",
                schema: "control",
                table: "instruction_acknowledgements",
                columns: new[] { "InstructionId", "Actor" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_instructions_Status_DueOn",
                schema: "control",
                table: "instructions",
                columns: new[] { "Status", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_processing_activities_Code",
                schema: "compliance",
                table: "processing_activities",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_regulatory_texts_Impact",
                schema: "compliance",
                table: "regulatory_texts",
                column: "Impact");

            migrationBuilder.CreateIndex(
                name: "IX_regulatory_texts_Reference",
                schema: "compliance",
                table: "regulatory_texts",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_time_clock_devices_Code",
                schema: "timeclock",
                table: "time_clock_devices",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_time_clock_devices_HotelUnitCode",
                schema: "timeclock",
                table: "time_clock_devices",
                column: "HotelUnitCode");

            migrationBuilder.CreateIndex(
                name: "IX_vessels_HotelUnitCode_Registration",
                schema: "marina",
                table: "vessels",
                columns: new[] { "HotelUnitCode", "Registration" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "berth_assignments",
                schema: "marina");

            migrationBuilder.DropTable(
                name: "clocking_records",
                schema: "timeclock");

            migrationBuilder.DropTable(
                name: "compliance_deadlines",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "consent_records",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "instruction_acknowledgements",
                schema: "control");

            migrationBuilder.DropTable(
                name: "time_clock_devices",
                schema: "timeclock");

            migrationBuilder.DropTable(
                name: "berths",
                schema: "marina");

            migrationBuilder.DropTable(
                name: "vessels",
                schema: "marina");

            migrationBuilder.DropTable(
                name: "clocking_imports",
                schema: "timeclock");

            migrationBuilder.DropTable(
                name: "regulatory_texts",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "processing_activities",
                schema: "compliance");

            migrationBuilder.DropTable(
                name: "instructions",
                schema: "control");
        }
    }
}
