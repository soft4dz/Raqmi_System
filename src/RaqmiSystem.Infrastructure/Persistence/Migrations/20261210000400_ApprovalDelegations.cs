using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// « Mes délégations » (module 1.9) : approvals.approval_delegations, et la colonne
    /// on_behalf_of des décisions (« validé par Y pour le compte de X »). Aucune reprise de
    /// données : toutes les décisions antérieures ont été prises en propre, la colonne reste nulle.
    /// </summary>
    public partial class ApprovalDelegations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "on_behalf_of",
                schema: "approvals",
                table: "approval_decisions",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "approval_delegations",
                schema: "approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    delegator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delegate_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_delegations", x => x.id);
                    table.CheckConstraint("ck_approval_delegations_distinct_accounts", "delegator_user_id <> delegate_user_id");
                    table.CheckConstraint("ck_approval_delegations_period", "ends_on >= starts_on");
                    table.CheckConstraint("ck_approval_delegations_role", "role IS NULL OR role IN ('system.administrator', 'direction', 'exploitation.control', 'unit.manager')");
                    table.ForeignKey(
                        name: "fk_approval_delegations_delegate",
                        column: x => x.delegate_user_id,
                        principalSchema: "security",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_approval_delegations_delegator",
                        column: x => x.delegator_user_id,
                        principalSchema: "security",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_delegate_ends_on",
                schema: "approvals",
                table: "approval_delegations",
                columns: new[] { "delegate_user_id", "ends_on" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_delegator_ends_on",
                schema: "approvals",
                table: "approval_delegations",
                columns: new[] { "delegator_user_id", "ends_on" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_delegations",
                schema: "approvals");

            migrationBuilder.DropColumn(
                name: "on_behalf_of",
                schema: "approvals",
                table: "approval_decisions");
        }
    }
}
