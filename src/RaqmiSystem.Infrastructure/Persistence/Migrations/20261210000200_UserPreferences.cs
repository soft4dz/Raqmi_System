using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// « Mes préférences » : une ligne par compte dans security.user_preferences, supprimée avec
    /// le compte. Aucune reprise de données : sans ligne, le compte n'a aucune préférence et chaque
    /// poste garde ses réglages, exactement comme avant.
    /// </summary>
    public partial class UserPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_preferences",
                schema: "security",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    home_screen_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    default_unit_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    appearance = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    density = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    number_format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    muted_alert_kinds = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_preferences", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_user_preferences_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "security",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_preferences",
                schema: "security");
        }
    }
}
