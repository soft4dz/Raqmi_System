using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Écritures automatiques × droit de timbre (P1-6 / P1-3) : compte d'État crédité du droit de
    /// timbre perçu sur les règlements en espèces, paramétrable dans les réglages automatiques
    /// (accounting.automatic_posting_settings.StampDutyAccountCode). Colonne facultative : tant
    /// qu'elle est vide, un encaissement portant un droit reste en attente avec la raison.
    /// </summary>
    public partial class AutomaticPostingStampDuty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StampDutyAccountCode",
                schema: "accounting",
                table: "automatic_posting_settings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StampDutyAccountCode",
                schema: "accounting",
                table: "automatic_posting_settings");
        }
    }
}
