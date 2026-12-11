using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// « Ma securite » : chaque jeton de renouvellement porte sa session (famille de jetons
    /// conservee a la rotation) et le poste declare a la connexion.
    ///
    /// Numerotee 20261210… et non 202612090… : les identifiants 202612090… et 202612091… sont
    /// reserves aux douze migrations du decoupage, que le script de remappage enumere (voir
    /// MigrationDesignerConsistencyTests).
    /// </summary>
    public partial class AccountSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "client_version",
                schema: "security",
                table: "refresh_tokens",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ip_address",
                schema: "security",
                table: "refresh_tokens",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "session_id",
                schema: "security",
                table: "refresh_tokens",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "session_started_at",
                schema: "security",
                table: "refresh_tokens",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<Guid>(
                name: "station_key",
                schema: "security",
                table: "refresh_tokens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "station_label",
                schema: "security",
                table: "refresh_tokens",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // Reprise : un jeton deja emis devient sa propre session, ouverte a son emission. La
            // rotation suivante en heritera ; le poste de ces sessions reste inconnu jusqu'a la
            // prochaine connexion par mot de passe.
            migrationBuilder.Sql(
                "UPDATE security.refresh_tokens SET session_id = id, session_started_at = created_at;");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_session_id",
                schema: "security",
                table: "refresh_tokens",
                column: "session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_refresh_tokens_session_id",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "client_version",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "ip_address",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "session_id",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "session_started_at",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "station_key",
                schema: "security",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "station_label",
                schema: "security",
                table: "refresh_tokens");
        }
    }
}
