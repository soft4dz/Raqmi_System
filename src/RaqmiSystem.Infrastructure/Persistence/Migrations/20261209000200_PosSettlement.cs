using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PosSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_pos_orders_pos_outlets_OutletId",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropIndex(
                name: "IX_pos_products_OutletId",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropIndex(
                name: "IX_pos_orders_OutletId_TableNumber",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "TableCount",
                schema: "pos",
                table: "pos_outlets");

            migrationBuilder.AddColumn<string>(
                name: "ArticleCode",
                schema: "pos",
                table: "pos_products",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // Vrai et non faux : un produit qui existait avant cette migration etait vendable, et
            // le mettre hors carte silencieusement viderait la carte des points de vente existants.
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "pos",
                table: "pos_products",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRate",
                schema: "pos",
                table: "pos_products",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "WarehouseCode",
                schema: "pos",
                table: "pos_outlets",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "BusinessDate",
                schema: "pos",
                table: "pos_orders",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                schema: "pos",
                table: "pos_orders",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "pos",
                table: "pos_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ServedAt",
                schema: "pos",
                table: "pos_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SettledAt",
                schema: "pos",
                table: "pos_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "pos",
                table: "pos_orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TicketNumber",
                schema: "pos",
                table: "pos_orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                schema: "pos",
                table: "pos_order_lines",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AddColumn<string>(
                name: "ArticleCode",
                schema: "pos",
                table: "pos_order_lines",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRate",
                schema: "pos",
                table: "pos_order_lines",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "pos_cash_sessions",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutletId = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpeningFloat = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OpenedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CashCollected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CardCollected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    CountedCash = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Variance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ClosingNotes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_cash_sessions", x => x.Id);
                    table.CheckConstraint("ck_pos_cash_sessions_float_non_negative", "\"OpeningFloat\" >= 0");
                    table.ForeignKey(
                        name: "FK_pos_cash_sessions_pos_outlets_OutletId",
                        column: x => x.OutletId,
                        principalSchema: "pos",
                        principalTable: "pos_outlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pos_tables",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutletId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Seats = table.Column<int>(type: "integer", nullable: false),
                    Row = table.Column<int>(type: "integer", nullable: false),
                    Column = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_tables", x => x.Id);
                    table.CheckConstraint("ck_pos_tables_number_positive", "\"Number\" > 0");
                    table.ForeignKey(
                        name: "FK_pos_tables_pos_outlets_OutletId",
                        column: x => x.OutletId,
                        principalSchema: "pos",
                        principalTable: "pos_outlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pos_ticket_sequences",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutletId = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    LastNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_ticket_sequences", x => x.Id);
                    table.CheckConstraint("ck_pos_ticket_sequences_non_negative", "\"LastNumber\" >= 0");
                    table.ForeignKey(
                        name: "FK_pos_ticket_sequences_pos_outlets_OutletId",
                        column: x => x.OutletId,
                        principalSchema: "pos",
                        principalTable: "pos_outlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pos_payments",
                schema: "pos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CashReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: true),
                    FolioSourceReference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pos_payments", x => x.Id);
                    table.CheckConstraint("ck_pos_payments_amount_positive", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_pos_payments_pos_cash_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "pos",
                        principalTable: "pos_cash_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pos_payments_pos_orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "pos",
                        principalTable: "pos_orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // ------------------------------------------------------------------ Reprise
            //
            // Les colonnes ajoutees ci-dessus sont arrivees avec une valeur par defaut vide, et
            // les libelles d'etat passent du francais a l'enumeration du domaine. Sans cette
            // reprise, un point de vente deja utilise perdrait ses tickets : l'index unique du
            // numero de ticket refuserait les chaines vides, et les etats francais ne
            // correspondraient plus a aucune valeur lisible par le domaine.
            //
            // Elle s'execute AVANT la creation des index (le numero de ticket doit deja etre
            // unique) et AVANT le retrait de IsClosed (dont l'etat se deduit).
            migrationBuilder.Sql(@"
                UPDATE pos.pos_orders
                SET ""TicketNumber"" = 'T-' || substr(replace(""Id""::text, '-', ''), 1, 24)
                WHERE ""TicketNumber"" = '';

                UPDATE pos.pos_orders
                SET ""Status"" = CASE WHEN ""IsClosed"" THEN 'Settled' ELSE 'Open' END
                WHERE ""Status"" = '';

                UPDATE pos.pos_orders
                SET ""BusinessDate"" = (""CreatedAt"" AT TIME ZONE 'UTC')::date
                WHERE ""BusinessDate"" = DATE '0001-01-01';

                UPDATE pos.pos_products SET ""Station"" = 'Kitchen' WHERE ""Station"" = 'Cuisine';
                UPDATE pos.pos_order_lines SET ""Station"" = 'Kitchen' WHERE ""Station"" = 'Cuisine';

                UPDATE pos.pos_order_lines
                SET ""Status"" = CASE ""Status""
                    WHEN 'Brouillon' THEN 'Draft'
                    WHEN 'Envoyé' THEN 'Sent'
                    WHEN 'En préparation' THEN 'InPreparation'
                    WHEN 'Prêt' THEN 'Ready'
                    ELSE 'Draft'
                END
                WHERE ""Status"" NOT IN ('Draft', 'Sent', 'InPreparation', 'Ready');
            ");

            migrationBuilder.DropColumn(
                name: "IsClosed",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.CreateIndex(
                name: "IX_pos_products_ArticleCode",
                schema: "pos",
                table: "pos_products",
                column: "ArticleCode");

            migrationBuilder.CreateIndex(
                name: "IX_pos_products_OutletId_Name",
                schema: "pos",
                table: "pos_products",
                columns: new[] { "OutletId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pos_orders_OutletId_BusinessDate",
                schema: "pos",
                table: "pos_orders",
                columns: new[] { "OutletId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_pos_orders_OutletId_TicketNumber",
                schema: "pos",
                table: "pos_orders",
                columns: new[] { "OutletId", "TicketNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_pos_orders_outlet_live_table",
                schema: "pos",
                table: "pos_orders",
                columns: new[] { "OutletId", "TableNumber" },
                unique: true,
                filter: "\"TableNumber\" > 0 AND \"Status\" IN ('Open', 'Served')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pos_order_lines_quantity_positive",
                schema: "pos",
                table: "pos_order_lines",
                sql: "\"Quantity\" > 0");

            migrationBuilder.CreateIndex(
                name: "IX_pos_cash_sessions_OutletId_BusinessDate",
                schema: "pos",
                table: "pos_cash_sessions",
                columns: new[] { "OutletId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "ux_pos_cash_sessions_open_outlet",
                schema: "pos",
                table: "pos_cash_sessions",
                column: "OutletId",
                unique: true,
                filter: "\"Status\" = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_pos_payments_OrderId",
                schema: "pos",
                table: "pos_payments",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_payments_SessionId",
                schema: "pos",
                table: "pos_payments",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_tables_OutletId_Number",
                schema: "pos",
                table: "pos_tables",
                columns: new[] { "OutletId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pos_ticket_sequences_OutletId_BusinessDate",
                schema: "pos",
                table: "pos_ticket_sequences",
                columns: new[] { "OutletId", "BusinessDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pos_payments",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "pos_tables",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "pos_ticket_sequences",
                schema: "pos");

            migrationBuilder.DropTable(
                name: "pos_cash_sessions",
                schema: "pos");

            migrationBuilder.DropIndex(
                name: "IX_pos_products_ArticleCode",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropIndex(
                name: "IX_pos_products_OutletId_Name",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropIndex(
                name: "IX_pos_orders_OutletId_BusinessDate",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropIndex(
                name: "IX_pos_orders_OutletId_TicketNumber",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropIndex(
                name: "ux_pos_orders_outlet_live_table",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pos_order_lines_quantity_positive",
                schema: "pos",
                table: "pos_order_lines");

            migrationBuilder.DropColumn(
                name: "ArticleCode",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropColumn(
                name: "VatRate",
                schema: "pos",
                table: "pos_products");

            migrationBuilder.DropColumn(
                name: "WarehouseCode",
                schema: "pos",
                table: "pos_outlets");

            migrationBuilder.DropColumn(
                name: "BusinessDate",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "ServedAt",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "SettledAt",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "TicketNumber",
                schema: "pos",
                table: "pos_orders");

            migrationBuilder.DropColumn(
                name: "ArticleCode",
                schema: "pos",
                table: "pos_order_lines");

            migrationBuilder.DropColumn(
                name: "VatRate",
                schema: "pos",
                table: "pos_order_lines");

            migrationBuilder.AddColumn<int>(
                name: "TableCount",
                schema: "pos",
                table: "pos_outlets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsClosed",
                schema: "pos",
                table: "pos_orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                schema: "pos",
                table: "pos_order_lines",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_pos_products_OutletId",
                schema: "pos",
                table: "pos_products",
                column: "OutletId");

            migrationBuilder.CreateIndex(
                name: "IX_pos_orders_OutletId_TableNumber",
                schema: "pos",
                table: "pos_orders",
                columns: new[] { "OutletId", "TableNumber" },
                unique: true,
                filter: "\"TableNumber\" > 0 AND \"IsClosed\" = FALSE");

            migrationBuilder.AddForeignKey(
                name: "FK_pos_orders_pos_outlets_OutletId",
                schema: "pos",
                table: "pos_orders",
                column: "OutletId",
                principalSchema: "pos",
                principalTable: "pos_outlets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
