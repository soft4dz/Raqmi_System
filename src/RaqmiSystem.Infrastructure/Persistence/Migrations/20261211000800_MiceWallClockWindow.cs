using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// MICE : la fenetre d'occupation d'une salle (occupied_from / occupied_to) est l'HEURE MURALE de
    /// l'hotel, un DateTime sans fuseau (voir EventBooking). Declaree en timestamptz, elle faisait
    /// refuser par Npgsql toute creation ou modification d'evenement sur PostgreSQL (500). Les
    /// valeurs eventuelles sont reprises telles qu'affichees en UTC, ce qui etait leur lecture.
    /// </summary>
    public partial class MiceWallClockWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTime>(
                name: "occupied_from",
                schema: "lodging",
                table: "event_bookings",
                type: "timestamp without time zone",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTime>(
                name: "occupied_to",
                schema: "lodging",
                table: "event_bookings",
                type: "timestamp without time zone",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTime>(
                name: "occupied_from",
                schema: "lodging",
                table: "event_bookings",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "timestamp without time zone");

            migrationBuilder.AlterColumn<DateTime>(
                name: "occupied_to",
                schema: "lodging",
                table: "event_bookings",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "timestamp without time zone");
        }
    }
}
