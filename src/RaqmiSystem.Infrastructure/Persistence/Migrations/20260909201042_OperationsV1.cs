using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationsV1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "control");

            migrationBuilder.EnsureSchema(
                name: "technical_maintenance");

            migrationBuilder.EnsureSchema(
                name: "pos");

            migrationBuilder.CreateTable(
                name: "checklist_templates",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checklist_templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_equipment",
                schema: "technical_maintenance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    PreventiveIntervalDays = table.Column<int>(type: "integer", nullable: true),
                    NextMaintenanceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenance_equipment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_maintenance_equipment_hotel_units_HotelUnitCode",
                        column: x => x.HotelUnitCode,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pos_outlets",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TableCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_outlets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pos_outlets_hotel_units_HotelUnitCode",
                        column: x => x.HotelUnitCode,
                        principalSchema: "organization",
                        principalTable: "hotel_units",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "checklist_runs",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checklist_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_checklist_runs_checklist_templates_TemplateId",
                        column: x => x.TemplateId,
                        principalSchema: "control",
                        principalTable: "checklist_templates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "checklist_template_items",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Required = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checklist_template_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_checklist_template_items_checklist_templates_TemplateId",
                        column: x => x.TemplateId,
                        principalSchema: "control",
                        principalTable: "checklist_templates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_work_orders",
                schema: "technical_maintenance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelUnitCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    IsPreventive = table.Column<bool>(type: "boolean", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Technician = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Resolution = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CompletedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenance_work_orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_maintenance_work_orders_maintenance_equipment_EquipmentId",
                        column: x => x.EquipmentId,
                        principalSchema: "technical_maintenance",
                        principalTable: "maintenance_equipment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pos_orders",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    OutletId = table.Column<Guid>(type: "uuid", nullable: false),
                    TableNumber = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pos_orders_pos_outlets_OutletId",
                        column: x => x.OutletId,
                        principalSchema: "pos",
                        principalTable: "pos_outlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pos_products",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutletId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Station = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_products", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pos_products_pos_outlets_OutletId",
                        column: x => x.OutletId,
                        principalSchema: "pos",
                        principalTable: "pos_outlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "checklist_run_answers",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Required = table.Column<bool>(type: "boolean", nullable: false),
                    Answer = table.Column<int>(type: "integer", nullable: true),
                    Observation = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Resolution = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checklist_run_answers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_checklist_run_answers_checklist_runs_RunId",
                        column: x => x.RunId,
                        principalSchema: "control",
                        principalTable: "checklist_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pos_order_lines",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Station = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_order_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pos_order_lines_pos_orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "pos",
                        principalTable: "pos_orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_pos_order_lines_pos_products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "pos",
                        principalTable: "pos_products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_checklist_run_answers_RunId_Position",
                schema: "control",
                table: "checklist_run_answers",
                columns: new[] { "RunId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_checklist_runs_HotelUnitCode",
                schema: "control",
                table: "checklist_runs",
                column: "HotelUnitCode");

            migrationBuilder.CreateIndex(
                name: "IX_checklist_runs_TemplateId",
                schema: "control",
                table: "checklist_runs",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_checklist_template_items_TemplateId_Position",
                schema: "control",
                table: "checklist_template_items",
                columns: new[] { "TemplateId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_equipment_HotelUnitCode_Code",
                schema: "technical_maintenance",
                table: "maintenance_equipment",
                columns: new[] { "HotelUnitCode", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_work_orders_EquipmentId",
                schema: "technical_maintenance",
                table: "maintenance_work_orders",
                column: "EquipmentId",
                unique: true,
                filter: "\"IsPreventive\" = TRUE AND \"Status\" IN (0, 1, 2)");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_work_orders_HotelUnitCode_Status_DueDate",
                schema: "technical_maintenance",
                table: "maintenance_work_orders",
                columns: new[] { "HotelUnitCode", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_pos_order_lines_OrderId",
                schema: "pos",
                table: "pos_order_lines",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_order_lines_ProductId",
                schema: "pos",
                table: "pos_order_lines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_orders_OutletId",
                schema: "pos",
                table: "pos_orders",
                column: "OutletId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_orders_OutletId_TableNumber",
                schema: "pos",
                table: "pos_orders",
                columns: new[] { "OutletId", "TableNumber" },
                unique: true,
                filter: "\"TableNumber\" > 0 AND \"IsClosed\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_pos_outlets_HotelUnitCode_Name",
                schema: "pos",
                table: "pos_outlets",
                columns: new[] { "HotelUnitCode", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pos_products_OutletId",
                schema: "pos",
                table: "pos_products",
                column: "OutletId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "checklist_run_answers",
                schema: "control");

            migrationBuilder.DropTable(
                name: "checklist_template_items",
                schema: "control");

            migrationBuilder.DropTable(
                name: "maintenance_work_orders",
                schema: "technical_maintenance");

            migrationBuilder.DropTable(
                name: "pos_order_lines",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "checklist_runs",
                schema: "control");

            migrationBuilder.DropTable(
                name: "maintenance_equipment",
                schema: "technical_maintenance");

            migrationBuilder.DropTable(
                name: "pos_orders",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "pos_products",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "checklist_templates",
                schema: "control");

            migrationBuilder.DropTable(
                name: "pos_outlets",
                schema: "pos");
        }
    }
}
